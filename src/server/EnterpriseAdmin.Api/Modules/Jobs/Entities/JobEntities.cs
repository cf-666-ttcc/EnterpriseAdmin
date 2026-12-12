namespace EnterpriseAdmin.Api.Modules.Jobs.Entities;

public sealed class StoredFile
{
    public Guid Id { get; set; }
    public string StorageKey { get; set; } = string.Empty;
    public string OriginalFileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = "application/octet-stream";
    public long SizeBytes { get; set; }
    public Guid OwnerId { get; set; }
    public string? RelatedResourceType { get; set; }
    public string? RelatedResourceId { get; set; }
    public string Status { get; set; } = "Active";
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ExpiresAtUtc { get; set; }
}

public enum BackgroundJobStatus
{
    Pending = 0,
    Running = 1,
    Succeeded = 2,
    Failed = 3
}

public sealed class BackgroundJob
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
    public Guid? ResultFileId { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
