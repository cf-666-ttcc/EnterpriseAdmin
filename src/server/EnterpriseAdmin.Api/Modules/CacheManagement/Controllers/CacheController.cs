using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.CacheManagement.Dtos;
using EnterpriseAdmin.Api.Modules.CacheManagement.Services;
using EnterpriseAdmin.Api.Modules.System;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EnterpriseAdmin.Api.Modules.CacheManagement.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/cache")]
[Authorize]
[ModuleOwner("system")]
[EnableRateLimiting("api")]
public sealed class CacheController(CacheManagementService service) : ControllerBase
{
    [HttpGet("overview")]
    [RequirePermission(SystemModule.CacheRead)]
    public async Task<ActionResult<CacheOverviewDto>> GetOverview(CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store, private";
        return Ok(await service.GetOverviewAsync(User.GetRequiredUserId(), ct));
    }

    [HttpGet("regions/{regionKey}/preview")]
    [RequirePermission(SystemModule.CacheRead)]
    public async Task<ActionResult<CacheRegionPreviewDto>> PreviewRegion(string regionKey, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store, private";
        return Ok(await service.PreviewRegionAsync(new CacheRegionCommand(User.GetRequiredUserId(), regionKey), ct));
    }

    [HttpPost("regions/{regionKey}/evict")]
    [RequirePermission(SystemModule.CacheManage)]
    public async Task<ActionResult<CacheOperationResultDto>> EvictRegion(string regionKey, CancellationToken ct) =>
        Ok(await service.EvictRegionAsync(
            new CacheRegionCommand(User.GetRequiredUserId(), regionKey, HttpContext.TraceIdentifier), ct));

    [HttpPost("regions/{regionKey}/evict-target")]
    [RequirePermission(SystemModule.CacheManage)]
    public async Task<ActionResult<CacheOperationResultDto>> EvictTarget(
        string regionKey,
        [FromBody] EvictCacheTargetRequest request,
        CancellationToken ct) =>
        Ok(await service.EvictTargetAsync(
            new EvictCacheTargetCommand(User.GetRequiredUserId(), regionKey, request, HttpContext.TraceIdentifier), ct));

    [HttpPost("regions/{regionKey}/warmup")]
    [RequirePermission(SystemModule.CacheManage)]
    public async Task<ActionResult<CacheOperationResultDto>> WarmupRegion(string regionKey, CancellationToken ct) =>
        Ok(await service.WarmupRegionAsync(
            new CacheRegionCommand(User.GetRequiredUserId(), regionKey, HttpContext.TraceIdentifier), ct));

    [HttpPost("evict-all")]
    [RequirePermission(SystemModule.CacheManage)]
    public async Task<ActionResult<CacheOperationResultDto>> EvictAll(CancellationToken ct) =>
        Ok(await service.EvictAllAsync(new CacheOperationCommand(User.GetRequiredUserId(), HttpContext.TraceIdentifier), ct));

    [HttpPost("warmup-all")]
    [RequirePermission(SystemModule.CacheManage)]
    public async Task<ActionResult<CacheOperationResultDto>> WarmupAll(CancellationToken ct) =>
        Ok(await service.WarmupAllAsync(new CacheOperationCommand(User.GetRequiredUserId(), HttpContext.TraceIdentifier), ct));
}
