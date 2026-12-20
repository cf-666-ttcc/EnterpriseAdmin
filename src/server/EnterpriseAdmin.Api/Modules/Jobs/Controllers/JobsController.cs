using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Jobs.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/jobs")]
[Authorize]
[ModuleOwner("jobs")]
public sealed class JobsController(JobsApplicationService jobs) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PagedResult<BackgroundJobDto>>> List(
        [FromQuery] JobListFilters filters,
        CancellationToken ct) =>
        Ok(await jobs.ListAsync(User.GetRequiredUserId(), filters, ct));

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<BackgroundJobDto>> GetById(Guid id, CancellationToken ct) =>
        Ok(await jobs.GetByIdAsync(User.GetRequiredUserId(), id, ct));

    [HttpGet("{id:guid}/result")]
    public async Task<IActionResult> DownloadResult(Guid id, CancellationToken ct)
    {
        var result = await jobs.OpenResultAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        Response.Headers.CacheControl = "no-store, private";
        return File(result.Stream, result.ContentType, result.FileName);
    }

    [HttpPost("{id:guid}/retry")]
    [ProducesResponseType<EnqueuedJobResponse>(StatusCodes.Status202Accepted)]
    public async Task<ActionResult<EnqueuedJobResponse>> Retry(Guid id, CancellationToken ct)
    {
        var jobId = await jobs.RetryAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        var response = EnqueuedJobResponse.For(jobId);
        return Accepted(response.StatusUrl, response);
    }
}
