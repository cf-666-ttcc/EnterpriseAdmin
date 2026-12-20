using EnterpriseAdmin.Api.Common.Models;

namespace EnterpriseAdmin.Api.Modules.System.Application;

public sealed record NotificationFeedQuery(
    Guid UserId,
    int? Page = null,
    int? PageSize = null,
    bool? UnreadOnly = null,
    string? Cursor = null,
    string? Filter = null);

public sealed record ReadAllNotificationsCommand(Guid UserId, DateTimeOffset Before);

public sealed record ReadNotificationCommand(Guid UserId, Guid NotificationId);

public sealed record NotificationFeedItem(
    Guid Id,
    string Title,
    string? MessageJson,
    string? LinkUrl,
    bool IsRead,
    DateTime CreatedAtUtc,
    DateTime? ReadAtUtc,
    bool PendingAcknowledgement);

public sealed record NotificationUnreadCounts(int Unread, int PendingAcknowledgement);

public sealed record NotificationReadUpdate(int Updated, bool Exists);

/// <summary>Persistence port for the notification feed use cases.</summary>
public interface INotificationStore
{
    Task<PagedResult<NotificationFeedItem>> ListAsync(NotificationFeedQuery query, CancellationToken ct);
    Task<NotificationUnreadCounts> GetUnreadCountsAsync(Guid userId, CancellationToken ct);
    Task<int> MarkAllReadAsync(ReadAllNotificationsCommand command, DateTime readAtUtc, CancellationToken ct);
    Task<NotificationReadUpdate> MarkReadAsync(ReadNotificationCommand command, DateTime readAtUtc, CancellationToken ct);
}
