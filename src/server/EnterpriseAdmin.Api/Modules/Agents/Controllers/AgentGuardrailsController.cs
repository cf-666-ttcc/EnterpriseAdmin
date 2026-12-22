using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Agents.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/agents/guardrails")]
[Authorize]
[ModuleOwner(AgentsModule.ModuleKey)]
public sealed class AgentGuardrailsController(AgentGuardrailService guardrailService) : ControllerBase
{
    [HttpGet("rules")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentGuardrailRuleDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentGuardrailRuleDto>>> ListRules(CancellationToken ct) =>
        Ok(await guardrailService.ListRulesAsync(User.GetRequiredUserId(), ct));

    [HttpPost("rules")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentGuardrailRuleDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AgentGuardrailRuleDto>> CreateRule(
        [FromBody] CreateAgentGuardrailRuleRequest request,
        CancellationToken ct)
    {
        var created = await guardrailService.CreateRuleAsync(
            User.GetRequiredUserId(),
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Created($"/api/v1/agents/guardrails/rules/{created.Id:D}", created);
    }

    [HttpPut("rules/{id:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentGuardrailRuleDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentGuardrailRuleDto>> UpdateRule(
        Guid id,
        [FromBody] UpdateAgentGuardrailRuleRequest request,
        CancellationToken ct) =>
        Ok(await guardrailService.UpdateRuleAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct));

    [HttpDelete("rules/{id:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> DeleteRule(Guid id, CancellationToken ct)
    {
        await guardrailService.DeleteRuleAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPost("evaluate")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(EvaluateAgentGuardrailResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<EvaluateAgentGuardrailResponseDto>> Evaluate(
        [FromBody] EvaluateAgentGuardrailRequest request,
        CancellationToken ct) =>
        Ok(await guardrailService.EvaluateDryRunAsync(User.GetRequiredUserId(), request, ct));

    [HttpGet("logs")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentGuardrailLogDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentGuardrailLogDto>>> ListLogs(
        [FromQuery] string? phase = null,
        [FromQuery] string? verdict = null,
        [FromQuery] int limit = 80,
        CancellationToken ct = default) =>
        Ok(await guardrailService.ListLogsAsync(User.GetRequiredUserId(), phase, verdict, limit, ct));
}
