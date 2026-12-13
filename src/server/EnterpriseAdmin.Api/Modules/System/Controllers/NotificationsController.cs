using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Controllers;

public sealed record NotificationDto(
    Guid Id,
    string Title,
    string? LinkUrl,
    bool IsRead,
    DateTime CreatedAtUtc,
    DateTime? ReadAtUtc);

public sealed record UnreadCountDto(int Count);

[ApiController]
[Route("api/v1/notifications")]
[Authorize]
public sealed class NotificationsController : ControllerBase
{
    private readonly AppDbContext _dbContext;

    public NotificationsController(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<NotificationDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] bool? unreadOnly,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);

        var query = _dbContext.Notifications.AsNoTracking().Where(n => n.RecipientId == userId);
        if (unreadOnly == true)
        {
            query = query.Where(n => !n.IsRead);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(n => n.CreatedAtUtc)
            .ThenByDescending(n => n.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(n => new NotificationDto(n.Id, n.Title, n.LinkUrl, n.IsRead, n.CreatedAtUtc, n.ReadAtUtc))
            .ToListAsync(ct);

        return Ok(new PagedResult<NotificationDto>(items, p, ps, total));
    }

    [HttpGet("unread-count")]
    public async Task<ActionResult<UnreadCountDto>> GetUnreadCount(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var count = await _dbContext.Notifications.AsNoTracking().CountAsync(n => n.RecipientId == userId && !n.IsRead, ct);
        return Ok(new UnreadCountDto(count));
    }

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> MarkAsRead(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var notification = await _dbContext.Notifications
            .FirstOrDefaultAsync(n => n.Id == id && n.RecipientId == userId, ct)
            ?? throw ApiException.NotFound("NOTIFICATION_NOT_FOUND", "通知不存在或无权访问");

        if (!notification.IsRead)
        {
            notification.IsRead = true;
            notification.ReadAtUtc = DateTime.UtcNow;
            await _dbContext.SaveChangesAsync(ct);
        }

        return NoContent();
    }
}
