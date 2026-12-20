using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Modules.Monitoring.Entities;

namespace EnterpriseAdmin.Api.Modules.Monitoring.Dtos;

public enum SignalSampleStatus
{
    NotCollected = 0,
    Ok = 1,
    NoTraffic = 2,
    Stale = 3,
    Failed = 4,
    NotConfigured = 5
}

public sealed record ServiceLivenessDto(
    string ServiceName,
    string Version,
    string Edition,
    string Environment,
    int ProcessId,
    DateTime StartedAtUtc,
    long UptimeSeconds,
    string LiveStatus,
    string DataSource,
    string InAppLimitationNote);

public sealed record DependencyProbeDto(
    [property: OpenApiStringEnum(typeof(SignalSampleStatus))] string Status,
    bool? Ready,
    double? DurationMs,
    string DataSource,
    DateTime? LastSuccessAtUtc,
    DateTime? LastAttemptAtUtc,
    bool IsStale,
    string? ErrorSummary,
    DateTime? PendingOutageStartedAtUtc);

public sealed record FileStorageAggregateStatsDto(
    long ActiveBytes,
    int ActiveCount,
    int LinkedCount,
    int DeletedCount,
    int ExpiredCount,
    int MissingCount,
    int PendingCleanupCount);

public sealed record FileStorageSignalDto(
    [property: OpenApiStringEnum(typeof(SignalSampleStatus))] string Status,
    bool Enabled,
    bool? Ready,
    string Provider,
    int MinFreeSpaceMb,
    long? AvailableFreeSpaceBytes,
    double? ProbeDurationMs,
    bool AggregateStatsAvailable,
    FileStorageAggregateStatsDto? AggregateStats,
    string? AggregateStatsNote,
    string DataSource,
    DateTime? LastSuccessAtUtc,
    DateTime? LastAttemptAtUtc,
    bool IsStale,
    string? ErrorSummary);

public sealed record RoutePerformanceDto(
    string Method,
    string RouteTemplate,
    long TotalRequests,
    long ServerErrorCount,
    long ClientErrorCount,
    double? P95LatencyMs);

public sealed record ApiPerformanceSignalDto(
    [property: OpenApiStringEnum(typeof(SignalSampleStatus))] string Status,
    int WindowSeconds,
    int LowTrafficMinSamples,
    bool IsLowTraffic,
    string AvailabilityStatusRange,
    string DiagnosticStatusRange,
    long? TotalRequests,
    long? ServerErrorCount,
    double? ServerErrorRatePercent,
    double? P95LatencyMs,
    long? ClientErrorCount,
    long? AuthDeniedCount,
    long? ValidationAndOther4xxCount,
    DateTime? LastRequestRecordedAtUtc,
    IReadOnlyList<RoutePerformanceDto> TopRoutes,
    string DataSource,
    DateTime? LastSuccessAtUtc,
    DateTime? LastAttemptAtUtc,
    bool IsStale,
    string? ErrorSummary);

public sealed record JobTypeSummaryDto(
    string JobType,
    int PendingCount,
    int RunningCount,
    int SucceededLast24hCount,
    int FailedLast24hCount);

public sealed record BackgroundProcessingSignalDto(
    [property: OpenApiStringEnum(typeof(SignalSampleStatus))] string Status,
    bool HangfireServerEnabled,
    string WorkerState,
    int? ActiveServerCount,
    int? TotalWorkers,
    DateTime? LatestServerHeartbeatUtc,
    long? PendingTotalCount,
    long? ExecutableNowCount,
    long? WaitingRetryBackoffCount,
    long? ProcessingCount,
    long? FailedJobCount,
    bool LeaseExpiredAvailable,
    long? LeaseExpiredCount,
    string LeaseExpiredNote,
    bool AppJobStatsAvailable,
    int? AppJobsPendingCount,
    int? AppJobsRunningCount,
    int? AppJobsSucceededLast24hCount,
    int? AppJobsFailedLast24hCount,
    double? OldestPendingAppJobAgeSeconds,
    int? RecurringTaskCount,
    int? EnabledRecurringTaskCount,
    IReadOnlyList<JobTypeSummaryDto> AppJobsByType,
    string? AppJobStatsNote,
    string DataSource,
    DateTime? LastSuccessAtUtc,
    DateTime? LastAttemptAtUtc,
    bool IsStale,
    string? ErrorSummary);

