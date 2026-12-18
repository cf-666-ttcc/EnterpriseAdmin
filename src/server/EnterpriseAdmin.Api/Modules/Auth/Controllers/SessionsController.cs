using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Auth.Dtos;
using EnterpriseAdmin.Api.Modules.Auth.Services;
using EnterpriseAdmin.Api.Modules.System;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Auth.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
[Authorize]
[ModuleOwner("system")]
public sealed class SessionsController : ControllerBase
{
    private readonly UserSessionService _sessions;

    public SessionsController(UserSessionService sessions)
    {
        _sessions = sessions;
    }

    [HttpGet("sessions")]
    [RequirePermission(SystemModule.SessionsRead)]
    public async Task<ActionResult<PagedResult<UserSessionDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? keyword,
        [FromQuery] Guid? departmentId,
        [FromQuery] Guid? userId,
        [FromQuery] string? clientIp,
        [FromQuery] bool includeRevoked,
        CancellationToken ct)
    {
        Guid? currentSid = User.TryGetSessionId(out var sid) ? sid : null;
        var result = await _sessions.ListAdminSessionsAsync(
            User.GetRequiredUserId(),
            new SessionListQuery(page, pageSize, keyword, departmentId, userId, clientIp, includeRevoked),
            currentSid,
            ct);
        return Ok(result);
    }

    [HttpGet("sessions/summary")]
    [RequirePermission(SystemModule.SessionsRead)]
    public async Task<ActionResult<SessionSummaryDto>> GetSummary(CancellationToken ct)
    {
        return Ok(await _sessions.GetAdminSummaryAsync(User.GetRequiredUserId(), ct));
    }

    [HttpPost("sessions/{id:guid}/revoke")]
    [RequirePermission(SystemModule.SessionsManage)]
    public async Task<IActionResult> AdminRevoke(Guid id, CancellationToken ct)
    {
        Guid? currentSid = User.TryGetSessionId(out var sid) ? sid : null;
        await _sessions.AdminRevokeSessionAsync(User.GetRequiredUserId(), id, currentSid, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPost("users/{userId:guid}/sessions/revoke-all")]
    [RequirePermission(SystemModule.SessionsManage)]
    public async Task<ActionResult<RevokeSessionsResultDto>> AdminRevokeAll(Guid userId, CancellationToken ct)
    {
        Guid? currentSid = User.TryGetSessionId(out var sid) ? sid : null;
        return Ok(await _sessions.AdminRevokeUserSessionsAsync(User.GetRequiredUserId(), userId, currentSid, HttpContext.TraceIdentifier, ct));
    }

    [HttpGet("me/sessions")]
    public async Task<ActionResult<IReadOnlyList<UserSessionDto>>> ListMine(CancellationToken ct)
    {
        Guid? currentSid = User.TryGetSessionId(out var sid) ? sid : null;
        return Ok(await _sessions.ListMySessionsAsync(User.GetRequiredUserId(), currentSid, ct));
    }

    [HttpPost("me/sessions/{id:guid}/revoke")]
    public async Task<IActionResult> RevokeMine(Guid id, CancellationToken ct)
    {
        Guid? currentSid = User.TryGetSessionId(out var sid) ? sid : null;
        await _sessions.RevokeMySessionAsync(User.GetRequiredUserId(), id, currentSid, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPost("me/sessions/revoke-others")]
    public async Task<ActionResult<RevokeSessionsResultDto>> RevokeMyOthers(CancellationToken ct)
    {
        Guid? currentSid = User.TryGetSessionId(out var sid) ? sid : null;
        return Ok(await _sessions.RevokeMyOtherSessionsAsync(User.GetRequiredUserId(), currentSid, HttpContext.TraceIdentifier, ct));
    }
}
