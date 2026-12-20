using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.System.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/settings")]
[Authorize]
[ModuleOwner("system")]
public sealed class SettingsController : ControllerBase
{
    private readonly SystemSettingAdminService _settingAdminService;
    private readonly SystemSettingsService _settingsService;

    public SettingsController(SystemSettingAdminService settingAdminService, SystemSettingsService settingsService)
    {
        _settingAdminService = settingAdminService;
        _settingsService = settingsService;
    }

    [HttpGet("public")]
    [AllowAnonymous]
    public async Task<ActionResult<PublicBrandDto>> GetPublicBrand(CancellationToken ct) =>
        Ok(await _settingsService.GetPublicBrandAsync(ct));

    [HttpGet("brand-logo")]
    [AllowAnonymous]
    public async Task<IActionResult> GetBrandLogo([FromQuery] string? v = null, CancellationToken ct = default)
    {
        _ = v; // Cache-busting query token only; never accepts arbitrary file IDs.
        var (stream, contentType) = await _settingsService.OpenPublishedBrandLogoAsync(ct);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers.CacheControl = "public, max-age=60, must-revalidate";
        return File(stream, contentType);
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SystemSettingDto>>> GetAll(CancellationToken ct) =>
        Ok(await _settingAdminService.GetAllAsync(ct));

    [HttpGet("defaults")]
    public async Task<ActionResult<SiteDefaultsDto>> GetDefaults(CancellationToken ct) =>
        Ok(await _settingAdminService.GetSiteDefaultsAsync(ct));

    [HttpGet("client-ip")]
    [RequirePermission(SystemModule.SettingsManage)]
    public ActionResult<ClientIpInfoDto> GetClientIp() =>
        Ok(new ClientIpInfoDto(ClientNetworkHelper.GetClientIp(HttpContext)));

    [HttpGet("groups")]
    [RequirePermission(SystemModule.SettingsManage)]
    public async Task<ActionResult<IReadOnlyList<SettingGroupDto>>> GetGroups(CancellationToken ct) =>
        Ok(await _settingsService.GetGroupsAsync(User.GetRequiredUserId(), ct));

    [HttpPatch("groups/{group}")]
    [RequirePermission(SystemModule.SettingsManage)]
    public async Task<ActionResult<SettingGroupDto>> PatchGroup(
        string group,
        [FromBody] PatchSettingGroupRequest? request,
        CancellationToken ct) =>
        Ok(await _settingsService.PatchGroupAsync(new PatchSettingGroupCommand(
            User.GetRequiredUserId(), group, request, HttpContext.TraceIdentifier), ct));

    [HttpGet("history")]
    [RequirePermission(SystemModule.SettingsManage)]
    public async Task<ActionResult<PagedResult<SettingRevisionDto>>> GetHistory(
        [FromQuery] SettingHistoryFilters filters,
        CancellationToken ct) =>
        Ok(await _settingsService.GetHistoryAsync(new SettingHistoryCommand(
            User.GetRequiredUserId(), filters.Group, filters.Page, filters.PageSize), ct));

    [HttpPost("revisions/{id:guid}/restore")]
    [RequirePermission(SystemModule.SettingsManage)]
    public async Task<ActionResult<SettingGroupDto>> RestoreRevision(
        Guid id,
        [FromBody] RestoreSettingRevisionRequest? request,
        CancellationToken ct) =>
        Ok(await _settingsService.RestoreRevisionAsync(new RestoreSettingRevisionCommand(
            User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier), ct));

    [HttpPatch]
    [RequirePermission(SystemModule.SettingsManage)]
    public async Task<ActionResult<IReadOnlyList<SystemSettingDto>>> Update([FromBody] UpdateSettingsRequest? request, CancellationToken ct) =>
        Ok(await _settingAdminService.UpdateAsync(new UpdateSettingsCommand(
            User.GetRequiredUserId(), request, HttpContext.TraceIdentifier), ct));
}
