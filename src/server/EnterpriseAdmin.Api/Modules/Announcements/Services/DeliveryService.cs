using EnterpriseAdmin.Api.Common.Realtime;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Announcements.Services;

internal sealed class DeliveryService(
    AppDbContext db,
    IInbox writer,
    TimeProvider time,
    IRealtimePublisher? realtime = null)
{
    private readonly IRealtimePublisher _realtime = realtime ?? NullRealtimePublisher.Instance;

    public async Task DeliverAsync(AnnouncementDeliveryCommand command, CancellationToken ct)
    {
        var id = command.AnnouncementId;
        var jobId = command.JobId;
        var publisher = command.PublisherId;
        const int size = 100;
        int count;
        do
        {
            Guid? version = null;
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            var item = await db.Set<Announcement>().FromSqlInterpolated($"SELECT * FROM announcements WHERE \"Id\" = {id} FOR UPDATE")
                .AsNoTracking().SingleAsync(a => a.JobId == jobId && a.PublisherId == publisher, ct);
            if (item.WithdrawnAtUtc.HasValue) break;
            version = item.Version;
            var rows = await db.Set<Recipient>().Where(r => r.AnnouncementId == id && r.Version == item.Version &&
                r.Channel == "inbox" && r.DeliveredAtUtc == null).OrderBy(r => r.UserId).Take(size).ToListAsync(ct);
            count = rows.Count;
            var now = time.GetUtcNow().UtcDateTime;
            foreach (var row in rows)
            {
                row.NotificationId = writer.Stage(new StageNotificationCommand(
                    row.UserId,
                    item.Title,
                    null,
                    $"/notifications?announcement={id}",
                    $"announcement:{item.Version}:inbox",
                    now));
                row.DeliveredAtUtc = now;
            }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);

            if (count > 0)
            {
                await _realtime.PublishToUserAsync(
                    publisher,
                    RealtimeChannels.Announcements,
                    "delivered",
                    new { announcementId = id, versionId = version, deliveredCount = count },
                    ct);
            }
        } while (count == size);
    }
}
