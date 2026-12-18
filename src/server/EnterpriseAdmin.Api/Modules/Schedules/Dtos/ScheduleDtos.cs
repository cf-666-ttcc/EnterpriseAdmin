using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Schedules.Entities;

namespace EnterpriseAdmin.Api.Modules.Schedules.Dtos;

public sealed record SchedulableJobCatalogItemDto(
    string JobType,
    string DisplayName,
    string ModuleKey,
    int CurrentPayloadVersion,
    IReadOnlyCollection<int> SupportedPayloadVersions,
    [property: OpenApiStringEnum(typeof(ScheduleExecutionIdentity))] string ExecutionIdentity,
    [property: OpenApiStringEnum(typeof(ScheduleMisfirePolicy))] string DefaultMisfirePolicy,
    bool SupportsOverlap,
    bool AllowManualCreate,
    string? Description);

public sealed record JobScheduleDto(
    Guid Id,
    string Name,
    string JobType,
    int PayloadVersion,
    string PayloadJson,
    [property: OpenApiStringEnum(typeof(ScheduleKind))] string ScheduleKind,
    string? CronExpression,
    DateTime? OneShotAtUtc,
    string Timezone,
    Guid OwnerId,
    string? OwnerName,
    bool OwnerActive,
    [property: OpenApiStringEnum(typeof(ScheduleExecutionIdentity))] string ExecutionIdentity,
    [property: OpenApiStringEnum(typeof(ScheduleOverlapPolicy))] string OverlapPolicy,
    [property: OpenApiStringEnum(typeof(ScheduleMisfirePolicy))] string MisfirePolicy,
    [property: OpenApiStringEnum(typeof(ScheduleStatus))] string Status,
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
    [Required] [property: OpenApiStringEnum(typeof(ScheduleKind))] string ScheduleKind,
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
    [Required] [property: OpenApiStringEnum(typeof(ScheduleKind))] string ScheduleKind,
    [MaxLength(100)] string? CronExpression,
    DateTime? OneShotAtUtc,
    [Required, MaxLength(64)] string Timezone,
    Guid? OwnerId,
    [property: OpenApiStringEnum(typeof(ScheduleOverlapPolicy))] string? OverlapPolicy,
    [property: OpenApiStringEnum(typeof(ScheduleMisfirePolicy))] string? MisfirePolicy,
    DateTime? ExpiresAtUtc = null);

public sealed record UpdateScheduleRequest(
    [Required] string RowVersion,
    [MaxLength(160)] string? Name = null,
    int? PayloadVersion = null,
    string? PayloadJson = null,
    [property: OpenApiStringEnum(typeof(ScheduleKind))] string? ScheduleKind = null,
    [MaxLength(100)] string? CronExpression = null,
    DateTime? OneShotAtUtc = null,
    [MaxLength(64)] string? Timezone = null,
    [property: OpenApiStringEnum(typeof(ScheduleOverlapPolicy))] string? OverlapPolicy = null,
    [property: OpenApiStringEnum(typeof(ScheduleMisfirePolicy))] string? MisfirePolicy = null,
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
    [property: OpenApiStringEnum(typeof(ScheduleRunTriggerType))] string TriggerType,
    DateTime? ScheduledAtUtc,
    string? RequestKey,
    Guid? RetryOfRunId,
    [property: OpenApiStringEnum(typeof(ScheduleRunStatus))] string Status,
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