public sealed record ExternalSourcesSummaryDto(
    bool HistoryQueryConfigured,
    [property: OpenApiStringEnum(typeof(SignalSampleStatus))] string HistoryQueryStatus,
    string HistoryQueryNote,
    bool OtlpExportConfigured,
    [property: OpenApiStringEnum(typeof(SignalSampleStatus))] string HostMetricsStatus,
    string HostMetricsNote,
    [property: OpenApiStringEnum(typeof(SignalSampleStatus))] string DbResourceMetricsStatus,
    string DbResourceMetricsNote);

public sealed record AlertSummaryDto(
    bool DataAvailable,
    int? ActiveCount,
    int? AcknowledgedCount,
    int? EnabledRuleCount,
    int? TotalRuleCount,
    string? ErrorSummary);

public sealed record OperationalOverviewDto(
    DateTime GeneratedAtUtc,
    int SampleStaleThresholdSeconds,
    int HttpWindowSeconds,
    int LowTrafficMinSamples,
    ServiceLivenessDto Service,
    DependencyProbeDto Database,
    FileStorageSignalDto FileStorage,
    ApiPerformanceSignalDto ApiPerformance,
    BackgroundProcessingSignalDto BackgroundProcessing,
    ExternalSourcesSummaryDto ExternalSources,
    AlertSummaryDto AlertSummary);

public sealed record AuditCorrelationRefDto(
    string ResourceType,
    string ResourceId,
    string? TraceId,
    bool AuditDetailLinkEnabled,
    string IntegrationHint,
    string? AuditRefType = null,
    string? AuditRefId = null,
    Guid? AuditEventId = null);

public sealed record AlertIncidentDto(
    Guid Id,
    Guid RuleId,
    string RuleKey,
    string RuleName,
    string Scope,
    string MetricKey,
    string Unit,
    string Severity,
    [property: OpenApiStringEnum(typeof(AlertIncidentStatus))] string Status,
    string DataSource,
    DateTime TriggeredAtUtc,
    string TriggerReason,
    decimal? TriggerValue,
    decimal ThresholdSnapshot,
    string ComparisonOperatorSnapshot,
    DateTime LastSampleAtUtc,
    DateTime LastObservedAtUtc,
    decimal? LastObservedValue,
    long? SampleCount,
    string? AcknowledgedByName,
    DateTime? AcknowledgedAtUtc,
    DateTime? ResolvedAtUtc,
    bool RuleCurrentlyEnabled,
    string RowVersion);

public sealed record AlertIncidentDetailDto(
    Guid Id,
    Guid RuleId,
    string RuleKey,
    string RuleName,
    string Scope,
    string MetricKey,
    string Unit,
    string Severity,
    [property: OpenApiStringEnum(typeof(AlertIncidentStatus))] string Status,
    string DataSource,
    DateTime TriggeredAtUtc,
    string TriggerReason,
    decimal? TriggerValue,
    decimal ThresholdSnapshot,
    string ComparisonOperatorSnapshot,
    DateTime LastSampleAtUtc,
    DateTime LastObservedAtUtc,
    decimal? LastObservedValue,
    long? SampleCount,
    Guid? AcknowledgedById,
    string? AcknowledgedByName,
    DateTime? AcknowledgedAtUtc,
    string? AcknowledgeNote,
    DateTime? ResolvedAtUtc,
    string? ResolvedReason,
    bool RuleCurrentlyEnabled,
    string? EvaluationPausedReason,
    string? RelatedJobType,
    AuditCorrelationRefDto AuditCorrelation,
    string RowVersion);

public sealed record AlertRuleDto(
    Guid Id,
    string RuleKey,
    string Name,
    string? Description,
    string Scope,
    string MetricKey,
    string ComparisonOperator,
    string Unit,
    decimal Threshold,
    int ConsecutiveBreachesRequired,
    int ObservationWindowSeconds,
    int MinSampleCount,
    string Severity,
    bool IsEnabled,
    bool IsThresholdConfirmed,
    string? StatusRangeNote,
    int ConsecutiveBreachCount,
    DateTime? LastEvaluatedAtUtc,
    DateTime? LastEvaluatedSampleAtUtc,
    DateTime UpdatedAtUtc,
    string RowVersion);

public sealed record AcknowledgeAlertRequest(
    string? Note,
    string RowVersion);

public sealed record UpdateAlertRuleRequest(
    decimal? Threshold,
    int? ConsecutiveBreachesRequired,
    int? ObservationWindowSeconds,
    int? MinSampleCount,
    string? Severity,
    bool? IsEnabled,
    bool? IsThresholdConfirmed,
    string RowVersion);

public sealed record AlertListQuery(
    int? Page = null,
    int? PageSize = null,
    string? Status = null,
    string? Severity = null,
    string? RuleKey = null,
    string? Scope = null,
    string? Keyword = null);
