namespace EnterpriseAdmin.Api.Modules.Announcements.Entities;

// A published draft is itself an immutable revision. Its ID is never reused for another publication.
internal sealed class Announcement
{
    public Guid Id { get; set; }
    public Guid Version { get; set; }
    public Guid AuthorId { get; set; }
    public Guid? DepartmentId { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public string? Summary { get; set; }
    public string AudienceJson { get; set; } = "";
    public Guid[] Files { get; set; } = [];
    public bool RequireAcknowledgement { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? PublishedAtUtc { get; set; }
    public DateTime? WithdrawnAtUtc { get; set; }
    public Guid? JobId { get; set; }
    public Guid? PublisherId { get; set; }

    // Scheduled publication metadata (backed by Hangfire delayed jobs)
    public DateTime? ScheduledAtUtc { get; set; }
    public string? ScheduleTimezone { get; set; }
    public string? ScheduledJobId { get; set; }
    public Guid? ScheduledById { get; set; }
    public DateTime? ScheduledCancelledAtUtc { get; set; }
    public DateTime? PublishExpiresAtUtc { get; set; }
    public string? PublishFailedReason { get; set; }
    public DateTime? PublishFailedAtUtc { get; set; }
}

internal sealed class Recipient
{
    public Guid AnnouncementId { get; set; }
    public Announcement Announcement { get; set; } = null!;
    public Guid Version { get; set; }
    public string Channel { get; set; } = "inbox";
    public Guid UserId { get; set; }
    public required string Name { get; set; }
    public Guid? DepartmentId { get; set; }
    public Guid? NotificationId { get; set; }
    public DateTime? DeliveredAtUtc { get; set; }
    public DateTime? AcknowledgedAtUtc { get; set; }
}

/// <summary>
/// Persistent record of each scheduled announcement publication attempt/run.
/// Preserves prior scheduled runs across cancellations, failures, expirations, and re-schedules.
/// </summary>
internal sealed class AnnouncementScheduleRun
{
    public Guid Id { get; set; }
    public Guid AnnouncementId { get; set; }
    public Announcement Announcement { get; set; } = null!;
    public Guid ScheduledVersion { get; set; }
    public Guid? PublishedVersion { get; set; }
    public string Status { get; set; } = "PendingDue";
    public DateTime ScheduledAtUtc { get; set; }
    public string Timezone { get; set; } = "Asia/Shanghai";
    public DateTime? ExpiresAtUtc { get; set; }
    public string? HangfireJobId { get; set; }
    public Guid ScheduledById { get; set; }
    public string ScheduleTraceId { get; set; } = string.Empty;
    public string? ExecutionTraceId { get; set; }
    public Guid? DeliveryJobId { get; set; }
    public int? RecipientCount { get; set; }
    public string? FailureCode { get; set; }
    public string? FailureSummary { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? ExecutedAtUtc { get; set; }
    public DateTime? CancelledAtUtc { get; set; }
}
