using EnterpriseAdmin.Api.Modules.Audit.Entities;

namespace EnterpriseAdmin.Api.Modules.Audit.Contracts;

/// <summary>
/// Allowlisted stable reference types accepted by the cross-module audit lookup API and UI entry points.
/// Arbitrary redirect or target URLs are never accepted.
/// </summary>
public static class AuditReferenceTypes
{
    public const string AuditEvent = "auditEvent";
    public const string TraceId = "traceId";
    public const string BackgroundJob = "backgroundJob";
    public const string TransferBatch = "transferBatch";
    public const string Announcement = "announcement";
    public const string AnnouncementScheduleRun = "announcementScheduleRun";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        AuditEvent,
        TraceId,
        BackgroundJob,
        TransferBatch,
        Announcement,
        AnnouncementScheduleRun
    };
}

public sealed record AuditCorrelationSummaryDto(
    string ChainType,           // "None" | "PositionImport" | "Announcement" | "BackgroundJob"
    string CorrelationStatus,   // "Linked" | "Unrecorded"
    string? PrimaryResourceType,
    string? PrimaryResourceId,
    Guid? JobId,
    Guid? ScheduleRunId);

public sealed record JobExecutionAttemptDto(
    Guid ExecutionId,
    int RetryGeneration,
    int AttemptNumber,
    string TriggerKind,         // "Initial" | "AutoRetry" | "ManualRetry"
    Guid? TriggeredById,
    string? HangfireJobId,
    string Status,              // "Running" | "Succeeded" | "Failed"
    string TraceId,
    Guid? ResultFileId,
    string? ErrorCode,
    string? ErrorSummary,
    DateTime StartedAtUtc,
    DateTime? FinishedAtUtc);

public sealed record JobResultFileEntryDto(
    bool Exists,
    Guid? FileId,
    string Status,              // "Available" | "Restricted" | "Expired" | "Unavailable" | "NotGenerated" | "ModuleDisabled"
    bool CanDownload,
    string? DownloadUrl,
    string? FileName,
    DateTime? ExpiresAtUtc);

public sealed record JobTraceDto(
    Guid JobId,
    string JobType,
    string Status,              // "Pending" | "Running" | "Succeeded" | "Failed"
    int Progress,
    int RetryGeneration,
    string? CorrelationId,
    string? HangfireJobId,
    string? ErrorSummary,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    bool IsOwnerViewer,
    bool CanOpenJob,
    JobResultFileEntryDto ResultFile,
    IReadOnlyList<JobExecutionAttemptDto> Attempts);

public sealed record PositionImportBatchSummaryDto(
    string FileName,
    string TemplateVersion,
    int TotalRows,
    int ValidRows,
    int InvalidRows,
    int WrittenRows,
    DateTime ExpiresAtUtc,
    DateTime? CompletedAtUtc);

public sealed record PositionImportTraceDto(
    Guid? BatchId,
    string LinkStatus,          // "Linked" | "Unrecorded" | "BatchNotFound"
    string EnqueueOutcome,      // "Confirmed" | "PreviewOnly" | "Unrecorded"
    string BusinessOutcome,     // "NotEnqueued" | "EnqueuedPending" | "Running" | "Succeeded" | "Failed" | "Unrecorded"
    string BatchAccessStatus,   // "Authorized" | "Restricted" | "ModuleDisabled" | "Unavailable"
    PositionImportBatchSummaryDto? BatchDetail,
    JobTraceDto? ImportJob,
    JobTraceDto? ErrorReportJob,
    JobResultFileEntryDto ResultFile,
    JobResultFileEntryDto ErrorReportFile);

public sealed record AnnouncementScheduleRunTraceDto(
    Guid ScheduleRunId,
    Guid ScheduledVersion,
    Guid? PublishedVersion,
    string Status,              // "PendingDue" | "Published" | "Failed" | "Expired" | "Cancelled"
    DateTime ScheduledAtUtc,
    string Timezone,
    DateTime? ExpiresAtUtc,
    string? HangfireJobId,
    string ScheduleTraceId,
    string? ExecutionTraceId,
    Guid? DeliveryJobId,
    int? RecipientCount,
    string? FailureCode,
    string? FailureSummary,
    DateTime CreatedAtUtc,
    DateTime? ExecutedAtUtc,
    DateTime? CancelledAtUtc);

