using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Announcements.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;

namespace EnterpriseAdmin.Api.Modules.Announcements.Jobs;

internal sealed class AnnouncementDelivery(DeliveryService delivery, IAuthorizationScopeService auth) : IJobHandler
{
    public async Task AuthorizeRetryAsync(BackgroundJob job, CancellationToken ct) =>
        await auth.RequirePermissionAndScopeAsync(job.OwnerId, AnnouncementsModule.Publish, ct);

    public async Task<JobFile?> ExecuteAsync(BackgroundJob job, CancellationToken ct)
    {
        var id = JsonSerializer.Deserialize<Guid>(job.PayloadJson!);
        await delivery.DeliverAsync(id, job.Id, job.OwnerId, ct);
        return null;
    }
}
