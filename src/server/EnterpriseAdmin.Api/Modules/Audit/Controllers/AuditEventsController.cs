using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;
using EnterpriseAdmin.Api.Modules.Audit.Jobs;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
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
    DateTime CreatedAtUtc,
    string? ClientIp = null);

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
    private readonly UserJobDispatcher? _jobDispatcher;

    public AuditEventsController(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        TimeProvider? timeProvider = null,
        AuditTraceService? traceService = null,
        UserJobDispatcher? jobDispatcher = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _traceService = traceService ?? new AuditTraceService(dbContext, []);
        _jobDispatcher = jobDispatcher;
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
        [FromQuery] string? cursor = null,
        [FromQuery] Guid? actorId = null,
        [FromQuery] string? actorName = null,
        [FromQuery] string? resourceType = null,
        [FromQuery] string? resourceId = null,
        [FromQuery] string? outcome = null,
        [FromQuery] string? clientIp = null)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, AuditModule.Read, ct);

        var (normalizedFrom, normalizedTo) = AuditQueryFilter.ValidateAndNormalizeRange(
            fromUtc, toUtc, _timeProvider.GetUtcNow().UtcDateTime);

        var filter = new AuditFilterCriteria(
            action,
            traceId,
            actorId,
            actorName,
            resourceType,
            resourceId,
            outcome,
            clientIp,
            normalizedFrom,
            normalizedTo);

        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var query = AuditQueryFilter.Apply(
            _dbContext.AuditEvents.AsNoTracking(),
            filter,
            _dbContext.Database.IsRelational());

        var window = await PaginationHelper.WindowAsync(query, p, ps, cursor, ct);
        var items = await window.Query
            .Select(a => new AuditEventDto(
                a.Id, a.ActorId, a.ActorName, a.Action, a.ResourceType, a.ResourceId,
                a.Outcome, a.TraceId, a.MetadataJson, a.CreatedAtUtc, a.ClientIp))
            .ToListAsync(ct);

        return Ok(window.Result(items, x => (x.CreatedAtUtc, x.Id)));
    }

    [HttpPost("exports")]
    [RequirePermission(AuditModule.Read)]
    [EnableRateLimiting("export")]
    [ProducesResponseType<EnqueuedJobResponse>(StatusCodes.Status202Accepted)]
    public async Task<ActionResult<EnqueuedJobResponse>> Export(
        [FromBody] ExportAuditEventsRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, AuditModule.Read, ct);

        var (normalizedFrom, normalizedTo) = AuditQueryFilter.ValidateAndNormalizeRange(
            request.FromUtc,
            request.ToUtc,
            _timeProvider.GetUtcNow().UtcDateTime,
            defaultLast30DaysIfEmpty: true);
        var canonicalOutcome = AuditQueryFilter.ValidateOutcome(request.Outcome);

        var dispatcher = _jobDispatcher
            ?? throw new InvalidOperationException("UserJobDispatcher is not registered.");

        var payload = new AuditExportJobPayload(
            request.Action,
            request.TraceId,
            request.ActorId,
            request.ActorName,
            request.ResourceType,
            request.ResourceId,
            canonicalOutcome,
            request.ClientIp,
            normalizedFrom,
            normalizedTo);

        var jobId = await dispatcher.EnqueueAsync<AuditExportJob>(
            userId,
            AuditExportJob.JobType,
            payload,
            dedupKey: null,
            jobCall: (job, id, token) => job.RunAsync(id, token),
            ct: ct,
            correlationId: HttpContext.TraceIdentifier,
            queue: "heavy");

        var response = EnqueuedJobResponse.For(jobId);
        return Accepted(response.StatusUrl, response);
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
            a.Outcome, a.TraceId, a.MetadataJson, a.CreatedAtUtc, a.ClientIp));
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
}
