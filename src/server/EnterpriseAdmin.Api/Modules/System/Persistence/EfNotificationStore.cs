using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.System.Application;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Persistence;

public sealed class EfNotificationStore(AppDbContext db, IEnumerable<INotificationReceipts> receipts) : INotificationStore
{
    public async Task<PagedResult<NotificationFeedItem>> ListAsync(NotificationFeedQuery query, CancellationToken ct)
    {
        var (page, pageSize) = PaginationHelper.Normalize(query.Page, query.PageSize);

        var notifications = db.Notifications.AsNoTracking()
            .Where(notification => notification.RecipientId == query.UserId);
        var pending = Pending(query.UserId);
        if (query.Filter == "pending") notifications = notifications.Where(notification => pending.Contains(notification.Id));
        if (query.Filter == "read") notifications = notifications.Where(notification => notification.IsRead);
        if (query.UnreadOnly == true || query.Filter == "unread")
        {
            notifications = notifications.Where(notification => !notification.IsRead);
        }

        var window = await PaginationHelper.WindowAsync(notifications, page, pageSize, query.Cursor, ct);
        var rows = await window.Query
            .Select(notification => new NotificationFeedItem(
                notification.Id,
                notification.Title,
                notification.MessageJson,
                notification.LinkUrl,
                notification.IsRead,
                notification.CreatedAtUtc,
                notification.ReadAtUtc,
                pending.Contains(notification.Id)))
            .ToListAsync(ct);

        return window.Result(rows, item => (item.CreatedAtUtc, item.Id));
    }

    public async Task<NotificationUnreadCounts> GetUnreadCountsAsync(Guid userId, CancellationToken ct)
    {
        var unread = await db.Notifications.AsNoTracking()
            .CountAsync(notification => notification.RecipientId == userId && !notification.IsRead, ct);
        var pending = await Pending(userId).CountAsync(ct);
        return new NotificationUnreadCounts(unread, pending);
    }

    public Task<int> MarkAllReadAsync(ReadAllNotificationsCommand command, DateTime readAtUtc, CancellationToken ct)
    {
        var cutoff = command.Before.UtcDateTime;
        return db.Notifications
            .Where(notification => notification.RecipientId == command.UserId
                && !notification.IsRead
                && notification.CreatedAtUtc <= cutoff)
            .ExecuteUpdateAsync(update => update
                .SetProperty(notification => notification.IsRead, true)
                .SetProperty(notification => notification.ReadAtUtc, readAtUtc), ct);
    }

    public async Task<NotificationReadUpdate> MarkReadAsync(
        ReadNotificationCommand command,
        DateTime readAtUtc,
        CancellationToken ct)
    {
        var notification = db.Notifications
            .Where(item => item.Id == command.NotificationId && item.RecipientId == command.UserId);
        var updated = await notification.Where(item => !item.IsRead)
            .ExecuteUpdateAsync(update => update
                .SetProperty(item => item.IsRead, true)
                .SetProperty(item => item.ReadAtUtc, readAtUtc), ct);
        var exists = updated > 0 || await notification.AnyAsync(ct);
        return new NotificationReadUpdate(updated, exists);
    }

    private IQueryable<Guid?> Pending(Guid userId) => receipts.Aggregate(
        db.Notifications.Where(_ => false).Select(notification => (Guid?)notification.Id),
        (ids, source) => ids.Union(source.Pending(userId)));
}
