using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EnterpriseAdmin.Api.Modules.Agents.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/agents/mcp-servers")]
[Authorize]
[ModuleOwner(AgentsModule.ModuleKey)]
public sealed class AgentMcpServersController(AgentMcpServerService mcpService) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentMcpServerDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentMcpServerDto>>> List(CancellationToken ct) =>
        Ok(await mcpService.ListAsync(User.GetRequiredUserId(), ct));

    [HttpPost]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentMcpServerDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AgentMcpServerDto>> Create(
        [FromBody] CreateAgentMcpServerRequest request,
        CancellationToken ct)
    {
        var created = await mcpService.CreateAsync(
            User.GetRequiredUserId(),
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Created($"/api/v1/agents/mcp-servers/{created.Id:D}", created);
    }

    [HttpPatch("{id:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentMcpServerDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentMcpServerDto>> Update(
        Guid id,
        [FromBody] UpdateAgentMcpServerRequest request,
        CancellationToken ct) =>
        Ok(await mcpService.UpdateAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct));

    [HttpDelete("{id:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await mcpService.DeleteAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/test")]
    [RequirePermission(AgentsModule.Manage)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(TestAgentMcpServerResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<TestAgentMcpServerResponseDto>> Test(Guid id, CancellationToken ct) =>
        Ok(await mcpService.TestAndSyncAsync(
            User.GetRequiredUserId(),
            id,
            HttpContext.TraceIdentifier,
            ct));
}
