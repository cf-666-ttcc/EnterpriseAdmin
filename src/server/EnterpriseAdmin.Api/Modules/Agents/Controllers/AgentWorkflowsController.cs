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
[Route("api/v{version:apiVersion}/agents/workflows")]
[Authorize]
[ModuleOwner(AgentsModule.ModuleKey)]
public sealed class AgentWorkflowsController(AgentWorkflowService workflowService) : ControllerBase
{
    [HttpGet]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentWorkflowSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentWorkflowSummaryDto>>> List(
        [FromQuery] bool includeDisabled = true,
        CancellationToken ct = default) =>
        Ok(await workflowService.ListWorkflowsAsync(User.GetRequiredUserId(), includeDisabled, ct));

    [HttpGet("{id:guid}")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentWorkflowDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentWorkflowDetailDto>> Get(Guid id, CancellationToken ct) =>
        Ok(await workflowService.GetWorkflowAsync(User.GetRequiredUserId(), id, ct));

    [HttpPost]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentWorkflowDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AgentWorkflowDetailDto>> Create(
        [FromBody] CreateAgentWorkflowRequest request,
        CancellationToken ct)
    {
        var created = await workflowService.CreateWorkflowAsync(
            User.GetRequiredUserId(),
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Created($"/api/v1/agents/workflows/{created.Id:D}", created);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentWorkflowDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentWorkflowDetailDto>> Update(
        Guid id,
        [FromBody] UpdateAgentWorkflowRequest request,
        CancellationToken ct) =>
        Ok(await workflowService.UpdateWorkflowAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct));

    [HttpPost("{id:guid}/clone")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(typeof(AgentWorkflowDetailDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<AgentWorkflowDetailDto>> Clone(
        Guid id,
        [FromBody] CloneAgentWorkflowRequest? request,
        CancellationToken ct)
    {
        var cloned = await workflowService.CloneWorkflowAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Created($"/api/v1/agents/workflows/{cloned.Id:D}", cloned);
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission(AgentsModule.Manage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await workflowService.DeleteWorkflowAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/runs")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(AgentWorkflowRunDetailDto), StatusCodes.Status202Accepted)]
    public async Task<ActionResult<AgentWorkflowRunDetailDto>> StartRun(
        Guid id,
        [FromBody] StartAgentWorkflowRunRequest request,
        CancellationToken ct)
    {
        var started = await workflowService.StartRunAsync(
            User.GetRequiredUserId(),
            id,
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Accepted($"/api/v1/agents/workflows/runs/{started.Id:D}", started);
    }

    [HttpGet("runs")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(IReadOnlyList<AgentWorkflowRunSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AgentWorkflowRunSummaryDto>>> ListRuns(
        [FromQuery] Guid? workflowId = null,
        [FromQuery] int limit = 30,
        CancellationToken ct = default) =>
        Ok(await workflowService.ListRunsAsync(User.GetRequiredUserId(), workflowId, limit, ct));

    [HttpGet("runs/{runId:guid}")]
    [RequirePermission(AgentsModule.Chat)]
    [ProducesResponseType(typeof(AgentWorkflowRunDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<AgentWorkflowRunDetailDto>> GetRun(Guid runId, CancellationToken ct) =>
        Ok(await workflowService.GetRunDetailAsync(User.GetRequiredUserId(), runId, ct));

    [HttpPost("runs/{runId:guid}/approve")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(AgentWorkflowRunDetailDto), StatusCodes.Status202Accepted)]
    public async Task<ActionResult<AgentWorkflowRunDetailDto>> SubmitApproval(
        Guid runId,
        [FromBody] SubmitWorkflowApprovalRequest request,
        CancellationToken ct)
    {
        var resumed = await workflowService.SubmitApprovalAsync(
            User.GetRequiredUserId(),
            runId,
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Accepted($"/api/v1/agents/workflows/runs/{resumed.Id:D}", resumed);
    }

    [HttpPost("runs/{runId:guid}/checkpoints/{checkpointId}/resume")]
    [RequirePermission(AgentsModule.Chat)]
    [EnableRateLimiting("agent")]
    [ProducesResponseType(typeof(AgentWorkflowRunDetailDto), StatusCodes.Status202Accepted)]
    public async Task<ActionResult<AgentWorkflowRunDetailDto>> ResumeCheckpoint(
        Guid runId,
        string checkpointId,
        [FromBody] ResumeWorkflowCheckpointRequest? request,
        CancellationToken ct)
    {
        var resumed = await workflowService.ResumeFromCheckpointAsync(
            User.GetRequiredUserId(),
            runId,
            checkpointId,
            request,
            HttpContext.TraceIdentifier,
            ct);
        return Accepted($"/api/v1/agents/workflows/runs/{resumed.Id:D}", resumed);
    }
}
