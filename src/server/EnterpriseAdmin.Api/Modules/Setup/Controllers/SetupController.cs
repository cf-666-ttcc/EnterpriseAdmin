using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Modules.Setup.Dtos;
using EnterpriseAdmin.Api.Modules.Setup.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EnterpriseAdmin.Api.Modules.Setup.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/setup")]
[AllowAnonymous]
[ModuleOwner("system")]
public sealed class SetupController(SetupWizardService setupService) : ControllerBase
{
    [HttpGet("status")]
    public async Task<ActionResult<SetupStatusDto>> GetStatus(CancellationToken ct) =>
        Ok(await setupService.GetStatusAsync(ct));

    [HttpGet("preflight")]
    [EnableRateLimiting("setup")]
    public async Task<ActionResult<SetupPreflightDto>> Preflight(CancellationToken ct)
    {
        var token = Request.Headers[SetupWizardService.SetupTokenHeaderName].FirstOrDefault();
        return Ok(await setupService.PreflightAsync(token, ct));
    }

    [HttpPost("complete")]
    [EnableRateLimiting("setup")]
    public async Task<ActionResult<CompleteSetupResultDto>> Complete(
        [FromBody] CompleteSetupRequest request,
        CancellationToken ct)
    {
        var token = Request.Headers[SetupWizardService.SetupTokenHeaderName].FirstOrDefault();
        var result = await setupService.CompleteAsync(request, token, HttpContext.TraceIdentifier, ct);
        return Created("/api/v1/setup/status", result);
    }
}
