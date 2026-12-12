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

public sealed record SystemSettingDto(string Key, string Value, string ValueType, string Description, DateTime UpdatedAtUtc);
public sealed record UpdateSettingsRequest(IDictionary<string, string> Settings);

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
        var result = SystemSettingValidator.Definitions.Select(kv =>
        {
            var valueType = kv.Key == "ExportRetentionDays" ? "integer" : "string";
            if (saved.TryGetValue(kv.Key, out var entity))
            {
                return new SystemSettingDto(kv.Key, entity.Value, valueType, kv.Value.Description, entity.UpdatedAtUtc);
            }
            return new SystemSettingDto(kv.Key, kv.Value.DefaultValue, valueType, kv.Value.Description, DateTime.MinValue);
        }).ToList();

        return Ok(result);
    }

    [HttpPatch]
    public async Task<ActionResult<IReadOnlyList<SystemSettingDto>>> Update([FromBody] UpdateSettingsRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, PermissionCatalog.SettingsManage, ct);
        var actor = await _authScope.GetCurrentUserContextAsync(userId, ct);

        var utcNow = DateTime.UtcNow;
        foreach (var (key, rawValue) in request.Settings)
        {
            var validated = SystemSettingValidator.Validate(key, rawValue);
            var existing = await _dbContext.SystemSettings.FirstOrDefaultAsync(s => s.Key == key, ct);
            if (existing is null)
            {
                _dbContext.SystemSettings.Add(new SystemSetting
                {
                    Key = key,
                    Value = validated,
                    Description = SystemSettingValidator.Definitions[key].Description,
                    UpdatedAtUtc = utcNow,
                    UpdatedById = userId
                });
            }
            else
            {
                existing.Value = validated;
                existing.UpdatedAtUtc = utcNow;
                existing.UpdatedById = userId;
            }
        }

        _auditWriter.Stage(userId, actor.DisplayName, "settings.update", "SystemSetting", string.Join(",", request.Settings.Keys), "Success", HttpContext.TraceIdentifier);
        await _dbContext.SaveChangesAsync(ct);

        return await GetAll(ct);
    }
}
