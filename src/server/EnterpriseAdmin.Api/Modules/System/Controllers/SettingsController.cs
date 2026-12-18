using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using EnterpriseAdmin.Api.Modules.System.Entities;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Controllers;

public sealed record SystemSettingDto(string Key, string Value, string ValueType, string Description, DateTime? UpdatedAtUtc, string? RowVersion);
public sealed record UpdateSettingsRequest(IDictionary<string, string>? Settings, IDictionary<string, string?>? RowVersions = null);

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/settings")]
[Authorize]
[ModuleOwner("system")]
public sealed class SettingsController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly SystemSettingValidator _settings;
    private readonly SystemSettingsService _settingsService;
    private readonly TimeProvider _timeProvider;

    public SettingsController(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        SystemSettingValidator settings,
        SystemSettingsService settingsService,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _settings = settings;
        _settingsService = settingsService;
        _timeProvider = timeProvider ?? TimeProvider.System;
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
    public async Task<ActionResult<IReadOnlyList<SystemSettingDto>>> GetAll(CancellationToken ct)
    {
        var saved = await _dbContext.SystemSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, ct);
        return Ok(BuildDtos(saved));
    }

    [HttpGet("defaults")]
    public async Task<ActionResult<SiteDefaultsDto>> GetDefaults(CancellationToken ct) =>
        Ok(await _settings.GetSiteDefaultsAsync(_dbContext, ct));

    [HttpGet("client-ip")]
    [RequirePermission(SystemModule.SettingsManage)]
    public async Task<ActionResult<ClientIpInfoDto>> GetClientIp(CancellationToken ct)
    {
        await _authScope.RequirePermissionWithContextAsync(User.GetRequiredUserId(), SystemModule.SettingsManage, ct);
        return Ok(new ClientIpInfoDto(ClientNetworkHelper.GetClientIp(HttpContext)));
    }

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
        Ok(await _settingsService.PatchGroupAsync(User.GetRequiredUserId(), group, request, HttpContext.TraceIdentifier, ct));

    [HttpGet("history")]
    [RequirePermission(SystemModule.SettingsManage)]
    public async Task<ActionResult<PagedResult<SettingRevisionDto>>> GetHistory(
        [FromQuery] string? group,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken ct) =>
        Ok(await _settingsService.GetHistoryAsync(User.GetRequiredUserId(), group, page, pageSize, ct));

    [HttpPost("revisions/{id:guid}/restore")]
    [RequirePermission(SystemModule.SettingsManage)]
    public async Task<ActionResult<SettingGroupDto>> RestoreRevision(
        Guid id,
        [FromBody] RestoreSettingRevisionRequest? request,
        CancellationToken ct) =>
        Ok(await _settingsService.RestoreRevisionAsync(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier, ct));

    [HttpPatch]
    [RequirePermission(SystemModule.SettingsManage)]
    public async Task<ActionResult<IReadOnlyList<SystemSettingDto>>> Update([FromBody] UpdateSettingsRequest? request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(userId, SystemModule.SettingsManage, ct);

        if (request?.Settings is null || request.Settings.Count == 0)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "至少需要提供一个要更新的系统参数");
        }

        // Batch-load all existing settings in 1 query (eliminates N+1 queries)
        var existingByKey = await _dbContext.SystemSettings.ToDictionaryAsync(s => s.Key, ct);
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        foreach (var (key, rawValue) in request.Settings)
        {
            var validated = _settings.Validate(key, rawValue);
            if (string.Equals(key, SystemSettingValidator.AdminIpAllowlist, StringComparison.Ordinal))
            {
                _settingsService.EnsureClientNotLockedOutByAllowlist(validated);
            }
            existingByKey.TryGetValue(key, out var existing);
            string? expected = null;
            var supplied = request.RowVersions?.TryGetValue(key, out expected) == true;
            if (existing is null)
            {
                if (expected is not null)
                    throw ApiException.Conflict("SETTING_VERSION_CONFLICT", "系统参数已变更，请刷新后重试");

                existing = new SystemSetting
                {
                    Key = key,
                    Value = validated,
                    Description = _settings.Definitions[key].Description,
                    UpdatedAtUtc = utcNow,
                    UpdatedById = userId
                };
                _dbContext.SystemSettings.Add(existing);
                existingByKey[key] = existing;
            }
            else
            {
                if (!supplied)
                    throw ApiException.BadRequest("VALIDATION_ERROR", "更新已有系统参数必须提供版本号",
                        new Dictionary<string, string[]> { [$"rowVersions.{key}"] = ["缺少版本号"] });

                // A null snapshot means the caller saw the default before someone else created this row.
                existing.CheckVersion(expected);
                existing.Value = validated;
                existing.UpdatedAtUtc = utcNow;
                existing.UpdatedById = userId;
            }
        }

        var keysSummary = string.Join(",", request.Settings.Keys.OrderBy(k => k, StringComparer.Ordinal));
        _auditWriter.Stage(userId, actor.DisplayName, "settings.update", "SystemSetting", keysSummary, "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["settingKey"] = keysSummary });
        await _dbContext.SaveChangesAsync(ct);
        await _settingsService.InvalidatePublicBrandCacheAsync(ct);

        return Ok(BuildDtos(existingByKey));
    }

    private List<SystemSettingDto> BuildDtos(Dictionary<string, SystemSetting> saved) =>
        _settings.Definitions.Values.Select(def =>
        {
            saved.TryGetValue(def.Key, out var entity);
            return new SystemSettingDto(def.Key, def.Resolve(entity?.Value), def.ValueType, def.Description, entity?.UpdatedAtUtc, entity?.RowVersion.ToString());
        }).ToList();
}
