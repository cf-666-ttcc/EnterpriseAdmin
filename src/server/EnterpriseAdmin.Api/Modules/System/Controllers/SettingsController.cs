using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Controllers;

public sealed record SystemSettingDto(string Key, string Value, string ValueType, string Description, DateTime? UpdatedAtUtc);
public sealed record UpdateSettingsRequest(IDictionary<string, string>? Settings);

[ApiController]
[Route("api/v1/settings")]
[Authorize]
public sealed class SettingsController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;

    public SettingsController(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<SystemSettingDto>>> GetAll(CancellationToken ct)
    {
        var saved = await _dbContext.SystemSettings.AsNoTracking().ToDictionaryAsync(s => s.Key, ct);
        return Ok(BuildDtos(saved));
    }

    [HttpPatch]
    public async Task<ActionResult<IReadOnlyList<SystemSettingDto>>> Update([FromBody] UpdateSettingsRequest? request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.SettingsManage, ct);

        if (request?.Settings is null || request.Settings.Count == 0)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "至少需要提供一个要更新的系统参数");
        }

        // Batch-load all existing settings in 1 query (eliminates N+1 queries)
        var existingByKey = await _dbContext.SystemSettings.ToDictionaryAsync(s => s.Key, ct);
        var utcNow = DateTime.UtcNow;

        foreach (var (key, rawValue) in request.Settings)
        {
            var validated = SystemSettingValidator.Validate(key, rawValue);
            if (!existingByKey.TryGetValue(key, out var existing))
            {
                existing = new SystemSetting
                {
                    Key = key,
                    Value = validated,
                    Description = SystemSettingValidator.Definitions[key].Description,
                    UpdatedAtUtc = utcNow,
                    UpdatedById = userId
                };
                _dbContext.SystemSettings.Add(existing);
                existingByKey[key] = existing;
            }
            else
            {
                existing.Value = validated;
                existing.UpdatedAtUtc = utcNow;
                existing.UpdatedById = userId;
            }
        }

        var keysSummary = string.Join(",", request.Settings.Keys.OrderBy(k => k, StringComparer.Ordinal));
        _auditWriter.Stage(userId, actor.DisplayName, "settings.update", "SystemSetting", keysSummary, "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["settingKey"] = keysSummary });
        await _dbContext.SaveChangesAsync(ct);

        return Ok(BuildDtos(existingByKey));
    }

    private static List<SystemSettingDto> BuildDtos(IReadOnlyDictionary<string, SystemSetting> saved) =>
        SystemSettingValidator.Definitions.Select(kv =>
        {
            var def = kv.Value;
            if (saved.TryGetValue(kv.Key, out var entity))
            {
                return new SystemSettingDto(kv.Key, entity.Value, def.ValueType, def.Description, entity.UpdatedAtUtc);
            }
            return new SystemSettingDto(kv.Key, def.DefaultValue, def.ValueType, def.Description, null);
        }).ToList();
}
