using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Monitoring.Dtos;
using EnterpriseAdmin.Api.Modules.Monitoring.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Monitoring.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/operations")]
[Authorize]
[ModuleOwner(MonitoringModule.ModuleKey)]
public sealed class MonitoringController(MonitoringQueryAndAlertService service) : ControllerBase
{
    [HttpGet("overview")]
    [RequirePermission(MonitoringModule.Read)]
    [ProducesResponseType(typeof(OperationalOverviewDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OperationalOverviewDto>> Overview(CancellationToken ct) =>
        Ok(await service.GetOverviewAsync(ct));

    [HttpPost("monitoring/sample")]
    [RequirePermission(MonitoringModule.Read, MonitoringModule.AlertsManage)]
    [ProducesResponseType(typeof(OperationalOverviewDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OperationalOverviewDto>> SampleNow(CancellationToken ct) =>
        Ok(await service.TriggerSampleAndGetOverviewAsync(HttpContext.TraceIdentifier, ct));
}
