using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Expenses.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/dashboard")]
[Authorize]
[ModuleOwner("expenses")]
public sealed class DashboardController : ControllerBase
{
    private readonly DashboardQuery _dashboard;

    public DashboardController(DashboardQuery dashboard)
    {
        _dashboard = dashboard;
    }

    [HttpGet("summary")]
    public async Task<ActionResult<DashboardSummaryDto>> GetSummary(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _dashboard.GetDashboardSummaryAsync(userId, ct));
    }
}
