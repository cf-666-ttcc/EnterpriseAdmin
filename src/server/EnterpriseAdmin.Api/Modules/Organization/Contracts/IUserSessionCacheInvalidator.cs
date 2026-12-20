namespace EnterpriseAdmin.Api.Modules.Organization.Contracts;

/// <summary>Invalidates a user's session cache after a credential change has committed.</summary>
public interface IUserSessionCacheInvalidator
{
    Task InvalidateUserAsync(Guid userId, CancellationToken ct);
}
