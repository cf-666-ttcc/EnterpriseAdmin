using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Expenses.Controllers;

[ApiController]
[Route("api/v1/dashboard")]
[Authorize]
public sealed class DashboardController : ControllerBase
{
    private readonly IExpenseService _expenseService;

    public DashboardController(IExpenseService expenseService)
    {
        _expenseService = expenseService;
    }

    [HttpGet("summary")]
    public async Task<ActionResult<DashboardSummaryDto>> GetSummary(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.GetDashboardSummaryAsync(userId, ct));
    }
}
