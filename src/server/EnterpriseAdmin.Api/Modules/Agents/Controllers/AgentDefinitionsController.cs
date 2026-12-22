using Asp.Versioning;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Agents.Controllers;

[ApiController]
[ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/agents/definitions")]
[Authorize]
[ModuleOwner(AgentsModule.ModuleKey)]
public sealed class AgentDefinitionsController(AgentDefinitionService service) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentDefinitionSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentDefinitionSummaryDto>>> List(CancellationToken ct) =>
        Ok(await service.ListAsync(User.GetRequiredUserId(), ct));

    [HttpGet("tooling-catalog")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentToolingCatalogResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentToolingCatalogResponseDto>> GetToolingCatalog(CancellationToken ct) =>
        Ok(await service.GetToolingCatalogAsync(User.GetRequiredUserId(), ct));

    [HttpGet("{id:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentDefinitionDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentDefinitionDetailDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await service.GetByIdAsync(User.GetRequiredUserId(), id, ct));

    [HttpPost]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentDefinitionDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AgentDefinitionDetailDto>> Create(
        [FromBody] CreateAgentDefinitionRequest request,
        CancellationToken ct)
    {
        var created = await service.CreateAsync(
            User.GetRequiredUserId(),
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Created($"/api/v1/agents/definitions/{created.Id:D}", created);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentDefinitionDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentDefinitionDetailDto>> Update(
        Guid id,
        [FromBody] UpdateAgentDefinitionRequest request,
        CancellationToken ct) =>
        Ok(await service.UpdateAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct));

    [HttpPost("{id:guid}/clone")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentDefinitionDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AgentDefinitionDetailDto>> Clone(
        Guid id,
        [FromBody] CloneAgentDefinitionRequest? request,
        CancellationToken ct)
    {
        var cloned = await service.CloneAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Created($"/api/v1/agents/definitions/{cloned.Id:D}", cloned);
    }

    [HttpPost("{id:guid}/reset-builtin")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentDefinitionDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentDefinitionDetailDto>> ResetBuiltIn(
        Guid id,
        [FromBody] ResetAgentDefinitionRequest request,
        CancellationToken ct) =>
        Ok(await service.ResetBuiltInAsync(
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
        await service.DeleteAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpGet("{id:guid}/revisions")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentDefinitionRevisionDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentDefinitionRevisionDto>>> ListRevisions(Guid id, CancellationToken ct) =>
        Ok(await service.ListRevisionsAsync(User.GetRequiredUserId(), id, ct));

    [HttpPost("{id:guid}/revisions/{targetVersion:int}/rollback")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentDefinitionDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentDefinitionDetailDto>> Rollback(
        Guid id,
        int targetVersion,
        [FromBody] RollbackAgentDefinitionRequest request,
        CancellationToken ct) =>
        Ok(await service.RollbackAsync(
            User.GetRequiredUserId(),
            id,
            targetVersion,
            request,
            HttpContext.TraceIdentifier,
            ct));

    [HttpGet("{id:guid}/export")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentDefinitionExportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentDefinitionExportDto>> Export(Guid id, CancellationToken ct) =>
        Ok(await service.ExportAsync(User.GetRequiredUserId(), id, ct));

    [HttpPost("import")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(ImportAgentDefinitionResponseDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ImportAgentDefinitionResponseDto>> Import(
        [FromBody] ImportAgentDefinitionRequest request,
        CancellationToken ct) =>
        Ok(await service.ImportAsync(
            User.GetRequiredUserId(),
            request,
            HttpContext.TraceIdentifier,
            ct));
}
