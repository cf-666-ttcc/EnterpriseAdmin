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
            await delivery.DeliverAsync(new AnnouncementDeliveryCommand(id, job.Id, job.OwnerId), token);
            return null;
        }, ct);

    public Task RunScheduledPublishAsync(Guid announcementId, Guid scheduledVersion, CancellationToken ct) =>
        announcements.ExecuteScheduledPublishAsync(
            new ExecuteScheduledAnnouncementCommand(announcementId, scheduledVersion), ct);
}

internal sealed class AnnouncementDeliveryRetryDispatcher(
    AnnouncementService announcements,
    UserJobDispatcher queue) : IJobRetryDispatcher
{
    public async Task<JobRetryDispatch> AuthorizeRetryAsync(
        EnterpriseAdmin.Api.Modules.Jobs.Entities.BackgroundJob job,
        Guid actorId,
        CancellationToken ct)
    {
        var announcementId = JsonSerializer.Deserialize<Guid>(job.PayloadJson!);
        var actorName = await announcements.AuthorizeDeliveryRetryAsync(
            new AuthorizeAnnouncementDeliveryRetryQuery(actorId, announcementId), ct);
        return new JobRetryDispatch(actorName, jobId =>
            queue.DispatchToHangfire<AnnouncementJobs>(
                jobId,
                (j, jid, token) => j.RunDeliveryAsync(jid, token)));
    }
}
