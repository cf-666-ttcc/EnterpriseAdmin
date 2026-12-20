using EnterpriseAdmin.Api.Modules.Monitoring.Dtos;
using EnterpriseAdmin.Api.Modules.Monitoring.Entities;

namespace EnterpriseAdmin.Api.Modules.Monitoring.Services;

public sealed record DatabaseProbeSample(
    bool Ready,
    double DurationMs);

public sealed record FileStorageProbeSample(
    bool Enabled,
    bool Ready,
    string Provider,
    int MinFreeSpaceMb,
    long? AvailableFreeSpaceBytes,
    double ProbeDurationMs,
    bool AggregateStatsAvailable,
    FileStorageAggregateStatsDto? AggregateStats,
    string? AggregateStatsNote);

public sealed record ApiPerformanceSample(
    int WindowSeconds,
    int LowTrafficMinSamples,
    long TotalRequests,
    long ServerErrorCount,
    double? ServerErrorRatePercent,
    double? P95LatencyMs,
    long ClientErrorCount,
    long AuthDeniedCount,
    long ValidationAndOther4xxCount,
    DateTime? LastRequestRecordedAtUtc,
    IReadOnlyList<RoutePerformanceDto> TopRoutes);

public sealed record BackgroundProcessingSample(
    bool HangfireServerEnabled,
    string WorkerState,
    int ActiveServerCount,
    int TotalWorkers,
    DateTime? LatestServerHeartbeatUtc,
    long PendingTotalCount,
    long ExecutableNowCount,
    long WaitingRetryBackoffCount,
    long ProcessingCount,
    long FailedJobCount,
    bool AppJobStatsAvailable,
    int? AppJobsPendingCount,
    int? AppJobsRunningCount,
    int? AppJobsSucceededLast24hCount,
    int? AppJobsFailedLast24hCount,
    double? OldestPendingAppJobAgeSeconds,
    int? RecurringTaskCount,
    int? EnabledRecurringTaskCount,
    IReadOnlyList<JobTypeSummaryDto> AppJobsByType,
    string? AppJobStatsNote);

public sealed record PendingDatabaseOutage(
    DateTime StartedAtUtc,
    DateTime LastObservedFailedAtUtc,
    string FailureSummary,
    string? TraceId);

public sealed record SuccessfulMonitoringSample<TSample>(TSample Value, DateTime SampledAtUtc);

public sealed record FailedMonitoringSample(DateTime AttemptedAtUtc, string ErrorSummary, string? TraceId = null);

public sealed record SignalSampleRecord<T>(
    T? LastSuccessValue,
    DateTime? LastSuccessAtUtc,
    DateTime? LastAttemptAtUtc,
    bool LastAttemptSucceeded,
    string? LastErrorSummary)
{
    public static readonly SignalSampleRecord<T> Empty = new(default, null, null, false, null);

    public SignalSampleStatus ResolveStatus(DateTime nowUtc, int staleAfterSeconds, bool isNoTraffic = false)
    {
        if (!LastAttemptAtUtc.HasValue)
        {
            return SignalSampleStatus.NotCollected;
        }

        if (!LastAttemptSucceeded)
        {
            return SignalSampleStatus.Failed;
        }

        if (!LastSuccessAtUtc.HasValue)
        {
            return SignalSampleStatus.NotCollected;
        }

        if (IsStale(nowUtc, staleAfterSeconds))
        {
            return SignalSampleStatus.Stale;
        }

        return isNoTraffic ? SignalSampleStatus.NoTraffic : SignalSampleStatus.Ok;
    }

    public bool IsStale(DateTime nowUtc, int staleAfterSeconds) =>
        LastSuccessAtUtc.HasValue && (nowUtc - LastSuccessAtUtc.Value).TotalSeconds > staleAfterSeconds;
}

/// <summary>
/// Thread-safe in-memory store holding the latest real sample per signal group.
/// Preserves the last successful value and its true LastSuccessAtUtc when subsequent probes fail
/// or go stale; page refreshes never overwrite LastSuccessAtUtc.
/// </summary>
public sealed class MonitoringSnapshotStore
{
    private readonly Lock _gate = new();

