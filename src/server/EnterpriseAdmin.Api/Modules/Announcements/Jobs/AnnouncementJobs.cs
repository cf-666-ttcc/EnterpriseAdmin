using System.Diagnostics;
using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Announcements.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Services;

namespace EnterpriseAdmin.Api.Modules.Announcements.Jobs;

internal sealed class AnnouncementJobs(
    JobExecutionHelper runner,
    DeliveryService delivery,
    AnnouncementService announcements,
    IStructuredLogWriter structuredLogWriter,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public Task RunDeliveryAsync(Guid jobId, CancellationToken ct) =>
        runner.RunAsync(jobId, async (job, token) =>
        {
            var id = JsonSerializer.Deserialize<Guid>(job.PayloadJson!);
            await delivery.DeliverAsync(new AnnouncementDeliveryCommand(id, job.Id, job.OwnerId), token);
            return null;
        }, ct);

    public async Task RunScheduledPublishAsync(Guid announcementId, Guid scheduledVersion, CancellationToken ct)
    {
        var startedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var traceId = Activity.Current?.TraceId.ToString() ?? string.Empty;
        try
        {
            await announcements.ExecuteScheduledPublishAsync(
                new ExecuteScheduledAnnouncementCommand(announcementId, scheduledVersion), ct);

            var completedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
            structuredLogWriter.EnqueueEvent(new AppEventLog
            {
                Id = Guid.CreateVersion7(),
                EventType = EventLogTypes.BackgroundJob,
                EventName = "announcements.scheduled_publish",
                Direction = EventLogDirections.Executed,
                SourceModule = "announcements",
                HandlerName = nameof(RunScheduledPublishAsync),
                Status = EventLogStatuses.Succeeded,
                DurationMs = Math.Max(0, (long)Math.Round((completedAtUtc - startedAtUtc).TotalMilliseconds)),
                PayloadJson = JsonSerializer.Serialize(new { announcementId, scheduledVersion }),
                CorrelationId = traceId,
                TraceId = traceId,
                CreatedAtUtc = completedAtUtc
            });
        }
        catch (Exception exception)
        {
            var failedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
            var safeSummary = LogRedactor.Truncate(exception.Message, 2000);
            structuredLogWriter.EnqueueEvent(new AppEventLog
            {
                Id = Guid.CreateVersion7(),
                EventType = EventLogTypes.BackgroundJob,
                EventName = "announcements.scheduled_publish",
                Direction = EventLogDirections.Executed,
                SourceModule = "announcements",
                HandlerName = nameof(RunScheduledPublishAsync),
                Status = EventLogStatuses.Failed,
                DurationMs = Math.Max(0, (long)Math.Round((failedAtUtc - startedAtUtc).TotalMilliseconds)),
                PayloadJson = JsonSerializer.Serialize(new { announcementId, scheduledVersion }),
                ErrorMessage = safeSummary,
                CorrelationId = traceId,
                TraceId = traceId,
                CreatedAtUtc = failedAtUtc
            });
            StructuredExceptionTracker.MarkRecorded(exception);
            structuredLogWriter.EnqueueException(new ExceptionLog
            {
                Id = Guid.CreateVersion7(),
                TraceId = traceId,
                Source = ExceptionLogSources.Hangfire,
                Severity = "Error",
                RequestPath = $"job:announcements.scheduled_publish/{announcementId}",
                ErrorCode = "ANNOUNCEMENT_SCHEDULED_PUBLISH_FAILED",
                ExceptionType = exception.GetType().FullName ?? exception.GetType().Name,
                Message = exception.Message,
                StackTrace = exception.ToString(),
                ActorName = "Hangfire",
                CreatedAtUtc = failedAtUtc
            });
            throw;
        }
    }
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
