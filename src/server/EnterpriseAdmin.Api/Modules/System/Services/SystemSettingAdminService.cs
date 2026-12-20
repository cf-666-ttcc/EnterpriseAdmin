using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Services;

public sealed class SystemSettingAdminService(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    IAuditWriter auditWriter,
    SystemSettingValidator settings,
    SystemSettingsService publicSettings,
    TimeProvider clock,
    ISystemSettingsReader settingsReader)
{
    public async Task<IReadOnlyList<SystemSettingDto>> GetAllAsync(CancellationToken ct)
    {
        var saved = await db.SystemSettings
            .AsNoTracking()
            .ToDictionaryAsync(setting => setting.Key, ct);
        return BuildDtos(saved);
    }

    public Task<SiteDefaultsDto> GetSiteDefaultsAsync(CancellationToken ct) =>
        settingsReader.GetSiteDefaultsAsync(ct);

    public async Task<IReadOnlyList<SystemSettingDto>> UpdateAsync(
        UpdateSettingsCommand command,
        CancellationToken ct)
    {
        var userId = command.UserId;
        var request = command.Request;
        var traceId = command.TraceId;
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.SettingsManage), ct);
        if (request?.Settings is null || request.Settings.Count == 0)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "至少需要提供一个要更新的系统参数");
        }

        // Batch-load existing rows so validation and version checks do not cause N+1 queries.
        var existingByKey = await db.SystemSettings.ToDictionaryAsync(setting => setting.Key, ct);
        var utcNow = clock.GetUtcNow().UtcDateTime;

        foreach (var (key, rawValue) in request.Settings)
        {
            var validated = settings.Validate(key, rawValue);
            if (string.Equals(key, SystemSettingValidator.AdminIpAllowlist, StringComparison.Ordinal))
            {
                publicSettings.EnsureClientNotLockedOutByAllowlist(validated);
            }

            existingByKey.TryGetValue(key, out var existing);
            string? expected = null;
            var supplied = request.RowVersions?.TryGetValue(key, out expected) == true;
            if (existing is null)
            {
                if (expected is not null)
                {
                    throw ApiException.Conflict("SETTING_VERSION_CONFLICT", "系统参数已变更，请刷新后重试");
                }

                existing = new SystemSetting
                {
                    Key = key,
                    Value = validated,
                    Description = settings.Definitions[key].Description,
                    UpdatedAtUtc = utcNow,
                    UpdatedById = userId
                };
                db.SystemSettings.Add(existing);
                existingByKey[key] = existing;
            }
            else
            {
                if (!supplied)
                {
                    throw ApiException.BadRequest("VALIDATION_ERROR", "更新已有系统参数必须提供版本号",
                        new Dictionary<string, string[]> { [$"rowVersions.{key}"] = ["缺少版本号"] });
                }

                // A null snapshot means the caller saw the default before someone else created this row.
                existing.CheckVersion(expected);
                existing.Value = validated;
                existing.UpdatedAtUtc = utcNow;
                existing.UpdatedById = userId;
            }
        }

        var keysSummary = string.Join(",", request.Settings.Keys.OrderBy(key => key, StringComparer.Ordinal));
        auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                userId,
                actor.DisplayName,
                "settings.update",
                "SystemSetting",
                keysSummary,
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["settingKey"] = keysSummary
                }
            )
        );
        await db.SaveChangesAsync(ct);
        await publicSettings.InvalidatePublicBrandCacheAsync(ct);

        return BuildDtos(existingByKey);
    }

    private List<SystemSettingDto> BuildDtos(Dictionary<string, SystemSetting> saved) =>
        settings.Definitions.Values.Select(definition =>
        {
            saved.TryGetValue(definition.Key, out var entity);
            return new SystemSettingDto(
                definition.Key,
                definition.Resolve(entity?.Value),
                definition.ValueType,
                definition.Description,
                entity?.UpdatedAtUtc,
                entity?.RowVersion.ToString());
        }).ToList();
}
