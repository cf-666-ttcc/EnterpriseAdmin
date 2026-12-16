using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Modules.Announcements.Dtos;

public sealed record Audience(bool All, Guid[] Departments, Guid[] Roles, Guid[] Users);
public sealed record Draft([Required, MaxLength(180)] string Title, [Required, MaxLength(20000)] string Body,
    Audience Audience, bool RequireAcknowledgement, Guid[] Files, Guid? Version = null, [MaxLength(500)] string? Summary = null);
public sealed record AnnouncementDto(Guid Id, Guid Version, string Title, string Body, string? Summary,
    Audience Audience, bool RequireAcknowledgement, Guid[] Files, DateTime? PublishedAtUtc, DateTime? WithdrawnAtUtc);
public sealed record AudiencePreview(Guid Version, string Digest, int Count, string[] Sample, string Title, string Body);
public sealed record PublishInput(Guid Version, string Digest);
public sealed record Receipt(Guid UserId, string Name, DateTime? DeliveredAtUtc, DateTime? ReadAtUtc, DateTime? AcknowledgedAtUtc);
public sealed record ReceiptReport(int Total, int Delivered, int Read, int Acknowledged,
    List<Receipt> Items, int Page, int PageSize);
public sealed record AnnouncementSummary(Guid Id, Guid Version, string Title, string? Summary,
    bool RequireAcknowledgement, DateTime CreatedAtUtc, DateTime? PublishedAtUtc, DateTime? WithdrawnAtUtc, bool CanEdit);
public sealed record Attachment(Guid Id, string Name);
public sealed record PersonalAnnouncement(Guid Id, Guid Version, string Title, string Body, bool RequireAcknowledgement,
    DateTime? AcknowledgedAtUtc, List<Attachment> Files);