    public DateTime ProcessStartedAtUtc { get; } = DateTime.UtcNow;

    private SignalSampleRecord<DatabaseProbeSample> _database = SignalSampleRecord<DatabaseProbeSample>.Empty;
    private SignalSampleRecord<FileStorageProbeSample> _fileStorage = SignalSampleRecord<FileStorageProbeSample>.Empty;
    private SignalSampleRecord<ApiPerformanceSample> _apiPerformance = SignalSampleRecord<ApiPerformanceSample>.Empty;
    private SignalSampleRecord<BackgroundProcessingSample> _backgroundProcessing = SignalSampleRecord<BackgroundProcessingSample>.Empty;
    private PendingDatabaseOutage? _pendingDatabaseOutage;

    public void RecordDatabaseSuccess(SuccessfulMonitoringSample<DatabaseProbeSample> sample)
    {
        lock (_gate)
        {
            _database = new(sample.Value, sample.SampledAtUtc, sample.SampledAtUtc, true, null);
        }
    }

    public void RecordDatabaseFailure(FailedMonitoringSample sample)
    {
        lock (_gate)
        {
            _database = new(
                _database.LastSuccessValue,
                _database.LastSuccessAtUtc,
                sample.AttemptedAtUtc,
                false,
                sample.ErrorSummary);
            _pendingDatabaseOutage = _pendingDatabaseOutage is null
                ? new PendingDatabaseOutage(sample.AttemptedAtUtc, sample.AttemptedAtUtc, sample.ErrorSummary, sample.TraceId)
                : _pendingDatabaseOutage with { LastObservedFailedAtUtc = sample.AttemptedAtUtc, FailureSummary = sample.ErrorSummary };
        }
    }

    public PendingDatabaseOutage? PeekPendingDatabaseOutage()
    {
        lock (_gate) return _pendingDatabaseOutage;
    }

    public PendingDatabaseOutage? ConsumePendingDatabaseOutage()
    {
        lock (_gate)
        {
            var current = _pendingDatabaseOutage;
            _pendingDatabaseOutage = null;
            return current;
        }
    }

    public void RecordFileStorageSuccess(SuccessfulMonitoringSample<FileStorageProbeSample> sample)
    {
        lock (_gate)
        {
            _fileStorage = new(sample.Value, sample.SampledAtUtc, sample.SampledAtUtc, true, null);
        }
    }

    public void RecordFileStorageFailure(FailedMonitoringSample sample)
    {
        lock (_gate)
        {
            _fileStorage = new(
                _fileStorage.LastSuccessValue,
                _fileStorage.LastSuccessAtUtc,
                sample.AttemptedAtUtc,
                false,
                sample.ErrorSummary);
        }
    }

    public void RecordApiPerformanceSuccess(SuccessfulMonitoringSample<ApiPerformanceSample> sample)
    {
        lock (_gate)
        {
            _apiPerformance = new(sample.Value, sample.SampledAtUtc, sample.SampledAtUtc, true, null);
        }
    }

    public void RecordApiPerformanceFailure(FailedMonitoringSample sample)
    {
        lock (_gate)
        {
            _apiPerformance = new(
                _apiPerformance.LastSuccessValue,
                _apiPerformance.LastSuccessAtUtc,
                sample.AttemptedAtUtc,
                false,
                sample.ErrorSummary);
        }
    }

    public void RecordBackgroundProcessingSuccess(SuccessfulMonitoringSample<BackgroundProcessingSample> sample)
    {
        lock (_gate)
        {
            _backgroundProcessing = new(sample.Value, sample.SampledAtUtc, sample.SampledAtUtc, true, null);
        }
    }

    public void RecordBackgroundProcessingFailure(FailedMonitoringSample sample)
    {
        lock (_gate)
        {
            _backgroundProcessing = new(
                _backgroundProcessing.LastSuccessValue,
                _backgroundProcessing.LastSuccessAtUtc,
                sample.AttemptedAtUtc,
                false,
                sample.ErrorSummary);
        }
    }

