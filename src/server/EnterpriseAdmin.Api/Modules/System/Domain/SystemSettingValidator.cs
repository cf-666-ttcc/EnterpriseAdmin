using System.Text.RegularExpressions;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Domain;

public sealed record SiteDefaultsDto(
    string SiteName,
    string DefaultLocale,
    string DefaultTimezone,
    string DefaultDateFormat);

public sealed record PublicBrandDto(
    string SiteName,
    string PrimaryColor,
    string? LogoUrl,
    bool HasCustomLogo,
    string DefaultLocale,
    string DefaultTimezone,
    string DefaultDateFormat,
    bool MaintenanceModeEnabled = false,
    string MaintenanceMessage = SystemSettingValidator.DefaultMaintenanceMessage,
    bool SiteBannerEnabled = false,
    string SiteBannerMessage = "",
    string SiteBannerLevel = SystemSettingValidator.DefaultSiteBannerLevel);

public sealed record SettingDefinition(
    string Key,
    string DefaultValue,
    string ValueType,
    string Description,
    Func<string, string?> Normalize,
    string ValidationMessage,
    string Group = SystemSettingValidator.GroupGeneral,
    string? DisplayName = null,
    string? AllowedRange = null,
    string? EffectiveTiming = null,
    bool IsPublic = false,
    string? ModuleKey = null)
{
    public string Resolve(string? saved) => saved is null ? DefaultValue : Normalize(saved.Trim()) ?? DefaultValue;
}

// Modules register only non-sensitive parameters. The same rules govern reads and writes.
public sealed partial class SystemSettingValidator
{
    public const string GroupBrand = "brand";
    public const string GroupRegional = "regional";
    public const string GroupFiles = "files";
    public const string GroupMessaging = "messaging";
    public const string GroupMonitoring = "monitoring";
    public const string GroupMaintenance = "maintenance";
    public const string GroupSecurity = "security";
    public const string GroupLogging = "logging";
    public const string GroupRetention = "retention";
    public const string GroupGeneral = "general";

    public const string SiteName = "SiteName";
    public const string BrandPrimaryColor = "BrandPrimaryColor";
    public const string SiteLogoFileId = "SiteLogoFileId";
    public const string DefaultLocale = "DefaultLocale";
    public const string DefaultTimezone = "DefaultTimezone";
    public const string DefaultDateFormat = "DefaultDateFormat";
    public const string TempFileRetentionHours = "TempFileRetentionHours";
    public const string AnnouncementDefaultRequireAck = "AnnouncementDefaultRequireAck";
    public const string AnnouncementMaxPinned = "AnnouncementMaxPinned";

    // Maintenance & banner group
    public const string MaintenanceModeEnabled = "MaintenanceModeEnabled";
    public const string MaintenanceMessage = "MaintenanceMessage";
    public const string MaintenanceAllowIps = "MaintenanceAllowIps";
    public const string SiteBannerEnabled = "SiteBannerEnabled";
    public const string SiteBannerMessage = "SiteBannerMessage";
    public const string SiteBannerLevel = "SiteBannerLevel";

    // Security policy group
    public const string PasswordMinLength = "PasswordMinLength";
    public const string PasswordRequireDigit = "PasswordRequireDigit";
    public const string PasswordRequireLowercase = "PasswordRequireLowercase";
    public const string PasswordRequireUppercase = "PasswordRequireUppercase";
    public const string PasswordRequireNonAlphanumeric = "PasswordRequireNonAlphanumeric";
    public const string LockoutMaxFailedAttempts = "LockoutMaxFailedAttempts";
    public const string LockoutMinutes = "LockoutMinutes";
    public const string SessionIdleTimeoutMinutes = "SessionIdleTimeoutMinutes";
    public const string SessionAbsoluteTimeoutHours = "SessionAbsoluteTimeoutHours";
    public const string AdminIpAllowlist = "AdminIpAllowlist";

