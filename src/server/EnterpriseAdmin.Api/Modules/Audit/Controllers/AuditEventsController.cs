using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Services;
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
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/audit-events")]
[Authorize]
[ModuleOwner("audit")]
public sealed class AuditEventsController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly TimeProvider _timeProvider;
    private readonly AuditTraceService _traceService;

    public AuditEventsController(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        TimeProvider? timeProvider = null,
        AuditTraceService? traceService = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _traceService = traceService ?? new AuditTraceService(dbContext, []);
    }

    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<AuditEventDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? action,
        [FromQuery] string? traceId,
        [FromQuery] DateTime? fromUtc,
        [FromQuery] DateTime? toUtc,
        CancellationToken ct,
        [FromQuery] string? cursor = null)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, AuditModule.Read, ct);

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
        else if (normalizedFrom.HasValue && (_timeProvider.GetUtcNow().UtcDateTime - normalizedFrom.Value).TotalDays > 90)
        {
            throw ApiException.BadRequest("AUDIT_RANGE_TOO_LARGE", "单侧时间范围不能早于 90 天前，请同时指定结束时间");
        }

        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var query = _dbContext.AuditEvents.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(action))
        {
            var act = SearchPattern.ContainsLiteral(action.Trim());
            query = query.Where(a => EF.Functions.ILike(a.Action, act, "!"));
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

        var window = await PaginationHelper.WindowAsync(query, p, ps, cursor, ct);
        var items = await window.Query
            .Select(a => new AuditEventDto(
                a.Id, a.ActorId, a.ActorName, a.Action, a.ResourceType, a.ResourceId,
                a.Outcome, a.TraceId, a.MetadataJson, a.CreatedAtUtc))
            .ToListAsync(ct);

        return Ok(window.Result(items, x => (x.CreatedAtUtc, x.Id)));
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<AuditEventDto>> GetById(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, AuditModule.Read, ct);

        var a = await _dbContext.AuditEvents.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("AUDIT_EVENT_NOT_FOUND", "审计记录不存在");

        return Ok(new AuditEventDto(
            a.Id, a.ActorId, a.ActorName, a.Action, a.ResourceType, a.ResourceId,
            a.Outcome, a.TraceId, a.MetadataJson, a.CreatedAtUtc));
    }

    [HttpGet("{id:guid}/detail")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<AuditEventDetailDto>> GetDetail(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, AuditModule.Read, ct);
        return Ok(await _traceService.GetDetailAsync(id, userId, ct));
    }

    [HttpGet("lookup")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<AuditEventDetailDto>> Lookup(
        [FromQuery] string refType,
        [FromQuery] string refId,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, AuditModule.Read, ct);
        return Ok(await _traceService.LookupByReferenceAsync(refType, refId, userId, ct));
    }

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
