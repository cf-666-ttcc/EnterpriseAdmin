using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Monitoring.Dtos;
using EnterpriseAdmin.Api.Modules.Monitoring.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Monitoring.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
[Authorize]
[ModuleOwner(MonitoringModule.ModuleKey)]
public sealed class AlertsController(MonitoringQueryAndAlertService service) : ControllerBase
{
    [HttpGet("alerts")]
    [RequirePermission(MonitoringModule.Read, MonitoringModule.AlertsHandle, MonitoringModule.AlertsManage)]
    [ProducesResponseType(typeof(PagedResult<AlertIncidentDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<AlertIncidentDto>>> ListAlerts(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? status,
        [FromQuery] string? severity,
        [FromQuery] string? ruleKey,
        [FromQuery] string? scope,
        [FromQuery] string? keyword,
        CancellationToken ct) =>
        Ok(await service.ListAlertsAsync(page, pageSize, status, severity, ruleKey, scope, keyword, ct));

    [HttpGet("alerts/{id:guid}")]
    [RequirePermission(MonitoringModule.Read, MonitoringModule.AlertsHandle, MonitoringModule.AlertsManage)]
    [ProducesResponseType(typeof(AlertIncidentDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AlertIncidentDetailDto>> GetAlert(Guid id, CancellationToken ct) =>
        Ok(await service.GetAlertDetailAsync(id, ct));

    [HttpPost("alerts/{id:guid}/acknowledge")]
    [RequirePermission(MonitoringModule.AlertsHandle)]
    [ProducesResponseType(typeof(AlertIncidentDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AlertIncidentDetailDto>> AcknowledgeAlert(
        Guid id,
        [FromBody] AcknowledgeAlertRequest request,
        CancellationToken ct) =>
        Ok(await service.AcknowledgeAlertAsync(
            id,
            request,
            User.GetRequiredUserId(),
            HttpContext.TraceIdentifier,
            ct));

    [HttpGet("alert-rules")]
    [RequirePermission(MonitoringModule.Read, MonitoringModule.AlertsHandle, MonitoringModule.AlertsManage)]
    [ProducesResponseType(typeof(IReadOnlyList<AlertRuleDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<AlertRuleDto>>> ListRules(CancellationToken ct) =>
        Ok(await service.ListRulesAsync(ct));

    [HttpPatch("alert-rules/{id:guid}")]
    [RequirePermission(MonitoringModule.AlertsManage)]
    [ProducesResponseType(typeof(AlertRuleDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AlertRuleDto>> UpdateRule(
        Guid id,
        [FromBody] UpdateAlertRuleRequest request,
        CancellationToken ct) =>
        Ok(await service.UpdateRuleAsync(
            id,
            request,
            User.GetRequiredUserId(),
            HttpContext.TraceIdentifier,
            ct));
}
