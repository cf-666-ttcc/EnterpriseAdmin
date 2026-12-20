namespace EnterpriseAdmin.Api.Common.Models;

public sealed record EnqueuedJobResponse(Guid JobId, string StatusUrl)
{
    public static EnqueuedJobResponse For(Guid id) => new(id, $"/api/v1/jobs/{id}");
}
