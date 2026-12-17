using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Modules.Schedules.Dtos;

public sealed record SchedulableJobCatalogItemDto(
    string JobType,
    string DisplayName,
    string ModuleKey,
    int CurrentPayloadVersion,
    IReadOnlyCollection<int> SupportedPayloadVersions,
    string ExecutionIdentity,
    string DefaultMisfirePolicy,
    bool SupportsOverlap,
    bool AllowManualCreate,
    string? Description);

public sealed record JobScheduleDto(
    Guid Id,
    string Name,
    string JobType,
    int PayloadVersion,
    string PayloadJson,
    string ScheduleKind,
    string? CronExpression,
    DateTime? OneShotAtUtc,
    string Timezone,
    Guid OwnerId,
    string? OwnerName,
    bool OwnerActive,
    string ExecutionIdentity,
    string OverlapPolicy,
    string MisfirePolicy,
    string Status,
    string? PauseReason,
    bool NeedsHandover,
    DateTime? NextRunAtUtc,
    DateTime? LastRunAtUtc,
    string? LastRunStatus,
    string SourceModuleKey,
    string? SourceResourceType,
    string? SourceResourceId,
    DateTime? ExpiresAtUtc,
    string RowVersion,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record SchedulePreviewOccurrenceDto(
    DateTime ScheduledAtUtc,
    string LocalTime,
    string Kind,
    string? Note);

public sealed record SchedulePreviewRequest(
    [Required] string ScheduleKind,
    [MaxLength(100)] string? CronExpression,
    DateTime? OneShotAtUtc,
    [Required, MaxLength(64)] string Timezone,
    int? Count = 5,
    DateTime? FromUtc = null);

public sealed record SchedulePreviewDto(
    string Timezone,
    string? Description,
    string? DescriptionEn,
    IReadOnlyList<SchedulePreviewOccurrenceDto> Occurrences,
    IReadOnlyList<SchedulePreviewOccurrenceDto> SkippedSlots,
    IReadOnlyList<string> DstNotes);

public sealed record CreateScheduleRequest(
    [Required, MaxLength(160)] string Name,
    [Required, MaxLength(64)] string JobType,
    int? PayloadVersion,
    string? PayloadJson,
    [Required] string ScheduleKind,
    [MaxLength(100)] string? CronExpression,
    DateTime? OneShotAtUtc,
    [Required, MaxLength(64)] string Timezone,
    Guid? OwnerId,
    string? OverlapPolicy,
    string? MisfirePolicy,
    DateTime? ExpiresAtUtc = null);

public sealed record UpdateScheduleRequest(
    [Required] string RowVersion,
    [MaxLength(160)] string? Name = null,
    int? PayloadVersion = null,
    string? PayloadJson = null,
    string? ScheduleKind = null,
    [MaxLength(100)] string? CronExpression = null,
    DateTime? OneShotAtUtc = null,
    [MaxLength(64)] string? Timezone = null,
    string? OverlapPolicy = null,
    string? MisfirePolicy = null,
    DateTime? ExpiresAtUtc = null);

public sealed record PauseScheduleRequest(
    [Required] string RowVersion,
    [MaxLength(300)] string? Reason = null);

public sealed record ResumeScheduleRequest(
    [Required] string RowVersion);

public sealed record HandoverScheduleRequest(
    [Required] string RowVersion,
    [Required] Guid NewOwnerId,
    [MaxLength(300)] string? Reason = null);

public sealed record ManualRunScheduleRequest(
    [MaxLength(128)] string? RequestKey = null);

public sealed record ScheduleRunDto(
    Guid Id,
    Guid ScheduleId,
    string TriggerType,
    DateTime? ScheduledAtUtc,
    string? RequestKey,
    Guid? RetryOfRunId,
    string Status,
    string? SkipReason,
    Guid? JobId,
    int PayloadVersion,
    int Attempts,
    DateTime? StartedAtUtc,
    DateTime? FinishedAtUtc,
    string? ErrorMessage,
    Guid? TriggeredById,
    string? TriggeredByName,
    string? CorrelationId,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    bool CanRetry,
    bool CanDownloadResult);
