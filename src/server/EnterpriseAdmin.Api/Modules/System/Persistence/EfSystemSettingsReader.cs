using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Persistence;

/// <summary>
/// Reads registered settings and resolves their defaults for application use cases.
/// Query helpers live here rather than in the pure setting validation/catalog model.
/// </summary>
public sealed class EfSystemSettingsReader(AppDbContext db, SystemSettingValidator settings) : ISystemSettingsReader
{
    public string GetDefaultValue(string key, string fallback) =>
        settings.Definitions.TryGetValue(key, out var definition) ? definition.DefaultValue : fallback;

    public async Task<string> GetValueAsync(string key, CancellationToken ct)
    {
        var saved = await db.SystemSettings
            .AsNoTracking()
            .Where(setting => setting.Key == key)
            .Select(setting => setting.Value)
            .SingleOrDefaultAsync(ct);
        return settings.Definitions[key].Resolve(saved);
    }

    public async Task<string?> TryGetValueAsync(string key, CancellationToken ct)
    {
        if (!settings.Definitions.ContainsKey(key))
        {
            return null;
        }

        return await GetValueAsync(key, ct);
    }

    public async Task<SiteDefaultsDto> GetSiteDefaultsAsync(CancellationToken ct)
    {
        string[] keys =
        [
            SystemSettingValidator.SiteName,
            SystemSettingValidator.DefaultLocale,
            SystemSettingValidator.DefaultTimezone,
            SystemSettingValidator.DefaultDateFormat
        ];
        var saved = await LoadValuesAsync(keys, ct);

        return new SiteDefaultsDto(
            ResolveKey(saved, SystemSettingValidator.SiteName, "企业后台管理框架"),
            ResolveKey(saved, SystemSettingValidator.DefaultLocale, "zh-CN"),
            ResolveKey(saved, SystemSettingValidator.DefaultTimezone, "Asia/Shanghai"),
            ResolveKey(saved, SystemSettingValidator.DefaultDateFormat, "YYYY-MM-DD"));
    }

    public async Task<SiteDefaultsWithBrandDto> GetSiteDefaultsWithBrandAsync(CancellationToken ct)
    {
        string[] keys =
        [
            SystemSettingValidator.SiteName,
            SystemSettingValidator.BrandPrimaryColor,
            SystemSettingValidator.DefaultLocale,
            SystemSettingValidator.DefaultTimezone,
            SystemSettingValidator.DefaultDateFormat
        ];
        var saved = await LoadValuesAsync(keys, ct);

        var defaults = new SiteDefaultsDto(
            ResolveKey(saved, SystemSettingValidator.SiteName, "企业后台管理框架"),
            ResolveKey(saved, SystemSettingValidator.DefaultLocale, "zh-CN"),
            ResolveKey(saved, SystemSettingValidator.DefaultTimezone, "Asia/Shanghai"),
            ResolveKey(saved, SystemSettingValidator.DefaultDateFormat, "YYYY-MM-DD"));
        var brandPrimaryColor = ResolveKey(
            saved,
            SystemSettingValidator.BrandPrimaryColor,
            SystemSettingValidator.DefaultBrandPrimaryColor);
        return new SiteDefaultsWithBrandDto(defaults, brandPrimaryColor);
    }

    private Task<Dictionary<string, string>> LoadValuesAsync(string[] keys, CancellationToken ct) =>
        db.SystemSettings
            .AsNoTracking()
            .Where(setting => keys.Contains(setting.Key))
            .ToDictionaryAsync(setting => setting.Key, setting => setting.Value, StringComparer.Ordinal, ct);

    private string ResolveKey(IReadOnlyDictionary<string, string> saved, string key, string fallback) =>
        settings.Definitions.TryGetValue(key, out var definition)
            ? definition.Resolve(saved.GetValueOrDefault(key))
            : fallback;
}