public sealed record AnnouncementDeliverySummaryDto(
    int TotalRecipients,
    int DeliveredCount,
    int ReadCount,
    int AcknowledgedCount,
    bool IsScopedPartial);

public sealed record AnnouncementAuthorizedContentDto(
    string Title,
    string? Summary,
    string Body,
    bool RequireAcknowledgement,
    int AttachmentCount);

public sealed record AnnouncementAttachmentEntryDto(
    Guid FileId,
    string FileName,
    string DownloadUrl);

public sealed record AnnouncementTraceDto(
    Guid? AnnouncementId,
    Guid? TargetVersion,
    string LinkStatus,          // "Linked" | "Unrecorded" | "AnnouncementNotFound"
    string LifecycleStatus,     // "Draft" | "ScheduledPending" | "Published" | "Withdrawn" | "PublishFailed" | "Expired" | "ScheduleCancelled" | "Unrecorded"
    DateTime? PublishedAtUtc,
    DateTime? WithdrawnAtUtc,
    DateTime? ScheduledAtUtc,
    string? ScheduleTimezone,
    DateTime? ScheduledCancelledAtUtc,
    DateTime? PublishFailedAtUtc,
    string? PublishFailureSummary,
    string ContentAccessStatus, // "Authorized" | "Restricted" | "ModuleDisabled" | "Unavailable"
    AnnouncementAuthorizedContentDto? Content,
    string ReceiptsAccessStatus,// "Authorized" | "Restricted" | "ModuleDisabled" | "NotPublished" | "Unavailable"
    AnnouncementDeliverySummaryDto? DeliverySummary,
    bool CanOpenManagement,
    bool CanOpenPersonal,
    IReadOnlyList<AnnouncementAttachmentEntryDto> AccessibleAttachments,
    IReadOnlyList<AnnouncementScheduleRunTraceDto> ScheduleRuns,
    JobTraceDto? DeliveryJob);

public sealed record AuditEventDetailDto(
    AuditEventDto Event,
    AuditCorrelationSummaryDto Correlation,
    IReadOnlyList<AuditEventDto> RelatedEvents,
    PositionImportTraceDto? PositionImport = null,
    AnnouncementTraceDto? Announcement = null,
    JobTraceDto? BackgroundJob = null);

public sealed record AuditResourceKey(string ResourceType, string ResourceId);

public sealed record AuditTraceContext(
    AuditEvent Event,
    Guid ViewerUserId,
    IReadOnlyDictionary<string, string> Metadata);

public sealed record AuditTraceContribution(
    string ChainType,
    string CorrelationStatus,
    string? PrimaryResourceType,
    string? PrimaryResourceId,
    Guid? JobId,
    Guid? ScheduleRunId,
    IReadOnlyList<AuditResourceKey> RelatedResourceKeys,
    PositionImportTraceDto? PositionImport = null,
    AnnouncementTraceDto? Announcement = null,
    JobTraceDto? BackgroundJob = null);

/// <summary>
/// Implemented by business modules (Jobs, Transfers, Announcements) to resolve cross-module traces
/// using each module's own tables and server-side authorization rules without duplicating business data in Audit.
/// </summary>
public interface IAuditTraceProvider
{
    int Order { get; }

    Task<AuditTraceContribution?> TryResolveAsync(AuditTraceContext context, CancellationToken ct);

    Task<AuditEvent?> TryFindAnchorEventAsync(AuditResourceKey reference, CancellationToken ct) =>
        Task.FromResult<AuditEvent?>(null);
}

/// <summary>
/// Read-only projection of a BackgroundJob, its persistent execution attempts, and viewer-scoped result file access.
/// Implemented by the Jobs module so business modules do not query db.Jobs or db.Files directly.
/// </summary>
public interface IAuditJobTraceReader
{
    Task<JobTraceDto?> GetJobTraceAsync(JobTraceQuery query, CancellationToken ct);

    Task<Guid?> FindLatestJobIdByDedupKeyAsync(JobDeduplicationQuery query, CancellationToken ct);
}

public sealed record JobTraceQuery(Guid JobId, Guid ViewerUserId);

public sealed record JobDeduplicationQuery(Guid OwnerId, string JobType, string DeduplicationKey);
