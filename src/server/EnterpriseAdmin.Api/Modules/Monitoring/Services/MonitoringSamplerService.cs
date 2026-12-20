using System.Diagnostics;
using System.Globalization;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Monitoring.Dtos;
using EnterpriseAdmin.Api.Modules.Monitoring.Entities;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Hangfire;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace EnterpriseAdmin.Api.Modules.Monitoring.Services;

/// <summary>
/// Reuses F10 Hangfire IRecurringTaskHandler so F12 does not introduce a separate scheduler.
/// </summary>
internal sealed class MonitoringEvaluationRecurringHandler(
    MonitoringSamplerService sampler) : IRecurringTaskHandler
{
    public const string TemplateKey = "monitoring.sample-and-evaluate";

    public RecurringTaskTemplateDescriptor Descriptor { get; } = new(
        TemplateKey: TemplateKey,
        DisplayName: "运行概况采样与告警评估",
        Description: "定时采集依赖就绪状态、API 性能窗口与后台任务队列信号，并按规则评估站内告警状态。",
        DefaultCron: "*/1 * * * *",
        DefaultPayloadJson: "{}",
        OwnerModuleKey: MonitoringModule.ModuleKey,
        IsBuiltInDefault: true,
        DefaultTaskKey: TemplateKey,
        DefaultTaskName: "运行概况采样与告警评估");

    public Task ExecuteAsync(RecurringTaskExecutionContext context, CancellationToken ct) =>
        sampler.SampleAndEvaluateAsync(ct, triggerTraceId: $"recurring:{context.TaskKey}");
}

