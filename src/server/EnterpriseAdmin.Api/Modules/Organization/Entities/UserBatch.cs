namespace EnterpriseAdmin.Api.Modules.Organization.Entities;

internal sealed class UserBatch
{
    public Guid Id { get; set; }
    public Guid OwnerId { get; set; }
    public required string InputJson { get; set; }
    public required string VersionsJson { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
}
