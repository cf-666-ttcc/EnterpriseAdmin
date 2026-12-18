using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Realtime;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Controllers;

public sealed record NotificationDto(
    Guid Id,
    string Title,
    string? MessageKey,
    Dictionary<string, string> MessageParams,
    string? LinkUrl,
    bool IsRead,
    DateTime CreatedAtUtc,
    DateTime? ReadAtUtc,
    bool PendingAcknowledgement);

public sealed record UnreadCountDto(int Count, int PendingAcknowledgement);

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/notifications")]
[Authorize]
[ModuleOwner("system")]
public sealed class NotificationsController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly TimeProvider _timeProvider;

    private readonly IEnumerable<INotificationReceipts> _receipts;
    private readonly IRealtimePublisher _realtime;

    public NotificationsController(
        AppDbContext dbContext,
        IEnumerable<INotificationReceipts> receipts,
        TimeProvider? timeProvider = null,
        IRealtimePublisher? realtime = null)
    {
        _dbContext = dbContext;
        _receipts = receipts;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _realtime = realtime ?? NullRealtimePublisher.Instance;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<NotificationDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] bool? unreadOnly,
        CancellationToken ct,
        [FromQuery] string? cursor = null,
        [FromQuery] string? filter = null)
    {
        var userId = User.GetRequiredUserId();
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);

        var query = _dbContext.Notifications.AsNoTracking().Where(n => n.RecipientId == userId);
        var pending = Pending(userId);
        if (filter == "pending") query = query.Where(n => pending.Contains(n.Id));
        if (filter == "read") query = query.Where(n => n.IsRead);
        if (unreadOnly == true || filter == "unread")
        {
            query = query.Where(n => !n.IsRead);
        }

        var window = await PaginationHelper.WindowAsync(query, p, ps, cursor, ct);
        var rows = await window.Query
            .Select(n => new { n.Id, n.Title, n.MessageJson, n.LinkUrl, n.IsRead, n.CreatedAtUtc, n.ReadAtUtc, Pending = pending.Contains(n.Id) })
            .ToListAsync(ct);
        var items = rows.ConvertAll(n =>
        {
            var message = n.MessageJson is null ? null : JsonSerializer.Deserialize<NotificationMessage>(n.MessageJson)
                ?? throw new JsonException("Notification message is missing.");
            return new NotificationDto(n.Id, n.Title, message?.Key, message?.Parameters ?? [], n.LinkUrl,
                n.IsRead, n.CreatedAtUtc, n.ReadAtUtc, n.Pending);
        });

        return Ok(window.Result(items, x => (x.CreatedAtUtc, x.Id)));
    }

    [HttpGet("unread-count")]
    public async Task<ActionResult<UnreadCountDto>> GetUnreadCount(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var count = await _dbContext.Notifications.AsNoTracking().CountAsync(n => n.RecipientId == userId && !n.IsRead, ct);
        return Ok(new UnreadCountDto(count, await Pending(userId).CountAsync(ct)));
    }

    private IQueryable<Guid?> Pending(Guid userId) => _receipts.Aggregate(
        _dbContext.Notifications.Where(_ => false).Select(n => (Guid?)n.Id),
        (ids, source) => ids.Union(source.Pending(userId)));

    [HttpPost("read-all")]
    public async Task<IActionResult> ReadAll([FromQuery] DateTimeOffset before, CancellationToken ct)
    {
        var user = User.GetRequiredUserId();
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var cutoff = before.UtcDateTime;
        var updated = await _dbContext.Notifications.Where(n => n.RecipientId == user && !n.IsRead && n.CreatedAtUtc <= cutoff)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true).SetProperty(n => n.ReadAtUtc, now), ct);
        if (updated > 0)
        {
            await _realtime.PublishToUserAsync(user, RealtimeChannels.Notifications, "readChanged", new { allBefore = cutoff }, ct);
        }
        return NoContent();
    }

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkAsRead(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var notification = _dbContext.Notifications.Where(n => n.Id == id && n.RecipientId == userId);
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var updated = await notification.Where(n => !n.IsRead).ExecuteUpdateAsync(
            s => s.SetProperty(n => n.IsRead, true).SetProperty(n => n.ReadAtUtc, now), ct);
        if (updated == 0 && !await notification.AnyAsync(ct))
            throw ApiException.NotFound("NOTIFICATION_NOT_FOUND", "通知不存在或无权访问");

        if (updated > 0)
        {
            await _realtime.PublishToUserAsync(userId, RealtimeChannels.Notifications, "readChanged", new { notificationId = id }, ct);
        }

        return NoContent();
    }
}