public sealed partial class MonitoringSamplerService(
    AppDbContext db,
    HealthCheckService healthChecks,
    RuntimeHttpMetricsStore httpMetricsStore,
    MonitoringSnapshotStore snapshotStore,
    ISystemSettingsReader settings,
    AppMetrics appMetrics,
    IOptions<StorageOptions> storageOptions,
    IOptions<HangfireOptions> hangfireOptions,
    IHostEnvironment hostEnvironment,
    TimeProvider clock,
    ILogger<MonitoringSamplerService> logger,
    MonitoringAlertEvaluator alertEvaluator,
    IFileStorageStatisticsReader fileStorageStatistics,
    IFileStorage? fileStorage = null,
    JobStorage? jobStorage = null)
{
    public const string DataSourceDatabase = "health-check:postgres";
    public const string DataSourceFileStorage = "health-check:file_storage+db:files(aggregate)";
    public const string DataSourceApiWindow = "in-process:RequestMetricsMiddleware";
    public const string DataSourceBackgroundQueue = "hangfire:IMonitoringApi+db:jobs(aggregate)";

    private const int ServerHeartbeatStaleSeconds = 120;
    private static readonly SemaphoreSlim SampleGate = new(1, 1);

    public async Task SampleAndEvaluateAsync(CancellationToken ct, string? triggerTraceId = null)
    {
        await SampleGate.WaitAsync(ct);
        try
        {
            var sampledAtUtc = clock.GetUtcNow().UtcDateTime;
            var traceId = !string.IsNullOrWhiteSpace(triggerTraceId)
                ? triggerTraceId
                : Activity.Current?.TraceId.ToString() ?? $"sample-{sampledAtUtc:yyyyMMddHHmmss}";

            // 1. Database readiness probe (isolated from process liveness and file storage)
            var dbReady = await ProbeDatabaseAsync(sampledAtUtc, traceId, ct);

            // Resolve configurable monitoring settings when DB is reachable; otherwise fall back to definitions' defaults
            var (httpWindowSeconds, lowTrafficMinSamples) = await ResolveSamplingSettingsAsync(dbReady, ct);

            // 2. File storage probe + aggregate counts (no file names or download access)
            await ProbeFileStorageAsync(sampledAtUtc, dbReady, ct);

            // 3. In-process API sliding-window metrics
            ProbeApiPerformance(sampledAtUtc, httpWindowSeconds, lowTrafficMinSamples);

            // 4. F10 Hangfire worker & queue + AppDbContext.Jobs aggregate
            await ProbeBackgroundProcessingAsync(sampledAtUtc, dbReady, ct);

            // 5. Evaluate persisted alert rules against real samples (only when DB is reachable)
            if (dbReady)
            {
                await alertEvaluator.EvaluateAsync(new AlertEvaluationCommand(sampledAtUtc, traceId), ct);
            }
        }
        finally
        {
            SampleGate.Release();
        }
    }

    private async Task<bool> ProbeDatabaseAsync(DateTime sampledAtUtc, string traceId, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var report = await healthChecks.CheckHealthAsync(
                registration => string.Equals(registration.Name, "postgres", StringComparison.OrdinalIgnoreCase),
                ct);
            sw.Stop();

            if (report.Status == HealthStatus.Healthy)
            {
                snapshotStore.RecordDatabaseSuccess(
                    new SuccessfulMonitoringSample<DatabaseProbeSample>(new DatabaseProbeSample(Ready: true, DurationMs: Math.Round(sw.Elapsed.TotalMilliseconds, 2)),
                    sampledAtUtc));
                return true;
            }

            var detail = report.Entries.Values.FirstOrDefault().Description ?? "PostgreSQL 就绪探针返回不健康状态";
            snapshotStore.RecordDatabaseFailure(new FailedMonitoringSample(sampledAtUtc, detail, traceId));
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            LogProbeFailure(logger, "database", ex);
            snapshotStore.RecordDatabaseFailure(new FailedMonitoringSample(sampledAtUtc, $"PostgreSQL 就绪探测失败：{ex.GetType().Name}", traceId));
            return false;
        }
    }

    private async Task<(int HttpWindowSeconds, int LowTrafficMinSamples)> ResolveSamplingSettingsAsync(
        bool dbReady,
        CancellationToken ct)
    {
        var defaultWindow = int.Parse(
            settings.GetDefaultValue(MonitoringModule.SettingHttpWindowSeconds, "300"),
            CultureInfo.InvariantCulture);
        var defaultMinSamples = int.Parse(
            settings.GetDefaultValue(MonitoringModule.SettingLowTrafficMinSamples, "20"),
            CultureInfo.InvariantCulture);

        if (!dbReady)
        {
            return (defaultWindow, defaultMinSamples);
        }

        try
        {
            var windowRaw = await settings.GetValueAsync(MonitoringModule.SettingHttpWindowSeconds, ct);
            var minRaw = await settings.GetValueAsync(MonitoringModule.SettingLowTrafficMinSamples, ct);
            return (
                int.Parse(windowRaw, CultureInfo.InvariantCulture),
                int.Parse(minRaw, CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogProbeFailure(logger, "settings", ex);
            return (defaultWindow, defaultMinSamples);
        }
    }

    private async Task ProbeFileStorageAsync(DateTime sampledAtUtc, bool dbReady, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var report = await healthChecks.CheckHealthAsync(
                registration => string.Equals(registration.Name, "file_storage", StringComparison.OrdinalIgnoreCase),
                ct);
            sw.Stop();

            var opts = storageOptions.Value;
            var ready = report.Status == HealthStatus.Healthy;
            long? availableFreeSpaceBytes = TryReadFreeSpaceBytes(opts);

            FileStorageAggregateStatsDto? aggregateStats = null;
            var aggregateAvailable = false;
            string? aggregateNote = null;

            if (dbReady)
            {
                try
                {
                    var stats = await fileStorageStatistics.GetAggregateStatsAsync(sampledAtUtc, ct);
                    aggregateStats = new FileStorageAggregateStatsDto(
                        stats.ActiveBytes,
                        stats.ActiveCount,
                        stats.LinkedCount,
                        stats.DeletedCount,
                        stats.ExpiredCount,
                        stats.MissingCount,
                        stats.PendingCleanupCount);
                    aggregateAvailable = true;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogProbeFailure(logger, "file_storage_aggregate", ex);
                    aggregateNote = "文件聚合统计查询失败，已保留存储就绪探测结果";
                }
            }
            else
            {
                aggregateNote = "数据库当前不可用，无法读取文件元数据聚合计数";
            }

            snapshotStore.RecordFileStorageSuccess(
                new SuccessfulMonitoringSample<FileStorageProbeSample>(new FileStorageProbeSample(
                    Enabled: fileStorage is not null,
                    Ready: ready,
                    Provider: opts.Provider,
                    MinFreeSpaceMb: opts.MinFreeSpaceMb,
                    AvailableFreeSpaceBytes: availableFreeSpaceBytes,
                    ProbeDurationMs: Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                    AggregateStatsAvailable: aggregateAvailable,
                    AggregateStats: aggregateStats,
                    AggregateStatsNote: aggregateNote),
                sampledAtUtc));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            LogProbeFailure(logger, "file_storage", ex);
            snapshotStore.RecordFileStorageFailure(new FailedMonitoringSample(sampledAtUtc, $"文件存储探测失败：{ex.GetType().Name}"));
        }
    }

    private long? TryReadFreeSpaceBytes(StorageOptions opts)
    {
        try
        {
            var rootPath = Path.GetFullPath(opts.ResolveRootPath(hostEnvironment.ContentRootPath));
            var drivePath = OperatingSystem.IsWindows() ? Path.GetPathRoot(rootPath) : rootPath;
            if (string.IsNullOrWhiteSpace(drivePath) || !Directory.Exists(rootPath))
            {
                return null;
            }
            return new DriveInfo(drivePath).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private void ProbeApiPerformance(DateTime sampledAtUtc, int httpWindowSeconds, int lowTrafficMinSamples)
    {
        try
        {
            var snapshot = httpMetricsStore.GetSnapshot(httpWindowSeconds, maxRoutes: 10);
            var topRoutes = snapshot.TopRoutes
                .Select(r => new RoutePerformanceDto(
                    r.Method,
                    r.RouteTemplate,
                    r.TotalRequests,
                    r.ServerErrorCount,
                    r.ClientErrorCount,
                    r.P95LatencyMs))
                .ToArray();

            snapshotStore.RecordApiPerformanceSuccess(
                new SuccessfulMonitoringSample<ApiPerformanceSample>(new ApiPerformanceSample(
                    WindowSeconds: snapshot.WindowSeconds,
                    LowTrafficMinSamples: lowTrafficMinSamples,
                    TotalRequests: snapshot.TotalRequests,
                    ServerErrorCount: snapshot.ServerErrorCount,
                    ServerErrorRatePercent: snapshot.ServerErrorRatePercent,
                    P95LatencyMs: snapshot.P95LatencyMs,
                    ClientErrorCount: snapshot.ClientErrorCount,
                    AuthDeniedCount: snapshot.AuthDeniedCount,
                    ValidationAndOther4xxCount: snapshot.ValidationAndOther4xxCount,
                    LastRequestRecordedAtUtc: snapshot.LastRequestRecordedAtUtc,
                    TopRoutes: topRoutes),
                sampledAtUtc));
        }
        catch (Exception ex)
        {
            LogProbeFailure(logger, "api_performance", ex);
            snapshotStore.RecordApiPerformanceFailure(new FailedMonitoringSample(sampledAtUtc, $"API 性能窗口聚合失败：{ex.GetType().Name}"));
        }
    }

    private async Task ProbeBackgroundProcessingAsync(DateTime sampledAtUtc, bool dbReady, CancellationToken ct)
    {
        try
        {
            var storage = jobStorage;
            if (storage is null)
            {
                snapshotStore.RecordBackgroundProcessingFailure(new FailedMonitoringSample(sampledAtUtc, "Hangfire JobStorage 未初始化，无法采集队列与 Worker 状态"));
                return;
            }

            var monitoringApi = storage.GetMonitoringApi();
            var stats = monitoringApi.GetStatistics();
            var servers = monitoringApi.Servers() ?? [];

            DateTime? latestHeartbeatUtc = null;
            var activeServerCount = 0;
            var totalWorkers = 0;

            foreach (var server in servers)
            {
                if (server.Heartbeat.HasValue)
                {
                    var hbUtc = MonitoringAlertEvaluator.NormalizeToUtc(server.Heartbeat.Value);
                    if (!latestHeartbeatUtc.HasValue || hbUtc > latestHeartbeatUtc.Value)
                    {
                        latestHeartbeatUtc = hbUtc;
                    }

                    if ((sampledAtUtc - hbUtc).TotalSeconds <= ServerHeartbeatStaleSeconds)
                    {
                        activeServerCount++;
                        totalWorkers += server.WorkersCount;
                    }
                }
            }

            var hfEnabled = hangfireOptions.Value.EnableServer;
            var workerState = !hfEnabled
                ? "ServerDisabled"
                : activeServerCount > 0
                    ? "Active"
                    : servers.Count > 0
                        ? "HeartbeatStale"
                        : "NoActiveServer";

            // F10 claimable queue distinction via Hangfire states:
            // Enqueued = immediately executable; Scheduled = delayed/retry backoff; PendingTotal = Enqueued + Scheduled
            var executableNow = stats.Enqueued;
            var waitingRetryBackoff = stats.Scheduled;
            var pendingTotal = checked(executableNow + waitingRetryBackoff);
            appMetrics.SetQueueBacklog(executableNow);

            var appStatsAvailable = false;
            int? appPending = null;
            int? appRunning = null;
            int? appSucceeded24h = null;
            int? appFailed24h = null;
            double? oldestPendingAgeSec = null;
            int? recurringTotal = null;
            int? recurringEnabled = null;
            IReadOnlyList<JobTypeSummaryDto> appByType = [];
            string? appStatsNote = null;

            if (dbReady)
            {
                try
                {
                    var since24h = sampledAtUtc.AddHours(-24);
                    var groupedByType = await db.Jobs
                        .AsNoTracking()
                        .Where(j => j.Status == BackgroundJobStatus.Pending
                            || j.Status == BackgroundJobStatus.Running
                            || j.UpdatedAtUtc >= since24h)
                        .GroupBy(j => j.JobType)
                        .Select(g => new JobTypeSummaryDto(
                            g.Key,
                            g.Count(j => j.Status == BackgroundJobStatus.Pending),
                            g.Count(j => j.Status == BackgroundJobStatus.Running),
                            g.Count(j => j.Status == BackgroundJobStatus.Succeeded && j.UpdatedAtUtc >= since24h),
                            g.Count(j => j.Status == BackgroundJobStatus.Failed && j.UpdatedAtUtc >= since24h)))
                        .ToListAsync(ct);

                    var rawByType = groupedByType
                        .OrderByDescending(x => x.PendingCount + x.RunningCount + x.FailedLast24hCount)
                        .ThenBy(x => x.JobType, StringComparer.Ordinal)
                        .ToList();

                    appPending = rawByType.Sum(x => x.PendingCount);
                    appRunning = rawByType.Sum(x => x.RunningCount);
                    appSucceeded24h = rawByType.Sum(x => x.SucceededLast24hCount);
                    appFailed24h = rawByType.Sum(x => x.FailedLast24hCount);
                    appByType = rawByType;

                    var oldestPendingCreatedAt = await db.Jobs
                        .AsNoTracking()
                        .Where(j => j.Status == BackgroundJobStatus.Pending)
                        .OrderBy(j => j.CreatedAtUtc)
                        .Select(j => (DateTime?)j.CreatedAtUtc)
                        .FirstOrDefaultAsync(ct);

                    if (oldestPendingCreatedAt.HasValue)
                    {
                        oldestPendingAgeSec = Math.Max(0, Math.Round((sampledAtUtc - oldestPendingCreatedAt.Value).TotalSeconds, 1));
                    }

                    recurringTotal = await db.RecurringTasks.AsNoTracking().CountAsync(ct);
                    recurringEnabled = await db.RecurringTasks.AsNoTracking().CountAsync(x => x.IsEnabled, ct);
                    appStatsAvailable = true;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogProbeFailure(logger, "app_jobs_aggregate", ex);
                    appStatsNote = "应用任务表聚合查询失败，当前仅展示 Hangfire 全局队列统计";
                }
            }
            else
            {
                appStatsNote = "数据库当前不可用，无法读取应用任务表与定时任务统计";
            }

            snapshotStore.RecordBackgroundProcessingSuccess(
                new SuccessfulMonitoringSample<BackgroundProcessingSample>(new BackgroundProcessingSample(
                    HangfireServerEnabled: hfEnabled,
                    WorkerState: workerState,
                    ActiveServerCount: activeServerCount,
                    TotalWorkers: totalWorkers,
                    LatestServerHeartbeatUtc: latestHeartbeatUtc,
                    PendingTotalCount: pendingTotal,
                    ExecutableNowCount: executableNow,
                    WaitingRetryBackoffCount: waitingRetryBackoff,
                    ProcessingCount: stats.Processing,
                    FailedJobCount: stats.Failed,
                    AppJobStatsAvailable: appStatsAvailable,
                    AppJobsPendingCount: appPending,
                    AppJobsRunningCount: appRunning,
                    AppJobsSucceededLast24hCount: appSucceeded24h,
                    AppJobsFailedLast24hCount: appFailed24h,
                    OldestPendingAppJobAgeSeconds: oldestPendingAgeSec,
                    RecurringTaskCount: recurringTotal,
                    EnabledRecurringTaskCount: recurringEnabled,
                    AppJobsByType: appByType,
                    AppJobStatsNote: appStatsNote),
                sampledAtUtc));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogProbeFailure(logger, "background_processing", ex);
            snapshotStore.RecordBackgroundProcessingFailure(new FailedMonitoringSample(sampledAtUtc, $"后台队列与 Worker 采集失败：{ex.GetType().Name}"));
        }
    }

    public Task EnsureDefaultRulesExistAsync(DateTime utcNow, CancellationToken ct) =>
        alertEvaluator.EnsureDefaultRulesExistAsync(utcNow, ct);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Monitoring probe '{ProbeName}' failed.")]
    private static partial void LogProbeFailure(ILogger logger, string probeName, Exception exception);


}
