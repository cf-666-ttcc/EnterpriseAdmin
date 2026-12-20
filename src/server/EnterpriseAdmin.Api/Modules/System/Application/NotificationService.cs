using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Realtime;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Dtos;

namespace EnterpriseAdmin.Api.Modules.System.Application;

public sealed class NotificationService(
    INotificationStore store,
    TimeProvider clock,
    IRealtimePublisher realtime)
{
    public async Task<PagedResult<NotificationDto>> ListAsync(NotificationFeedQuery query, CancellationToken ct)
    {
        var page = await store.ListAsync(query, ct);
        var items = page.Items.Select(notification =>
        {
            var message = notification.MessageJson is null
                ? null
                : JsonSerializer.Deserialize<NotificationMessage>(notification.MessageJson)
                    ?? throw new JsonException("Notification message is missing.");
            return new NotificationDto(
                notification.Id,
                notification.Title,
                message?.Key,
                message?.Parameters ?? [],
                notification.LinkUrl,
                notification.IsRead,
                notification.CreatedAtUtc,
                notification.ReadAtUtc,
                notification.PendingAcknowledgement);
        }).ToList();

        return new PagedResult<NotificationDto>(items, page.Page, page.PageSize, page.Total, page.NextCursor);
    }

    public async Task<UnreadCountDto> GetUnreadCountAsync(Guid userId, CancellationToken ct)
    {
        var counts = await store.GetUnreadCountsAsync(userId, ct);
        return new UnreadCountDto(counts.Unread, counts.PendingAcknowledgement);
    }

    public async Task ReadAllAsync(ReadAllNotificationsCommand command, CancellationToken ct)
    {
        var cutoff = command.Before.UtcDateTime;
        var now = clock.GetUtcNow().UtcDateTime;
        var updated = await store.MarkAllReadAsync(command, now, ct);

        if (updated > 0)
        {
            await realtime.PublishToUserAsync(
                command.UserId,
                RealtimeChannels.Notifications,
                "readChanged",
                new { allBefore = cutoff },
                ct);
        }
    }

    public async Task MarkAsReadAsync(ReadNotificationCommand command, CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var result = await store.MarkReadAsync(command, now, ct);
        if (!result.Exists)
        {
            throw ApiException.NotFound("NOTIFICATION_NOT_FOUND", "通知不存在或无权访问");
        }

        if (result.Updated > 0)
        {
            await realtime.PublishToUserAsync(
                command.UserId,
                RealtimeChannels.Notifications,
                "readChanged",
                new { notificationId = command.NotificationId },
                ct);
        }
    }

}
