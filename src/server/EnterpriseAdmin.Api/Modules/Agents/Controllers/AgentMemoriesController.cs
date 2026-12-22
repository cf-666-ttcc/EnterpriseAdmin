using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Agents.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/agents/memories")]
[Authorize]
[ModuleOwner(AgentsModule.ModuleKey)]
public sealed class AgentMemoriesController(AgentMemoryService memoryService) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentMemoryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentMemoryDto>>> List(
        [FromQuery] string? scope = null,
        [FromQuery] string? category = null,
        [FromQuery] string? moduleKey = null,
        [FromQuery] string? keyword = null,
        CancellationToken ct = default) =>
        Ok(await memoryService.ListAsync(User.GetRequiredUserId(), scope, category, moduleKey, keyword, ct));

    [HttpPost]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentMemoryDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AgentMemoryDto>> Create(
        [FromBody] CreateAgentMemoryRequest request,
        CancellationToken ct)
    {
        var created = await memoryService.CreateAsync(
            User.GetRequiredUserId(),
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Created($"/api/v1/agents/memories/{created.Id:D}", created);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentMemoryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentMemoryDto>> Update(
        Guid id,
        [FromBody] UpdateAgentMemoryRequest request,
        CancellationToken ct) =>
        Ok(await memoryService.UpdateAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct));

    [HttpDelete("{id:guid}")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await memoryService.DeleteAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }
}
