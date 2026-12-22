using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Agents.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/agents/skills")]
[Authorize]
[ModuleOwner(AgentsModule.ModuleKey)]
public sealed class AgentSkillsController(AgentSkillService skillService) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentSkillDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentSkillDto>>> List(CancellationToken ct) =>
        Ok(await skillService.ListAsync(User.GetRequiredUserId(), ct));

    [HttpPost]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentSkillDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AgentSkillDto>> Create(
        [FromBody] CreateAgentSkillRequest request,
        CancellationToken ct)
    {
        var created = await skillService.CreateAsync(User.GetRequiredUserId(), request, HttpContext.TraceIdentifier, ct);
        return Created($"/api/v1/agents/skills/{created.Id:D}", created);
    }

    [HttpPatch("{id:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentSkillDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentSkillDto>> Update(
        Guid id,
        [FromBody] UpdateAgentSkillRequest request,
        CancellationToken ct) =>
        Ok(await skillService.UpdateAsync(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier, ct));

    [HttpDelete("{id:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await skillService.DeleteAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }
}