    public (
        SignalSampleRecord<DatabaseProbeSample> Database,
        SignalSampleRecord<FileStorageProbeSample> FileStorage,
        SignalSampleRecord<ApiPerformanceSample> ApiPerformance,
        SignalSampleRecord<BackgroundProcessingSample> BackgroundProcessing,
        PendingDatabaseOutage? PendingDbOutage) GetSnapshot()
    {
        lock (_gate)
        {
            return (_database, _fileStorage, _apiPerformance, _backgroundProcessing, _pendingDatabaseOutage);
        }
    }
}

public sealed record DefaultAlertRuleSpec(
    string RuleKey,
    string Name,
    string Description,
    string Scope,
    string MetricKey,
    string ComparisonOperator,
    string Unit,
    decimal Threshold,
    int ConsecutiveBreachesRequired,
    int ObservationWindowSeconds,
    int MinSampleCount,
    string Severity,
    string StatusRangeNote);

/// <summary>
/// Configurable initial default alert rules.
/// All thresholds start with IsThresholdConfirmed=false and must be tuned against actual baselines;
/// they are explicitly NOT production SLA standards.
/// </summary>
public static class DefaultAlertRuleCatalog
{
    public const string RuleDbReadiness = "db.readiness";
    public const string RuleFileStorageReadiness = "file_storage.readiness";
    public const string RuleApiServerErrorRate = "api.server_error_rate";
    public const string RuleApiP95Latency = "api.p95_latency";
    public const string RuleJobsExecutableBacklog = "jobs.executable_backlog";
    public const string RuleWorkerHeartbeat = "worker.heartbeat";

    public const string MetricDatabaseReady = "database.ready";
    public const string MetricFileStorageReady = "file_storage.ready";
    public const string MetricApiServerErrorRatePct = "api.server_error_rate_pct";
    public const string MetricApiP95LatencyMs = "api.p95_latency_ms";
    public const string MetricJobsExecutableCount = "jobs.executable_count";
    public const string MetricWorkerActiveServers = "worker.active_servers";

