using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Domain;

public sealed record SiteDefaultsDto(
    string SiteName,
    string DefaultLocale,
    string DefaultTimezone,
    string DefaultDateFormat);

public sealed record SettingDefinition(
    string Key, string DefaultValue, string ValueType, string Description,
    Func<string, string?> Normalize, string ValidationMessage)
{
    public string Resolve(string? saved) => saved is null ? DefaultValue : Normalize(saved.Trim()) ?? DefaultValue;
}

// Modules register only non-sensitive parameters. The same rules govern reads and writes.
public sealed class SystemSettingValidator(IEnumerable<SettingDefinition> definitions)
{
    public const string SiteName = "SiteName";
    public const string DefaultLocale = "DefaultLocale";
    public const string DefaultTimezone = "DefaultTimezone";
    public const string DefaultDateFormat = "DefaultDateFormat";

    public static readonly IReadOnlySet<string> SupportedLocales =
        new HashSet<string>(["zh-CN", "en-US"], StringComparer.Ordinal);

    public static readonly IReadOnlySet<string> SupportedDateFormats =
        new HashSet<string>(["YYYY-MM-DD", "YYYY/MM/DD", "MM/DD/YYYY"], StringComparer.Ordinal);

    /// <summary>
    /// Accepts only valid IANA timezone identifiers (e.g. "Asia/Shanghai", "UTC") so browser Intl.DateTimeFormat
    /// never crashes on platform-specific Windows timezone IDs such as "China Standard Time".
    /// </summary>
    public static bool TryNormalizeIanaTimezone(string? raw, out string iana)
    {
        iana = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length is < 2 or > 64)
        {
            return false;
        }

        var isIana = string.Equals(trimmed, "UTC", StringComparison.Ordinal)
            || TimeZoneInfo.TryConvertIanaIdToWindowsId(trimmed, out _);
        if (!isIana || !TimeZoneInfo.TryFindSystemTimeZoneById(trimmed, out _))
        {
            return false;
        }

        iana = trimmed;
        return true;
    }

    public IReadOnlyDictionary<string, SettingDefinition> Definitions { get; } = definitions
        .ToDictionary(definition => definition.Key, StringComparer.Ordinal);

    public string Validate(string key, string value)
    {
        if (!Definitions.TryGetValue(key, out var definition))
        {
            throw ApiException.BadRequest("SETTING_KEY_NOT_ALLOWED", $"不允许修改或未注册的系统参数：{key}");
        }

        return definition.Normalize(value?.Trim() ?? string.Empty)
            ?? throw ApiException.BadRequest("VALIDATION_ERROR", definition.ValidationMessage);
    }

    public async Task<string> GetValueAsync(AppDbContext db, string key, CancellationToken ct)
    {
        var saved = await db.SystemSettings.AsNoTracking()
            .Where(s => s.Key == key).Select(s => s.Value).SingleOrDefaultAsync(ct);
        return Definitions[key].Resolve(saved);
    }

    public async Task<SiteDefaultsDto> GetSiteDefaultsAsync(AppDbContext db, CancellationToken ct)
    {
        string[] keys = [SiteName, DefaultLocale, DefaultTimezone, DefaultDateFormat];
        var saved = await db.SystemSettings.AsNoTracking()
            .Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, StringComparer.Ordinal, ct);

        string ResolveKey(string key, string fallback) =>
            Definitions.TryGetValue(key, out var def)
                ? def.Resolve(saved.GetValueOrDefault(key))
                : fallback;

        return new SiteDefaultsDto(
            ResolveKey(SiteName, "企业后台管理框架"),
            ResolveKey(DefaultLocale, "zh-CN"),
            ResolveKey(DefaultTimezone, "Asia/Shanghai"),
            ResolveKey(DefaultDateFormat, "YYYY-MM-DD"));
    }
}
