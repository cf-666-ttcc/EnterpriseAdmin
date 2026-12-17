using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Schedules.Dtos;
using EnterpriseAdmin.Api.Modules.Schedules.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Schedules.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/schedules")]
[Authorize]
[ModuleOwner(SchedulesModule.ModuleKey)]
public sealed class SchedulesController(ScheduleService service) : ControllerBase
{
    [HttpGet("catalog")]
    [RequirePermission(SchedulesModule.Read)]
    public Task<IReadOnlyList<SchedulableJobCatalogItemDto>> Catalog(CancellationToken ct) =>
        service.GetCatalogAsync(User.GetRequiredUserId(), ct);

    [HttpGet]
    [RequirePermission(SchedulesModule.Read)]
    public Task<PagedResult<JobScheduleDto>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? status,
        [FromQuery] string? jobType,
        [FromQuery] bool? needsHandover,
        [FromQuery] string? keyword,
        CancellationToken ct) =>
        service.ListAsync(User.GetRequiredUserId(), page, pageSize, status, jobType, needsHandover, keyword, ct);

    [HttpGet("{id:guid}")]
    [RequirePermission(SchedulesModule.Read)]
    public Task<JobScheduleDto> GetById(Guid id, CancellationToken ct) =>
        service.GetByIdAsync(User.GetRequiredUserId(), id, ct);

    [HttpPost("preview")]
    [RequirePermission(SchedulesModule.Read, SchedulesModule.Manage)]
    public Task<SchedulePreviewDto> Preview([FromBody] SchedulePreviewRequest request, CancellationToken ct) =>
        service.PreviewAsync(User.GetRequiredUserId(), request, ct);

    [HttpPost]
    [RequirePermission(SchedulesModule.Manage)]
    [ProducesResponseType<JobScheduleDto>(StatusCodes.Status201Created)]
    public async Task<ActionResult<JobScheduleDto>> Create([FromBody] CreateScheduleRequest request, CancellationToken ct)
    {
        var created = await service.CreateAsync(User.GetRequiredUserId(), request, HttpContext.TraceIdentifier, ct);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPatch("{id:guid}")]
    [RequirePermission(SchedulesModule.Manage)]
    public Task<JobScheduleDto> Update(Guid id, [FromBody] UpdateScheduleRequest request, CancellationToken ct) =>
        service.UpdateAsync(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier, ct);

    [HttpPost("{id:guid}/pause")]
    [RequirePermission(SchedulesModule.Manage)]
    public Task<JobScheduleDto> Pause(Guid id, [FromBody] PauseScheduleRequest request, CancellationToken ct) =>
        service.PauseAsync(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier, ct);

    [HttpPost("{id:guid}/resume")]
    [RequirePermission(SchedulesModule.Manage)]
    public Task<JobScheduleDto> Resume(Guid id, [FromBody] ResumeScheduleRequest request, CancellationToken ct) =>
        service.ResumeAsync(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier, ct);

    [HttpPost("{id:guid}/handover")]
    [RequirePermission(SchedulesModule.Manage)]
    public Task<JobScheduleDto> Handover(Guid id, [FromBody] HandoverScheduleRequest request, CancellationToken ct) =>
        service.HandoverAsync(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier, ct);

    [HttpPost("{id:guid}/run")]
    [RequirePermission(SchedulesModule.Run)]
    public Task<ScheduleRunDto> RunNow(Guid id, [FromBody] ManualRunScheduleRequest? request, CancellationToken ct) =>
        service.ManualRunAsync(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier, ct);

    [HttpGet("{id:guid}/runs")]
    [RequirePermission(SchedulesModule.Read)]
    public Task<PagedResult<ScheduleRunDto>> ListRuns(
        Guid id,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken ct) =>
        service.ListRunsAsync(User.GetRequiredUserId(), id, page, pageSize, ct);

    [HttpPost("{id:guid}/runs/{runId:guid}/retry")]
    [RequirePermission(SchedulesModule.Run)]
    public Task<ScheduleRunDto> RetryRun(Guid id, Guid runId, CancellationToken ct) =>
        service.RetryRunAsync(User.GetRequiredUserId(), id, runId, HttpContext.TraceIdentifier, ct);
}
