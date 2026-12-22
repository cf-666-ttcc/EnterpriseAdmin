using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Services;
using EnterpriseAdmin.Api.Modules.Monitoring;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EnterpriseAdmin.Api.Modules.Agents.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/agents/digests")]
[Authorize]
[ModuleOwner(AgentsModule.ModuleKey)]
public sealed class AgentDigestsController(AgentOpsDigestService digestService) : ControllerBase
{
    [HttpGet]
    [RequirePermission(MonitoringModule.Read)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentOpsDigestSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentOpsDigestSummaryDto>>> List(
        [FromQuery] int limit = 30,
        CancellationToken ct = default) =>
        Ok(await digestService.ListAsync(User.GetRequiredUserId(), limit, ct));

    [HttpGet("{id:guid}")]
    [RequirePermission(MonitoringModule.Read)]
    [ProducesResponseType(typeof(AgentOpsDigestDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentOpsDigestDetailDto>> GetDetail(Guid id, CancellationToken ct) =>
        Ok(await digestService.GetDetailAsync(User.GetRequiredUserId(), id, ct));

    [HttpPost("trigger")]
    [RequirePermission(AgentsModule.Manage)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(TriggerOpsDigestResponseDto), StatusCodes.Status202Accepted)]
    public async Task<ActionResult<TriggerOpsDigestResponseDto>> Trigger(CancellationToken ct)
    {
        var result = await digestService.TriggerManualAsync(
            User.GetRequiredUserId(),
            HttpContext.TraceIdentifier,
            ct);
        return Accepted($"/api/v1/agents/digests/{result.DigestId:D}", result);
    }
}
