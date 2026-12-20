using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Audit.Application;
using EnterpriseAdmin.Api.Modules.Audit.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Audit.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
[Authorize]
[ModuleOwner("audit")]
public sealed class LoginLogsController(LoginLogQueries queries) : ControllerBase
{
    [HttpGet("login-logs")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<EnterpriseAdmin.Api.Common.Models.PagedResult<LoginLogDto>>> List(
        [FromQuery] LoginLogFilters filters,
        CancellationToken ct) =>
        Ok(await queries.ListAsync(User.GetRequiredUserId(), filters, ct));

    [HttpGet("login-logs/summary")]
    [RequirePermission(AuditModule.Read)]
    public async Task<ActionResult<LoginLogSummaryDto>> GetSummary(CancellationToken ct) =>
        Ok(await queries.GetSummaryAsync(User.GetRequiredUserId(), ct));

    [HttpGet("me/login-logs")]
    public async Task<ActionResult<EnterpriseAdmin.Api.Common.Models.PagedResult<LoginLogDto>>> ListMine(
        [FromQuery] LoginLogPageFilters filters,
        CancellationToken ct) =>
        Ok(await queries.ListMineAsync(User.GetRequiredUserId(), filters, ct));
}
