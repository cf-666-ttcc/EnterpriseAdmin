using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Audit.Application;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EnterpriseAdmin.Api.Modules.Audit.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/audit-events")]
[Authorize]
[ModuleOwner("audit")]
public sealed class AuditEventsController(
    AuditEventQueries queries,
    IAuthorizationScopeService authScope,
    AuditTraceService traceService,
    IAuditExportEnqueuer? exportEnqueuer = null) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<PagedResult<AuditEventDto>>> List(
        [FromQuery] AuditEventListFilters filters,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await queries.ListAsync(new AuditEventListQuery(filters, userId), ct));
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
        var filters = await queries.PrepareExportAsync(userId, new AuditEventExportFilters(
            request.Action,
            request.TraceId,
            request.ActorId,
            request.ActorName,
            request.ResourceType,
            request.ResourceId,
            request.Outcome,
            request.ClientIp,
            request.FromUtc,
            request.ToUtc), ct);

        var jobId = await (exportEnqueuer
            ?? throw new InvalidOperationException("Audit export is not registered."))
            .EnqueueAsync(userId, filters, HttpContext.TraceIdentifier, ct);

        var response = EnqueuedJobResponse.For(jobId);
        return Accepted(response.StatusUrl, response);
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<AuditEventDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await queries.GetByIdAsync(new AuditEventByIdQuery(id, User.GetRequiredUserId()), ct));

    [HttpGet("{id:guid}/detail")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<AuditEventDetailDto>> GetDetail(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await authScope.RequirePermissionAndScopeAsync(new PermissionScopeQuery(userId, AuditModule.Read), ct);
        return Ok(await traceService.GetDetailAsync(new AuditEventDetailQuery(id, userId), ct));
    }

    [HttpGet("lookup")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<AuditEventDetailDto>> Lookup(
        [FromQuery] AuditReferenceLookupFilters filters,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await authScope.RequirePermissionAndScopeAsync(new PermissionScopeQuery(userId, AuditModule.Read), ct);
        return Ok(await traceService.LookupByReferenceAsync(
            new AuditReferenceQuery(filters.RefType, filters.RefId, userId), ct));
    }
}
