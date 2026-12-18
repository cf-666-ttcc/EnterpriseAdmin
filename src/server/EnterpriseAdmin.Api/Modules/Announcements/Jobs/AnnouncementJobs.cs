using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Announcements.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Services;

namespace EnterpriseAdmin.Api.Modules.Announcements.Jobs;

internal sealed class AnnouncementJobs(
    JobExecutionHelper runner,
    DeliveryService delivery,
    AnnouncementService announcements)
{
    public Task RunDeliveryAsync(Guid jobId, CancellationToken ct) =>
        runner.RunAsync(jobId, async (job, token) =>
        {
            var id = JsonSerializer.Deserialize<Guid>(job.PayloadJson!);
            await delivery.DeliverAsync(id, job.Id, job.OwnerId, token);
            return null;
        }, ct);

    public Task RunScheduledPublishAsync(Guid announcementId, Guid scheduledVersion, CancellationToken ct) =>
        announcements.ExecuteScheduledPublishAsync(announcementId, scheduledVersion, ct);
}
