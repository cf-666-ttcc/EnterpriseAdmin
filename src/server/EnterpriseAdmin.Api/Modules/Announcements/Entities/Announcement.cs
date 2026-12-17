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

    // F04 scheduled publication metadata
    public DateTime? ScheduledAtUtc { get; set; }
    public string? ScheduleTimezone { get; set; }
    public Guid? ScheduleId { get; set; }
    public Guid? ScheduleRunId { get; set; }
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
