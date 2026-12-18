using EnterpriseAdmin.Api.Modules.Organization.Entities;

namespace EnterpriseAdmin.Api.Modules.Auth.Entities;

public sealed class UserSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public ApplicationUser? User { get; set; }
    public string? ClientIp { get; set; }
    public string? LastSeenIp { get; set; }
    public string? UserAgent { get; set; }
    public string DeviceSummary { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime LastSeenAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime AbsoluteExpiresAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public Guid? RevokedByUserId { get; set; }
    public string? RevokeReason { get; set; }
}
