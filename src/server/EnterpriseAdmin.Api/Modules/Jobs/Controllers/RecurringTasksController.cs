using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Jobs.Controllers;

public sealed record RecurringTaskTemplateDto(
    string TemplateKey,
    string DisplayName,
    string Description,
    string DefaultCron,
    string DefaultPayloadJson,
    string OwnerModuleKey,
    bool ModuleEnabled);

public sealed record RecurringTaskDto(
    Guid Id,
    string TaskKey,
    string Name,
    string? Description,
    string TemplateKey,
    string TemplateDisplayName,
    string OwnerModuleKey,
    bool TemplateAvailable,
    string CronExpression,
    string Timezone,
    string? PayloadJson,
    bool IsEnabled,
    bool IsBuiltIn,
    DateTime? LastTriggeredAtUtc,
    DateTime? NextExecutionUtc,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record CreateRecurringTaskRequest(
    [Required] string TaskKey,
    [Required] string Name,
    string? Description,
    [Required] string TemplateKey,
    [Required] string CronExpression,
    [Required] string Timezone,
    string? PayloadJson,
    bool IsEnabled = true);

public sealed record UpdateRecurringTaskRequest(
    [Required] string Name,
    string? Description,
    [Required] string CronExpression,
    [Required] string Timezone,
    string? PayloadJson,
    bool IsEnabled);

public sealed record ToggleRecurringTaskRequest(bool IsEnabled);

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/recurring-tasks")]
[Authorize]
[ModuleOwner("jobs")]
public sealed class RecurringTasksController(RecurringTaskService service) : ControllerBase
{
    [HttpGet("templates")]
    [RequirePermission(JobsModule.RecurringManage)]
    [ProducesResponseType(typeof(IReadOnlyList<RecurringTaskTemplateDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<RecurringTaskTemplateDto>>> Templates(CancellationToken ct) =>
        Ok(await service.GetTemplatesAsync(ct));

    [HttpGet]
    [RequirePermission(JobsModule.RecurringManage)]
    [ProducesResponseType(typeof(PagedResult<RecurringTaskDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<RecurringTaskDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? keyword,
        [FromQuery] string? templateKey,
        [FromQuery] bool? isEnabled,
        CancellationToken ct) =>
        Ok(await service.ListAsync(page, pageSize, keyword, templateKey, isEnabled, ct));

    [HttpPost]
    [RequirePermission(JobsModule.RecurringManage)]
    [ProducesResponseType(typeof(RecurringTaskDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecurringTaskDto>> Create([FromBody] CreateRecurringTaskRequest request, CancellationToken ct)
    {
        var created = await service.CreateAsync(
            request,
            User.GetRequiredUserId(),
            HttpContext.TraceIdentifier,
            ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [HttpPut("{id:guid}")]
    [RequirePermission(JobsModule.RecurringManage)]
    [ProducesResponseType(typeof(RecurringTaskDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RecurringTaskDto>> Update(Guid id, [FromBody] UpdateRecurringTaskRequest request, CancellationToken ct) =>
        Ok(await service.UpdateAsync(
            id,
            request,
            User.GetRequiredUserId(),
            HttpContext.TraceIdentifier,
            ct));

    [HttpPost("{id:guid}/toggle")]
    [RequirePermission(JobsModule.RecurringManage)]
    [ProducesResponseType(typeof(RecurringTaskDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecurringTaskDto>> Toggle(Guid id, [FromBody] ToggleRecurringTaskRequest request, CancellationToken ct) =>
        Ok(await service.ToggleAsync(
            id,
            request.IsEnabled,
            User.GetRequiredUserId(),
            HttpContext.TraceIdentifier,
            ct));

    [HttpPost("{id:guid}/trigger")]
    [RequirePermission(JobsModule.RecurringManage)]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Trigger(Guid id, CancellationToken ct)
    {
        await service.TriggerAsync(
            id,
            User.GetRequiredUserId(),
            HttpContext.TraceIdentifier,
            ct);
        return Accepted();
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission(JobsModule.RecurringManage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await service.DeleteAsync(
            id,
            User.GetRequiredUserId(),
            HttpContext.TraceIdentifier,
            ct);
        return NoContent();
    }
}
