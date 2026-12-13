using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Audit.Controllers;

public sealed record AuditEventDto(
    Guid Id,
    Guid? ActorId,
    string ActorName,
    string Action,
    string ResourceType,
    string? ResourceId,
    string Outcome,
    string TraceId,
    string? MetadataJson,
    DateTime CreatedAtUtc);

[ApiController]
[Route("api/v1/audit-events")]
[Authorize]
public sealed class AuditEventsController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;

    public AuditEventsController(AppDbContext dbContext, IAuthorizationScopeService authScope)
    {
        _dbContext = dbContext;
        _authScope = authScope;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<AuditEventDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? action,
        [FromQuery] string? traceId,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, PermissionCatalog.AuditRead, ct);

        DateTime? normalizedFrom = fromUtc.HasValue ? NormalizeToUtc(fromUtc.Value) : null;
        DateTime? normalizedTo = toUtc.HasValue ? NormalizeToUtc(toUtc.Value) : null;

        if (normalizedFrom.HasValue && normalizedTo.HasValue)
        {
            if (normalizedFrom.Value > normalizedTo.Value)
            {
                throw ApiException.BadRequest("AUDIT_INVALID_RANGE", "开始时间不能晚于结束时间");
            }

            if ((normalizedTo.Value - normalizedFrom.Value).TotalDays > 90)
            {
                throw ApiException.BadRequest("AUDIT_RANGE_TOO_LARGE", "审计查询时间范围不能超过 90 天");
            }
        }
        else if (normalizedFrom.HasValue && (DateTime.UtcNow - normalizedFrom.Value).TotalDays > 90)
        {
            throw ApiException.BadRequest("AUDIT_RANGE_TOO_LARGE", "单侧时间范围不能早于 90 天前，请同时指定结束时间");
        }

        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var query = _dbContext.AuditEvents.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(action))
        {
            var act = action.Trim();
            query = query.Where(a => a.Action.Contains(act));
        }

        if (!string.IsNullOrWhiteSpace(traceId))
        {
            var tid = traceId.Trim();
            query = query.Where(a => a.TraceId == tid);
        }

        if (normalizedFrom.HasValue)
        {
            query = query.Where(a => a.CreatedAtUtc >= normalizedFrom.Value);
        }

        if (normalizedTo.HasValue)
        {
            query = query.Where(a => a.CreatedAtUtc <= normalizedTo.Value);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(a => new AuditEventDto(
                a.Id, a.ActorId, a.ActorName, a.Action, a.ResourceType, a.ResourceId,
                a.Outcome, a.TraceId, a.MetadataJson, a.CreatedAtUtc))
            .ToListAsync(ct);

        return Ok(new PagedResult<AuditEventDto>(items, p, ps, total));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AuditEventDto>> GetById(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, PermissionCatalog.AuditRead, ct);

        var a = await _dbContext.AuditEvents.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("AUDIT_EVENT_NOT_FOUND", "审计记录不存在");

        return Ok(new AuditEventDto(
            a.Id, a.ActorId, a.ActorName, a.Action, a.ResourceType, a.ResourceId,
            a.Outcome, a.TraceId, a.MetadataJson, a.CreatedAtUtc));
    }

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
