using System.Text.Json;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Services;

/// <summary>Stages notifications for the caller's transaction, just like IAuditWriter.Stage.</summary>
public sealed class NotificationWriter(AppDbContext db, IEnumerable<INotificationReceipts> receipts) : IInbox
{
    public Guid Stage(Guid recipientId, string title, string linkUrl, string eventKey, DateTime utcNow) =>
        Stage(recipientId, title, null, linkUrl, eventKey, utcNow);

    public Guid Stage(Guid recipientId, NotificationMessage message, string linkUrl, string eventKey, DateTime utcNow) =>
        Stage(recipientId, string.Empty, JsonSerializer.Serialize(message), linkUrl, eventKey, utcNow);

    private Guid Stage(Guid recipientId, string title, string? messageJson, string linkUrl, string eventKey, DateTime utcNow)
    {
        var id = Guid.CreateVersion7();
        db.Notifications.Add(new Notification
        {
            Id = id,
            RecipientId = recipientId,
            Title = title,
            MessageJson = messageJson,
            LinkUrl = linkUrl,
            EventKey = eventKey,
            CreatedAtUtc = utcNow
        });
        return id;
    }

    public IQueryable<NotificationRead> ReadTimes => db.Notifications.Select(n => new NotificationRead { Id = n.Id, ReadAtUtc = n.ReadAtUtc });

    public Task<List<Guid>> GetRecipientsAsync(string eventKey, CancellationToken ct) =>
        db.Notifications.Where(n => n.EventKey == eventKey).Select(n => n.RecipientId).ToListAsync(ct);

    public Task MarkReadAsync(Guid userId, Guid notificationId, DateTime now, CancellationToken ct) =>
        db.Notifications.Where(n => n.Id == notificationId && n.RecipientId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true).SetProperty(n => n.ReadAtUtc, now), ct);

    public Task WithdrawAsync(IQueryable<Guid?> ids, NotificationMessage message, CancellationToken ct)
    {
        var messageJson = JsonSerializer.Serialize(message);
        return db.Notifications.Where(n => ids.Contains(n.Id)).ExecuteUpdateAsync(s => s
            .SetProperty(n => n.LinkUrl, (string?)null).SetProperty(n => n.Title, string.Empty)
            .SetProperty(n => n.MessageJson, messageJson).SetProperty(n => n.IsRead, true), ct);
    }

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
