using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using EnterpriseAdmin.Api.Modules.Announcements.Services;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Announcements.Jobs;

internal sealed record ScheduledAnnouncementPayload(Guid AnnouncementId, Guid ScheduledVersion);

internal sealed class ScheduledAnnouncementJobHandler(
    AnnouncementService service,
    IAuthorizationScopeService auth) : IJobHandler
{
    public async Task AuthorizeRetryAsync(BackgroundJob job, CancellationToken ct) =>
        await auth.RequirePermissionAndScopeAsync(job.OwnerId, AnnouncementsModule.Publish, ct);

    public async Task<JobFile?> ExecuteAsync(BackgroundJob job, CancellationToken ct)
    {
        await service.ExecuteScheduledPublishAsync(job, ct);
        return null;
    }
}

internal sealed class AnnouncementScheduleCallback(
    IInbox inbox,
    IAuditWriter audit) : IScheduledResourceCallback
{
    public string ResourceType => AnnouncementsModule.ScheduledResourceType;

    [AllowUnscopedQuery("Look up publisher display name by primary key for system-initiated expiration audit event.")]
    public async Task OnScheduleExpiredAsync(AppDbContext db, string resourceId, string reason, DateTime utcNow, CancellationToken ct)
    {
        if (!Guid.TryParse(resourceId, out var id)) return;
        var item = await db.Set<Announcement>().SingleOrDefaultAsync(a => a.Id == id, ct);
        if (item is null || item.PublishedAtUtc.HasValue || item.WithdrawnAtUtc.HasValue || item.ScheduledCancelledAtUtc.HasValue)
        {
            return;
        }

        var oldScheduleId = item.ScheduleId;
        item.PublishFailedReason = reason.Length > 500 ? reason[..500] : reason;
        item.PublishFailedAtUtc = item.PublishExpiresAtUtc.HasValue && utcNow < item.PublishExpiresAtUtc.Value
            ? item.PublishExpiresAtUtc.Value
            : utcNow;
        item.ScheduleId = null;
        item.Version = Guid.CreateVersion7();

        var publisherId = item.ScheduledById ?? item.AuthorId;
        inbox.Stage(
            publisherId,
            new NotificationMessage("announcement.expired", new() { ["title"] = item.Title }),
            "/system/announcements",
            $"announcement-expired:{item.Id:N}:{utcNow:yyyyMMddHHmmss}",
            utcNow);

        var publisherName = await db.Users.AsNoTracking()
            .Where(u => u.Id == publisherId)
            .Select(u => u.DisplayName)
            .FirstOrDefaultAsync(ct) ?? "System";

        audit.Stage(
            publisherId,
            publisherName,
            "announcements.scheduled_publish_expired",
            "Announcement",
            item.Id.ToString(),
            "Failure",
            $"sched-expired:{item.Id:N}",
            new Dictionary<string, object?>
            {
                ["announcementVersion"] = item.Version,
                ["scheduleId"] = oldScheduleId,
                ["reason"] = item.PublishFailedReason
            });
    }
}
