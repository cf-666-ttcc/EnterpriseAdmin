using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Jobs.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/files")]
[Authorize]
[ModuleOwner("files")]
public sealed class FilesController(FileCenterService fileCenter) : ControllerBase
{
    [HttpGet("purposes")]
    public ActionResult<FilePurposesResponseDto> GetPurposes() => Ok(fileCenter.GetPurposes());

    [HttpGet("stats")]
    [RequirePermission(JobsModule.FilesManage)]
    public async Task<ActionResult<FileStorageStatsDto>> GetStats(CancellationToken ct) =>
        Ok(await fileCenter.GetStatsAsync(User.GetRequiredUserId(), ct));

    [HttpGet]
    public async Task<ActionResult<PagedResult<FileListItemDto>>> ListMine(
        [FromQuery] FileListFilters filters,
        CancellationToken ct) =>
        Ok(await fileCenter.ListMineAsync(new FileListCommand(User.GetRequiredUserId(), filters), ct));

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        await fileCenter.DeleteMineAsync(
            new UserFileCommand(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier), ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/restore")]
    public async Task<ActionResult<FileListItemDto>> Restore(Guid id, CancellationToken ct) =>
        Ok(await fileCenter.RestoreMineAsync(
            new UserFileCommand(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier), ct));

    [HttpPost]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting("import")]
    [TypeFilter(typeof(UploadRequestSizeLimitFilter))]
    public async Task<ActionResult<StoredFileDto>> Upload(
        IFormFile file,
        CancellationToken ct,
        [FromQuery] string? purpose = null)
    {
        var userId = User.GetRequiredUserId();
        await using var stream = file.OpenReadStream();
        var uploaded = await fileCenter.UploadAsync(
            new FileUploadCommand(userId, file.FileName, file.Length, purpose, HttpContext.TraceIdentifier),
            stream,
            ct);
        return Created($"/api/v1/files/{uploaded.Id}/download", uploaded);
    }

    [HttpGet("{id:guid}/preview")]
    public async Task<IActionResult> Preview(Guid id, CancellationToken ct)
    {
        var content = await fileCenter.OpenPreviewAsync(new FileAccessQuery(User.GetRequiredUserId(), id), ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers.CacheControl = "private, no-cache";
        return File(content.Stream, content.ContentType);
    }

    [HttpGet("{id:guid}/download")]
    public async Task<IActionResult> Download(Guid id, CancellationToken ct)
    {
        var content = await fileCenter.OpenDownloadAsync(new FileAccessQuery(User.GetRequiredUserId(), id), ct);
        Response.Headers.CacheControl = "no-store, private";
        return File(content.Stream, content.ContentType, content.FileName);
    }
}

/// <summary>
/// Dynamically sets Kestrel's MaxRequestBodySize for file uploads using configured Limits:MaxUploadFileBytes
/// plus multipart framing headroom so exact-limit L-byte uploads succeed and runtime config overrides take effect.
/// </summary>
public sealed class UploadRequestSizeLimitFilter(IOptions<LimitsOptions> limitsOptions) : IResourceFilter, IOrderedFilter
{
    // Match ASP.NET Core RequestSizeLimitFilter order (runs before FormValueProvider / model binding)
    public int Order => 900;

    public void OnResourceExecuting(ResourceExecutingContext context)
    {
        var feature = context.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is not null && !feature.IsReadOnly)
        {
            feature.MaxRequestBodySize = limitsOptions.Value.EffectiveUploadRequestBodyLimitBytes;
        }
    }

    public void OnResourceExecuted(ResourceExecutedContext context)
    {
    }
}
