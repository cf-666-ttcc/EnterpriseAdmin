using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;
using EnterpriseAdmin.Api.Modules.System.Entities;

namespace EnterpriseAdmin.Api.Modules.System.Services;

/// <summary>Stages notifications for the caller's transaction, just like IAuditWriter.Stage.</summary>
public sealed class NotificationWriter(AppDbContext db, IEnumerable<INotificationReceipts> receipts) : IInbox
{
    public Guid Stage(Guid recipientId, string title, string linkUrl, string eventKey, DateTime utcNow)
    {
        var id = Guid.CreateVersion7();
        db.Notifications.Add(new Notification
        {
            Id = id,
            RecipientId = recipientId,
            Title = title,
            LinkUrl = linkUrl,
            EventKey = eventKey,
            CreatedAtUtc = utcNow
        });
        return id;
    }

    public IQueryable<NotificationRead> ReadTimes => db.Notifications.Select(n => new NotificationRead { Id = n.Id, ReadAtUtc = n.ReadAtUtc });

    public Task MarkReadAsync(Guid userId, Guid notificationId, DateTime now, CancellationToken ct) =>
        db.Notifications.Where(n => n.Id == notificationId && n.RecipientId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true).SetProperty(n => n.ReadAtUtc, now), ct);

    public Task WithdrawAsync(IQueryable<Guid?> ids, string title, CancellationToken ct) =>
        db.Notifications.Where(n => ids.Contains(n.Id)).ExecuteUpdateAsync(s => s
            .SetProperty(n => n.LinkUrl, (string?)null).SetProperty(n => n.Title, title).SetProperty(n => n.IsRead, true), ct);

    public Task DeleteExpiredAsync(DateTime before, CancellationToken ct)
    {
        var expired = db.Notifications.Where(n => n.IsRead && n.ReadAtUtc < before);
        foreach (var source in receipts)
        {
            var retained = source.Retained;
            expired = expired.Where(n => !retained.Contains(n.Id));
        }
        return expired.OrderBy(n => n.ReadAtUtc).Take(5000).ExecuteDeleteAsync(ct);
    }
}
