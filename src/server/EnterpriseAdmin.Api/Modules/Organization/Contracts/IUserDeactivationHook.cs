namespace EnterpriseAdmin.Api.Modules.Organization.Contracts;

public interface IUserDeactivationHook
{
    Task OnUserDisabledAsync(
        Guid targetUserId,
        Guid actorId,
        string actorName,
        string traceId,
        DateTime utcNow,
        CancellationToken ct);
}
