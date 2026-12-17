using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Modules.Jobs.Entities;

public sealed class StoredFile
{
    public Guid Id { get; set; }
    public string StorageKey { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public Guid OwnerId { get; set; }
    public string Purpose { get; set; } = "general";
    public string? RelatedResourceType { get; set; }
    public string? RelatedResourceId { get; set; }
    public string Status { get; set; } = "Active";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public Guid? DeletedById { get; set; }
}

public sealed class FileLink
{
    public Guid Id { get; set; }
    public Guid FileId { get; set; }
    public StoredFile? File { get; set; }
    public string ResourceType { get; set; } = string.Empty;
    public string ResourceId { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public Guid CreatedById { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

public enum BackgroundJobStatus
{
    Pending = 0,
    Running = 1,
    Succeeded = 2,
    Failed = 3
}

// A completed keyed job keeps its identity and status without retaining the submitted rows.
internal sealed record JobReceipt(
    Guid Id, Guid OwnerId, string JobType, string DeduplicationKey,
    int Attempts, int MaxAttempts, DateTime CreatedAtUtc, DateTime UpdatedAtUtc);

public sealed class BackgroundJob : IConcurrencyConflictEntity
{
    public Guid Id { get; set; }
    public string JobType { get; set; } = string.Empty;
    public Guid OwnerId { get; set; }
    public BackgroundJobStatus Status { get; set; } = BackgroundJobStatus.Pending;
    public int Progress { get; set; }
    public int Attempts { get; set; }
    public int MaxAttempts { get; set; } = 3;
    public DateTime? LeaseUntilUtc { get; set; }
    public string? DeduplicationKey { get; set; }
    public string? PayloadJson { get; set; }
    public int? PayloadVersion { get; set; }
    public Guid? ScheduleRunId { get; set; }
    public string? TraceParent { get; set; }
    public string? CorrelationId { get; set; }
    public Guid? ResultFileId { get; set; }
    public string? ErrorMessage { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public string ConcurrencyErrorCode => "JOB_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "任务状态已变更";
    public string ConcurrencyErrorDetail => "任务已被其他工作线程或请求更新，请刷新后重试。";
}