    public static readonly IReadOnlyList<DefaultAlertRuleSpec> All =
    [
        new(
            RuleKey: RuleDbReadiness,
            Name: "数据库就绪异常",
            Description: "PostgreSQL 数据库就绪探针不可用时触发（可配置初值，请结合实际运维目标确认）。",
            Scope: "database",
            MetricKey: MetricDatabaseReady,
            ComparisonOperator: AlertComparisonOperators.Equal,
            Unit: "status",
            Threshold: 0m,
            ConsecutiveBreachesRequired: 1,
            ObservationWindowSeconds: 60,
            MinSampleCount: 0,
            Severity: AlertSeverities.Critical,
            StatusRangeNote: "仅检查 PostgreSQL 连接就绪（0=未就绪，1=就绪），独立于 API 进程存活状态。"),
        new(
            RuleKey: RuleFileStorageReadiness,
            Name: "私有文件存储就绪异常",
            Description: "本地私有存储不可写或剩余磁盘空间低于配置下限时触发（可配置初值）。",
            Scope: "file_storage",
            MetricKey: MetricFileStorageReady,
            ComparisonOperator: AlertComparisonOperators.Equal,
            Unit: "status",
            Threshold: 0m,
            ConsecutiveBreachesRequired: 2,
            ObservationWindowSeconds: 60,
            MinSampleCount: 0,
            Severity: AlertSeverities.Critical,
            StatusRangeNote: "基于 FileStorageHealthCheck（0=未就绪，1=就绪）；仅统计存储状态，不访问业务文件内容。"),
        new(
            RuleKey: RuleApiServerErrorRate,
            Name: "API 服务端错误率偏高",
            Description: "观察窗口内 /api/* 服务端 5xx 错误率达到阈值时触发（可配置初值，非生产标准）。",
            Scope: "api:/api/*",
            MetricKey: MetricApiServerErrorRatePct,
            ComparisonOperator: AlertComparisonOperators.GreaterThanOrEqual,
            Unit: "%",
            Threshold: 5m,
            ConsecutiveBreachesRequired: 2,
            ObservationWindowSeconds: 300,
            MinSampleCount: 20,
            Severity: AlertSeverities.Critical,
            StatusRangeNote: "仅统计 HTTP 500-599 服务端错误；401/403 权限拒绝与 400/422 参数错误仅计入诊断统计；窗口请求量低于最小样本量时不触发。"),
        new(
            RuleKey: RuleApiP95Latency,
            Name: "API P95 响应耗时偏高",
            Description: "观察窗口内 /api/* 请求 P95 耗时达到阈值时触发（可配置初值，非生产标准）。",
            Scope: "api:/api/*",
            MetricKey: MetricApiP95LatencyMs,
            ComparisonOperator: AlertComparisonOperators.GreaterThanOrEqual,
            Unit: "ms",
            Threshold: 1500m,
            ConsecutiveBreachesRequired: 2,
            ObservationWindowSeconds: 300,
            MinSampleCount: 20,
            Severity: AlertSeverities.Warning,
            StatusRangeNote: "统计 /api/* 请求 P95 耗时（约 95% 请求耗时不超过该值）；窗口请求量低于最小样本量时不触发。"),
        new(
            RuleKey: RuleJobsExecutableBacklog,
            Name: "后台可执行任务积压",
            Description: "Hangfire 当前可执行队列（Enqueued）积压数达到阈值时触发（可配置初值，非生产标准）。",
            Scope: "jobs:hangfire",
            MetricKey: MetricJobsExecutableCount,
            ComparisonOperator: AlertComparisonOperators.GreaterThanOrEqual,
            Unit: "jobs",
            Threshold: 50m,
            ConsecutiveBreachesRequired: 2,
            ObservationWindowSeconds: 60,
            MinSampleCount: 0,
            Severity: AlertSeverities.Warning,
            StatusRangeNote: "仅统计当前可立即领取的 Enqueued 任务数，不包含等待重试退避（Scheduled）及正常执行中（Processing）的长任务。"),
        new(
            RuleKey: RuleWorkerHeartbeat,
            Name: "后台 Worker 活跃实例为零",
            Description: "启用 Hangfire Server 模式下无活跃心跳 Worker 时触发（可配置初值）。",
            Scope: "worker:hangfire",
            MetricKey: MetricWorkerActiveServers,
            ComparisonOperator: AlertComparisonOperators.Equal,
            Unit: "servers",
            Threshold: 0m,
            ConsecutiveBreachesRequired: 2,
            ObservationWindowSeconds: 60,
            MinSampleCount: 0,
            Severity: AlertSeverities.Critical,
            StatusRangeNote: "仅在 Hangfire:EnableServer=true 时评估；根据 Hangfire Server 心跳判断活跃数，不误判正在执行的正常长任务。")
    ];

    public static AlertRule CreateEntity(DefaultAlertRuleSpec spec, DateTime utcNow) => new()
    {
        Id = Guid.CreateVersion7(),
        RuleKey = spec.RuleKey,
        Name = spec.Name,
        Description = spec.Description,
        Scope = spec.Scope,
        MetricKey = spec.MetricKey,
        ComparisonOperator = spec.ComparisonOperator,
        Unit = spec.Unit,
        Threshold = spec.Threshold,
        ConsecutiveBreachesRequired = spec.ConsecutiveBreachesRequired,
        ObservationWindowSeconds = spec.ObservationWindowSeconds,
        MinSampleCount = spec.MinSampleCount,
        Severity = spec.Severity,
        IsEnabled = true,
        IsThresholdConfirmed = false,
        StatusRangeNote = spec.StatusRangeNote,
        ConsecutiveBreachCount = 0,
        RowVersion = Guid.NewGuid(),
        CreatedAtUtc = utcNow,
        UpdatedAtUtc = utcNow
    };
}