    // Logging collection group
    public const string RequestLogMode = "RequestLogMode";
    public const string SlowRequestThresholdMs = "SlowRequestThresholdMs";
    public const string DiffLogEnabled = "DiffLogEnabled";
    public const string ExceptionLogRecord4xx = "ExceptionLogRecord4xx";

    // Data retention group
    public const string RetentionCleanupEnabled = "RetentionCleanupEnabled";
    public const string AuditRetentionDays = "AuditRetentionDays";
    public const string LoginLogRetentionDays = "LoginLogRetentionDays";
    public const string ExceptionLogRetentionDays = "ExceptionLogRetentionDays";
    public const string DiffLogRetentionDays = "DiffLogRetentionDays";
    public const string RequestLogRetentionDays = "RequestLogRetentionDays";
    public const string MessageLogRetentionDays = "MessageLogRetentionDays";
    public const string EventLogRetentionDays = "EventLogRetentionDays";
    public const string FileLogRetentionDays = "FileLogRetentionDays";
    public const string RevokedSessionRetentionDays = "RevokedSessionRetentionDays";
    public const string ReadNotificationRetentionDays = "ReadNotificationRetentionDays";
    public const string JobExecutionRetentionDays = "JobExecutionRetentionDays";
    public const string MonitoringSampleRetentionDays = "MonitoringSampleRetentionDays";

    public const string DefaultRequestLogMode = "mutations_and_errors";
    public static readonly IReadOnlySet<string> SupportedRequestLogModes =
        new HashSet<string>(["off", "mutations_and_errors", "all"], StringComparer.OrdinalIgnoreCase);

    public const string DefaultMaintenanceMessage = "系统正在例行维护，请稍后再试。";
    public const string DefaultSiteBannerLevel = "info";

    public const string DefaultBrandPrimaryColor = "#1890ff";
    public const string BrandLogoPurpose = "brand-logo";
    public const string BrandLogoResourceType = "SiteBrand";
    public static readonly Guid BrandLogoResourceId = Guid.Parse("00000000-0000-0000-0000-000000000001");

    public static readonly IReadOnlyList<string> OrderedGroups =
        [GroupBrand, GroupRegional, GroupFiles, GroupMessaging, GroupMonitoring, GroupMaintenance, GroupSecurity, GroupLogging, GroupRetention];

