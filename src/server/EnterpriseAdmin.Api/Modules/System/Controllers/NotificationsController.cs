using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.System.Application;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.System.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/notifications")]
[Authorize]
[ModuleOwner("system")]
public sealed class NotificationsController : ControllerBase
{
    private readonly NotificationService _notifications;

    public NotificationsController(NotificationService notifications)
    {
        _notifications = notifications;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<NotificationDto>>> List(
        [FromQuery] NotificationListQuery filters,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _notifications.ListAsync(new NotificationFeedQuery(
            userId, filters.Page, filters.PageSize, filters.UnreadOnly, filters.Cursor, filters.Filter), ct));
    }

    [HttpGet("unread-count")]
    public async Task<ActionResult<UnreadCountDto>> GetUnreadCount(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _notifications.GetUnreadCountAsync(userId, ct));
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> ReadAll([FromQuery] DateTimeOffset before, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _notifications.ReadAllAsync(new ReadAllNotificationsCommand(userId, before), ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkAsRead(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _notifications.MarkAsReadAsync(new ReadNotificationCommand(userId, id), ct);
        return NoContent();
    }
}
