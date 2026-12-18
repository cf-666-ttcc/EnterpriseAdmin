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
using EnterpriseAdmin.Api.Modules.System.Domain;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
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
    SystemSettingValidator settings,
    AppMetrics appMetrics,
    IOptions<StorageOptions> storageOptions,
    IOptions<HangfireOptions> hangfireOptions,
    IHostEnvironment hostEnvironment,
    TimeProvider clock,
    ILogger<MonitoringSamplerService> logger,
    IFileStorage? fileStorage = null,
    JobStorage? jobStorage = null,
    IAuditWriter? auditWriter = null)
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
                await EvaluateAlertRulesAsync(sampledAtUtc, traceId, ct);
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
                    new DatabaseProbeSample(Ready: true, DurationMs: Math.Round(sw.Elapsed.TotalMilliseconds, 2)),
                    sampledAtUtc);
                return true;
            }

            var detail = report.Entries.Values.FirstOrDefault().Description ?? "PostgreSQL 就绪探针返回不健康状态";
            snapshotStore.RecordDatabaseFailure(sampledAtUtc, detail, traceId);
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            LogProbeFailure(logger, "database", ex);
            snapshotStore.RecordDatabaseFailure(sampledAtUtc, $"PostgreSQL 就绪探测失败：{ex.GetType().Name}", traceId);
            return false;
        }
    }

    private async Task<(int HttpWindowSeconds, int LowTrafficMinSamples)> ResolveSamplingSettingsAsync(
        bool dbReady,
        CancellationToken ct)
    {
        var defaultWindow = int.Parse(
            settings.Definitions.TryGetValue(MonitoringModule.SettingHttpWindowSeconds, out var winDef)
                ? winDef.DefaultValue
                : "300",
            CultureInfo.InvariantCulture);
        var defaultMinSamples = int.Parse(
            settings.Definitions.TryGetValue(MonitoringModule.SettingLowTrafficMinSamples, out var minDef)
                ? minDef.DefaultValue
                : "20",
            CultureInfo.InvariantCulture);

        if (!dbReady)
        {
            return (defaultWindow, defaultMinSamples);
        }

        try
        {
            var windowRaw = await settings.GetValueAsync(db, MonitoringModule.SettingHttpWindowSeconds, ct);
            var minRaw = await settings.GetValueAsync(db, MonitoringModule.SettingLowTrafficMinSamples, ct);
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
                    aggregateStats = await QueryFileAggregateStatsAsync(sampledAtUtc, ct);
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
                new FileStorageProbeSample(
                    Enabled: fileStorage is not null,
                    Ready: ready,
                    Provider: opts.Provider,
                    MinFreeSpaceMb: opts.MinFreeSpaceMb,
                    AvailableFreeSpaceBytes: availableFreeSpaceBytes,
                    ProbeDurationMs: Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                    AggregateStatsAvailable: aggregateAvailable,
                    AggregateStats: aggregateStats,
                    AggregateStatsNote: aggregateNote),
                sampledAtUtc);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            LogProbeFailure(logger, "file_storage", ex);
            snapshotStore.RecordFileStorageFailure(sampledAtUtc, $"文件存储探测失败：{ex.GetType().Name}");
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

    private async Task<FileStorageAggregateStatsDto> QueryFileAggregateStatsAsync(DateTime utcNow, CancellationToken ct)
    {
        var grouped = await db.Files
            .AsNoTracking()
            .GroupBy(f => f.Status)
            .Select(g => new { Status = g.Key, Count = g.Count(), Bytes = g.Sum(x => x.SizeBytes) })
            .ToListAsync(ct);

        var byStatus = grouped.ToDictionary(x => x.Status, StringComparer.OrdinalIgnoreCase);
        var linkedCount = await db.FileLinks
            .AsNoTracking()
            .Select(l => l.FileId)
            .Distinct()
            .CountAsync(ct);

        var pendingCleanupCount = await db.Files
            .AsNoTracking()
            .CountAsync(f => (f.Status == "Active" || f.Status == "Deleted")
                && f.ExpiresAtUtc != null
                && f.ExpiresAtUtc <= utcNow
                && !db.FileLinks.Any(l => l.FileId == f.Id), ct);

        return new FileStorageAggregateStatsDto(
            ActiveBytes: byStatus.TryGetValue("Active", out var active) ? active.Bytes : 0,
            ActiveCount: active?.Count ?? 0,
            LinkedCount: linkedCount,
            DeletedCount: byStatus.TryGetValue("Deleted", out var deleted) ? deleted.Count : 0,
            ExpiredCount: byStatus.TryGetValue("Expired", out var expired) ? expired.Count : 0,
            MissingCount: byStatus.TryGetValue("Missing", out var missing) ? missing.Count : 0,
            PendingCleanupCount: pendingCleanupCount);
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
                new ApiPerformanceSample(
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
                sampledAtUtc);
        }
        catch (Exception ex)
        {
            LogProbeFailure(logger, "api_performance", ex);
            snapshotStore.RecordApiPerformanceFailure(sampledAtUtc, $"API 性能窗口聚合失败：{ex.GetType().Name}");
        }
    }

    private async Task ProbeBackgroundProcessingAsync(DateTime sampledAtUtc, bool dbReady, CancellationToken ct)
    {
        try
        {
            var storage = jobStorage;
            if (storage is null)
            {
                snapshotStore.RecordBackgroundProcessingFailure(sampledAtUtc, "Hangfire JobStorage 未初始化，无法采集队列与 Worker 状态");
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
                    var hbUtc = NormalizeToUtc(server.Heartbeat.Value);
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
                new BackgroundProcessingSample(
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
                sampledAtUtc);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogProbeFailure(logger, "background_processing", ex);
            snapshotStore.RecordBackgroundProcessingFailure(sampledAtUtc, $"后台队列与 Worker 采集失败：{ex.GetType().Name}");
        }
    }

    private async Task EvaluateAlertRulesAsync(DateTime sampledAtUtc, string traceId, CancellationToken ct)
    {
        try
        {
            await EnsureDefaultRulesExistAsync(sampledAtUtc, ct);

            var rules = await db.AlertRules
                .OrderBy(r => r.RuleKey)
                .ToListAsync(ct);

            var openIncidents = await db.AlertIncidents
                .Where(i => i.Status != AlertIncidentStatus.Resolved)
                .ToListAsync(ct);

            var openByRuleAndScope = openIncidents
                .ToDictionary(i => (i.RuleId, i.Scope));

            var snap = snapshotStore.GetSnapshot();

            // Flush any transient in-process DB outage detected while PostgreSQL was unreachable
            if (snap.Database.LastAttemptSucceeded && snap.Database.LastSuccessValue?.Ready == true)
            {
                var pendingOutage = snapshotStore.ConsumePendingDatabaseOutage();
                if (pendingOutage is not null)
                {
                    var dbRule = rules.FirstOrDefault(r => string.Equals(r.RuleKey, DefaultAlertRuleCatalog.RuleDbReadiness, StringComparison.Ordinal));
                    if (dbRule is not null && dbRule.IsEnabled)
                    {
                        await RecordRecoveredTransientDatabaseOutageAsync(
                            dbRule,
                            pendingOutage,
                            sampledAtUtc,
                            openByRuleAndScope,
                            ct);
                    }
                }
            }

            foreach (var rule in rules)
            {
                // Disabled rules MUST NOT resolve existing open incidents and do not evaluate new samples.
                if (!rule.IsEnabled)
                {
                    continue;
                }

                var evalInput = ExtractEvaluationInput(rule, snap, httpMetricsStore);
                if (!evalInput.CanEvaluate || !evalInput.SampleAtUtc.HasValue || !evalInput.ObservedValue.HasValue)
                {
                    // Missing/failed/stale/no-traffic/low-traffic samples MUST NEVER resolve open incidents.
                    rule.LastEvaluatedAtUtc = sampledAtUtc;
                    continue;
                }

                // Deduplicate repeated evaluation of the exact same sample timestamp
                if (rule.LastEvaluatedSampleAtUtc.HasValue && evalInput.SampleAtUtc.Value <= rule.LastEvaluatedSampleAtUtc.Value)
                {
                    continue;
                }

                rule.LastEvaluatedAtUtc = sampledAtUtc;
                rule.LastEvaluatedSampleAtUtc = evalInput.SampleAtUtc.Value;

                var observed = evalInput.ObservedValue.Value;
                var isBreached = AlertComparisonOperators.IsBreached(rule.ComparisonOperator, observed, rule.Threshold);
                var openKey = (rule.Id, rule.Scope);
                openByRuleAndScope.TryGetValue(openKey, out var existingOpen);

                if (isBreached)
                {
                    rule.ConsecutiveBreachCount++;
                    if (rule.ConsecutiveBreachCount >= Math.Max(1, rule.ConsecutiveBreachesRequired))
                    {
                        if (existingOpen is not null)
                        {
                            existingOpen.LastSampleAtUtc = evalInput.SampleAtUtc.Value;
                            existingOpen.LastObservedAtUtc = sampledAtUtc;
                            existingOpen.LastObservedValue = observed;
                            existingOpen.SampleCount = evalInput.SampleCount;
                            existingOpen.UpdatedAtUtc = sampledAtUtc;
                        }
                        else
                        {
                            var triggerReason = BuildTriggerReason(rule, observed, evalInput.SampleCount);
                            var incident = new AlertIncident
                            {
                                Id = Guid.CreateVersion7(),
                                RuleId = rule.Id,
                                RuleKey = rule.RuleKey,
                                RuleName = rule.Name,
                                Scope = rule.Scope,
                                MetricKey = rule.MetricKey,
                                Unit = rule.Unit,
                                Severity = rule.Severity,
                                Status = AlertIncidentStatus.Active,
                                DataSource = evalInput.DataSource,
                                TriggeredAtUtc = evalInput.SampleAtUtc.Value,
                                TriggerReason = triggerReason,
                                TriggerValue = observed,
                                ThresholdSnapshot = rule.Threshold,
                                ComparisonOperatorSnapshot = rule.ComparisonOperator,
                                LastSampleAtUtc = evalInput.SampleAtUtc.Value,
                                LastObservedAtUtc = sampledAtUtc,
                                LastObservedValue = observed,
                                SampleCount = evalInput.SampleCount,
                                CorrelationTraceId = traceId,
                                RelatedResourceType = "AlertRule",
                                RelatedResourceId = rule.RuleKey,
                                RelatedJobType = null,
                                RowVersion = Guid.NewGuid(),
                                CreatedAtUtc = sampledAtUtc,
                                UpdatedAtUtc = sampledAtUtc
                            };
                            db.AlertIncidents.Add(incident);
                            openByRuleAndScope[openKey] = incident;
                            StageAlertAudit(
                                action: "alerts.triggered",
                                incident: incident,
                                traceId: traceId);
                        }
                    }
                }
                else
                {
                    // Only a NEW valid sample proving the condition returned to normal resolves an open incident.
                    rule.ConsecutiveBreachCount = 0;
                    if (existingOpen is not null)
                    {
                        existingOpen.Status = AlertIncidentStatus.Resolved;
                        existingOpen.ResolvedAtUtc = evalInput.SampleAtUtc.Value;
                        existingOpen.ResolvedReason = BuildResolvedReason(rule, observed, evalInput.SampleCount);
                        existingOpen.LastSampleAtUtc = evalInput.SampleAtUtc.Value;
                        existingOpen.LastObservedAtUtc = sampledAtUtc;
                        existingOpen.LastObservedValue = observed;
                        existingOpen.SampleCount = evalInput.SampleCount;
                        existingOpen.UpdatedAtUtc = sampledAtUtc;
                        openByRuleAndScope.Remove(openKey);
                        StageAlertAudit(
                            action: "alerts.resolved",
                            incident: existingOpen,
                            traceId: traceId);
                    }
                }
            }

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                // Concurrent instance inserted an open incident for the same (RuleId, Scope); safely ignore duplicate creation.
                LogConcurrentIncidentCollision(logger, ex);
                db.ChangeTracker.Clear();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogEvaluationFailure(logger, ex);
        }
    }

    private async Task RecordRecoveredTransientDatabaseOutageAsync(
        AlertRule dbRule,
        PendingDatabaseOutage outage,
        DateTime recoveredAtUtc,
        Dictionary<(Guid RuleId, string Scope), AlertIncident> openByRuleAndScope,
        CancellationToken ct)
    {
        var key = (dbRule.Id, dbRule.Scope);
        if (openByRuleAndScope.TryGetValue(key, out var existingOpen))
        {
            existingOpen.Status = AlertIncidentStatus.Resolved;
            existingOpen.ResolvedAtUtc = recoveredAtUtc;
            existingOpen.ResolvedReason = "PostgreSQL 就绪探针恢复健康（ready=1）";
            existingOpen.LastSampleAtUtc = recoveredAtUtc;
            existingOpen.LastObservedAtUtc = recoveredAtUtc;
            existingOpen.LastObservedValue = 1m;
            existingOpen.UpdatedAtUtc = recoveredAtUtc;
            openByRuleAndScope.Remove(key);
            StageAlertAudit(
                action: "alerts.resolved",
                incident: existingOpen,
                traceId: outage.TraceId);
            return;
        }

        // Insert a historical resolved outage incident recording observed outage start & recovery times
        var resolvedIncident = new AlertIncident
        {
            Id = Guid.CreateVersion7(),
            RuleId = dbRule.Id,
            RuleKey = dbRule.RuleKey,
            RuleName = dbRule.Name,
            Scope = dbRule.Scope,
            MetricKey = dbRule.MetricKey,
            Unit = dbRule.Unit,
            Severity = dbRule.Severity,
            Status = AlertIncidentStatus.Resolved,
            DataSource = DataSourceDatabase,
            TriggeredAtUtc = outage.StartedAtUtc,
            TriggerReason = $"数据库就绪中断：{outage.FailureSummary}",
            TriggerValue = 0m,
            ThresholdSnapshot = dbRule.Threshold,
            ComparisonOperatorSnapshot = dbRule.ComparisonOperator,
            LastSampleAtUtc = recoveredAtUtc,
            LastObservedAtUtc = recoveredAtUtc,
            LastObservedValue = 1m,
            ResolvedAtUtc = recoveredAtUtc,
            ResolvedReason = "PostgreSQL 就绪探针恢复健康（ready=1）",
            CorrelationTraceId = outage.TraceId,
            RelatedResourceType = "SystemDependency",
            RelatedResourceId = "postgres",
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = recoveredAtUtc,
            UpdatedAtUtc = recoveredAtUtc
        };
        db.AlertIncidents.Add(resolvedIncident);
        StageAlertAudit(
            action: "alerts.resolved",
            incident: resolvedIncident,
            traceId: outage.TraceId);
        await Task.CompletedTask;
    }

    private void StageAlertAudit(string action, AlertIncident incident, string? traceId)
    {
        var effectiveTraceId = !string.IsNullOrWhiteSpace(traceId)
            ? traceId
            : incident.CorrelationTraceId ?? $"monitoring:{incident.Id:N}";
        auditWriter?.Stage(
            actorId: null,
            actorName: "system",
            action: action,
            resourceType: "AlertIncident",
            resourceId: incident.Id.ToString("D"),
            outcome: "Success",
            traceId: effectiveTraceId,
            metadata: new Dictionary<string, object?>
            {
                ["alertIncidentId"] = incident.Id,
                ["alertRuleKey"] = incident.RuleKey,
                ["alertScope"] = incident.Scope,
                ["alertStatus"] = incident.Status.ToString()
            });
    }

    public async Task EnsureDefaultRulesExistAsync(DateTime utcNow, CancellationToken ct)
    {
        var existingKeys = await db.AlertRules
            .AsNoTracking()
            .Select(r => r.RuleKey)
            .ToListAsync(ct);

        var keySet = existingKeys.ToHashSet(StringComparer.Ordinal);
        var added = false;
        foreach (var spec in DefaultAlertRuleCatalog.All)
        {
            if (keySet.Contains(spec.RuleKey))
            {
                continue;
            }

            db.AlertRules.Add(DefaultAlertRuleCatalog.CreateEntity(spec, utcNow));
            added = true;
        }

        if (!added)
        {
            return;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
        }
    }

    private sealed record MetricEvaluationInput(
        bool CanEvaluate,
        decimal? ObservedValue,
        long? SampleCount,
        DateTime? SampleAtUtc,
        string DataSource);

    private static MetricEvaluationInput ExtractEvaluationInput(
        AlertRule rule,
        (SignalSampleRecord<DatabaseProbeSample> Database,
            SignalSampleRecord<FileStorageProbeSample> FileStorage,
            SignalSampleRecord<ApiPerformanceSample> ApiPerformance,
            SignalSampleRecord<BackgroundProcessingSample> BackgroundProcessing,
            PendingDatabaseOutage? PendingDbOutage) snap,
        RuntimeHttpMetricsStore httpMetricsStore)
    {
        switch (rule.MetricKey)
        {
            case DefaultAlertRuleCatalog.MetricDatabaseReady:
                if (!snap.Database.LastAttemptAtUtc.HasValue)
                {
                    return new(false, null, null, null, DataSourceDatabase);
                }
                if (!snap.Database.LastAttemptSucceeded)
                {
                    return new(true, 0m, 1, snap.Database.LastAttemptAtUtc.Value, DataSourceDatabase);
                }
                return snap.Database.LastSuccessValue is not null && snap.Database.LastSuccessAtUtc.HasValue
                    ? new(true, snap.Database.LastSuccessValue.Ready ? 1m : 0m, 1, snap.Database.LastSuccessAtUtc.Value, DataSourceDatabase)
                    : new(false, null, null, null, DataSourceDatabase);

            case DefaultAlertRuleCatalog.MetricFileStorageReady:
                if (!snap.FileStorage.LastAttemptSucceeded || snap.FileStorage.LastSuccessValue is null || !snap.FileStorage.LastSuccessAtUtc.HasValue)
                {
                    return new(false, null, null, null, DataSourceFileStorage);
                }
                return new(true, snap.FileStorage.LastSuccessValue.Ready ? 1m : 0m, 1, snap.FileStorage.LastSuccessAtUtc.Value, DataSourceFileStorage);

            case DefaultAlertRuleCatalog.MetricApiServerErrorRatePct:
                if (!snap.ApiPerformance.LastAttemptSucceeded || snap.ApiPerformance.LastSuccessValue is null || !snap.ApiPerformance.LastSuccessAtUtc.HasValue)
                {
                    return new(false, null, null, null, DataSourceApiWindow);
                }
                var apiErr = snap.ApiPerformance.LastSuccessValue;
                var errTotal = apiErr.TotalRequests;
                var errRate = apiErr.ServerErrorRatePercent;
                if (rule.ObservationWindowSeconds != apiErr.WindowSeconds)
                {
                    var ruleWin = httpMetricsStore.GetSnapshot(rule.ObservationWindowSeconds, maxRoutes: 1);
                    errTotal = ruleWin.TotalRequests;
                    errRate = ruleWin.ServerErrorRatePercent;
                }
                if (errTotal <= 0 || errTotal < rule.MinSampleCount || !errRate.HasValue)
                {
                    return new(false, null, errTotal, snap.ApiPerformance.LastSuccessAtUtc.Value, DataSourceApiWindow);
                }
                return new(true, Convert.ToDecimal(errRate.Value, CultureInfo.InvariantCulture), errTotal, snap.ApiPerformance.LastSuccessAtUtc.Value, DataSourceApiWindow);

            case DefaultAlertRuleCatalog.MetricApiP95LatencyMs:
                if (!snap.ApiPerformance.LastAttemptSucceeded || snap.ApiPerformance.LastSuccessValue is null || !snap.ApiPerformance.LastSuccessAtUtc.HasValue)
                {
                    return new(false, null, null, null, DataSourceApiWindow);
                }
                var apiLat = snap.ApiPerformance.LastSuccessValue;
                var latTotal = apiLat.TotalRequests;
                var p95 = apiLat.P95LatencyMs;
                if (rule.ObservationWindowSeconds != apiLat.WindowSeconds)
                {
                    var ruleWin = httpMetricsStore.GetSnapshot(rule.ObservationWindowSeconds, maxRoutes: 1);
                    latTotal = ruleWin.TotalRequests;
                    p95 = ruleWin.P95LatencyMs;
                }
                if (latTotal <= 0 || latTotal < rule.MinSampleCount || !p95.HasValue)
                {
                    return new(false, null, latTotal, snap.ApiPerformance.LastSuccessAtUtc.Value, DataSourceApiWindow);
                }
                return new(true, Convert.ToDecimal(p95.Value, CultureInfo.InvariantCulture), latTotal, snap.ApiPerformance.LastSuccessAtUtc.Value, DataSourceApiWindow);

            case DefaultAlertRuleCatalog.MetricJobsExecutableCount:
                if (!snap.BackgroundProcessing.LastAttemptSucceeded || snap.BackgroundProcessing.LastSuccessValue is null || !snap.BackgroundProcessing.LastSuccessAtUtc.HasValue)
                {
                    return new(false, null, null, null, DataSourceBackgroundQueue);
                }
                return new(true, snap.BackgroundProcessing.LastSuccessValue.ExecutableNowCount, null, snap.BackgroundProcessing.LastSuccessAtUtc.Value, DataSourceBackgroundQueue);

            case DefaultAlertRuleCatalog.MetricWorkerActiveServers:
                if (!snap.BackgroundProcessing.LastAttemptSucceeded || snap.BackgroundProcessing.LastSuccessValue is null || !snap.BackgroundProcessing.LastSuccessAtUtc.HasValue)
                {
                    return new(false, null, null, null, DataSourceBackgroundQueue);
                }
                var bg = snap.BackgroundProcessing.LastSuccessValue;
                if (!bg.HangfireServerEnabled)
                {
                    return new(false, null, null, snap.BackgroundProcessing.LastSuccessAtUtc.Value, DataSourceBackgroundQueue);
                }
                return new(true, bg.ActiveServerCount, null, snap.BackgroundProcessing.LastSuccessAtUtc.Value, DataSourceBackgroundQueue);

            default:
                return new(false, null, null, null, "unknown");
        }
    }

    private static string BuildTriggerReason(AlertRule rule, decimal observed, long? sampleCount)
    {
        var expr = AlertComparisonOperators.FormatExpression(rule.ComparisonOperator, rule.Threshold, rule.Unit);
        var sampleSuffix = sampleCount.HasValue ? $"（窗口样本量：{sampleCount.Value}）" : string.Empty;
        return $"指标 {rule.MetricKey} 观测值 {observed:0.####} {rule.Unit} 连续 {rule.ConsecutiveBreachCount} 次满足触发条件 {expr}{sampleSuffix}".Trim();
    }

    private static string BuildResolvedReason(AlertRule rule, decimal observed, long? sampleCount)
    {
        var expr = AlertComparisonOperators.FormatExpression(rule.ComparisonOperator, rule.Threshold, rule.Unit);
        var sampleSuffix = sampleCount.HasValue ? $"（窗口样本量：{sampleCount.Value}）" : string.Empty;
        return $"新有效样本证明指标 {rule.MetricKey} 恢复至 {observed:0.####} {rule.Unit}，已不再满足触发条件 {expr}{sampleSuffix}".Trim();
    }

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    [LoggerMessage(Level = LogLevel.Warning, Message = "Monitoring probe '{ProbeName}' failed.")]
    private static partial void LogProbeFailure(ILogger logger, string probeName, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Alert evaluation skipped save due to concurrent open incident insertion.")]
    private static partial void LogConcurrentIncidentCollision(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Alert rule evaluation failed during monitoring sample cycle.")]
    private static partial void LogEvaluationFailure(ILogger logger, Exception exception);
}