    public static readonly IReadOnlyDictionary<string, string> GroupDisplayNames =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [GroupBrand] = "品牌与外观",
            [GroupRegional] = "区域与格式",
            [GroupFiles] = "文件与存储",
            [GroupMessaging] = "消息与公告",
            [GroupMonitoring] = "监控与告警",
            [GroupMaintenance] = "运维与横幅",
            [GroupSecurity] = "安全策略",
            [GroupLogging] = "日志采集策略",
            [GroupRetention] = "数据保留",
            [GroupGeneral] = "通用参数"
        };

    public static readonly IReadOnlySet<string> SupportedBannerLevels =
        new HashSet<string>(["info", "warning", "error"], StringComparer.OrdinalIgnoreCase);

    public static readonly IReadOnlySet<string> SupportedLocales =
        new HashSet<string>(["zh-CN", "en-US"], StringComparer.Ordinal);

    public static readonly IReadOnlySet<string> SupportedDateFormats =
        new HashSet<string>(["YYYY-MM-DD", "YYYY/MM/DD", "MM/DD/YYYY"], StringComparer.Ordinal);

    public SystemSettingValidator(IEnumerable<SettingDefinition> definitions)
    {
        var normalized = definitions.Select(NormalizeDefinitionMetadata).ToList();
        Definitions = normalized.ToDictionary(d => d.Key, StringComparer.Ordinal);
        Groups = normalized
            .GroupBy(d => d.Group, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<SettingDefinition>)g.ToList(),
                StringComparer.Ordinal);
    }

    public IReadOnlyDictionary<string, SettingDefinition> Definitions { get; }
    public IReadOnlyDictionary<string, IReadOnlyList<SettingDefinition>> Groups { get; }

    public IReadOnlyList<string> GetOrderedGroupKeys()
    {
        var keys = new List<string>();
        foreach (var g in OrderedGroups)
        {
            if (Groups.ContainsKey(g))
            {
                keys.Add(g);
            }
        }
        foreach (var g in Groups.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!keys.Contains(g, StringComparer.Ordinal))
            {
                keys.Add(g);
            }
        }
        return keys;
    }

    public static string GetGroupDisplayName(string group) =>
        GroupDisplayNames.TryGetValue(group, out var name) ? name : group;

    public static bool TryNormalizeHexColor(string? raw, out string color)
    {
        color = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var trimmed = raw.Trim();
        if (!HexColorRegex().IsMatch(trimmed))
        {
            return false;
        }

        color = trimmed;
        return true;
    }

    public static string? NormalizeOptionalGuid(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        return Guid.TryParse(raw.Trim(), out var id) && id != Guid.Empty
            ? id.ToString("D")
            : null;
    }

    public static string? NormalizeBoolean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
        {
            return "true";
        }
        if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase))
        {
            return "false";
        }
        return null;
    }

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

        return new SiteDefaultsDto(
            ResolveKey(saved, SiteName, "企业后台管理框架"),
            ResolveKey(saved, DefaultLocale, "zh-CN"),
            ResolveKey(saved, DefaultTimezone, "Asia/Shanghai"),
            ResolveKey(saved, DefaultDateFormat, "YYYY-MM-DD"));
    }

    public async Task<(SiteDefaultsDto Defaults, string BrandPrimaryColor)> GetSiteDefaultsWithBrandAsync(
        AppDbContext db, CancellationToken ct)
    {
        string[] keys = [SiteName, BrandPrimaryColor, DefaultLocale, DefaultTimezone, DefaultDateFormat];
        var saved = await db.SystemSettings.AsNoTracking()
            .Where(s => keys.Contains(s.Key))
            .ToDictionaryAsync(s => s.Key, s => s.Value, StringComparer.Ordinal, ct);

        var defaults = new SiteDefaultsDto(
            ResolveKey(saved, SiteName, "企业后台管理框架"),
            ResolveKey(saved, DefaultLocale, "zh-CN"),
            ResolveKey(saved, DefaultTimezone, "Asia/Shanghai"),
            ResolveKey(saved, DefaultDateFormat, "YYYY-MM-DD"));
        var primaryColor = ResolveKey(saved, BrandPrimaryColor, DefaultBrandPrimaryColor);
        return (defaults, primaryColor);
    }

    private string ResolveKey(Dictionary<string, string> saved, string key, string fallback) =>
        Definitions.TryGetValue(key, out var def)
            ? def.Resolve(saved.GetValueOrDefault(key))
            : fallback;

    private static SettingDefinition NormalizeDefinitionMetadata(SettingDefinition def)
    {
        // Map Jobs module's ExportRetentionDays into the "files" group seamlessly without modifying JobsModule.
        if (string.Equals(def.Key, "ExportRetentionDays", StringComparison.Ordinal)
            && string.Equals(def.Group, GroupGeneral, StringComparison.Ordinal))
        {
            return def with
            {
                Group = GroupFiles,
                DisplayName = def.DisplayName ?? "导出文件保留天数",
                AllowedRange = def.AllowedRange ?? "1 - 30 天",
                EffectiveTiming = def.EffectiveTiming ?? "新导出任务立即生效",
                ModuleKey = def.ModuleKey ?? "files"
            };
        }

        return def with
        {
            Group = string.IsNullOrWhiteSpace(def.Group) ? GroupGeneral : def.Group.Trim().ToLowerInvariant(),
            DisplayName = string.IsNullOrWhiteSpace(def.DisplayName) ? def.Key : def.DisplayName
        };
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColorRegex();
}
