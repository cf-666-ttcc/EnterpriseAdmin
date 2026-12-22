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
[Route("api/v{version:apiVersion}/agents/providers")]
[Authorize]
[ModuleOwner(AgentsModule.ModuleKey)]
public sealed class AgentProvidersController(AgentProviderService providerService) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentProviderDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentProviderDto>>> List(CancellationToken ct) =>
        Ok(await providerService.ListAsync(User.GetRequiredUserId(), ct));

    [HttpPost]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentProviderDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AgentProviderDto>> Create(
        [FromBody] CreateAgentProviderRequest request,
        CancellationToken ct)
    {
        var created = await providerService.CreateAsync(
            User.GetRequiredUserId(),
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Created($"/api/v1/agents/providers/{created.Id:D}", created);
    }

    [HttpPatch("{id:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentProviderDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentProviderDto>> Update(
        Guid id,
        [FromBody] UpdateAgentProviderRequest request,
        CancellationToken ct) =>
        Ok(await providerService.UpdateAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct));

    [HttpPost("{id:guid}/default")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentProviderDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentProviderDto>> SetDefault(
        Guid id,
        [FromBody] SetDefaultAgentProviderRequest request,
        CancellationToken ct) =>
        Ok(await providerService.SetDefaultAsync(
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
        await providerService.DeleteAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/test")]
    [RequirePermission(AgentsModule.Manage)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(TestAgentProviderResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<TestAgentProviderResponseDto>> Test(
        Guid id,
        [FromBody] TestAgentProviderRequest? request,
        CancellationToken ct) =>
        Ok(await providerService.TestConnectivityAsync(
            User.GetRequiredUserId(),
            id,
            request ?? new TestAgentProviderRequest(),
            HttpContext.TraceIdentifier,
            ct));

    [HttpPost("models/discover")]
    [RequirePermission(AgentsModule.Manage)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(DiscoverAgentProviderModelsResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DiscoverAgentProviderModelsResponseDto>> DiscoverModels(
        [FromBody] DiscoverAgentProviderModelsRequest request,
        CancellationToken ct) =>
        Ok(await providerService.DiscoverModelsAsync(
            User.GetRequiredUserId(),
            request,
            HttpContext.TraceIdentifier,
            ct));
}
