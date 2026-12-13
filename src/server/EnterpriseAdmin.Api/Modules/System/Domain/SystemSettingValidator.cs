using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Modules.System.Domain;

public sealed record SettingDefinition(string DefaultValue, string ValueType, string Description);

/// <summary>
/// Whitelist and type/range validation for non-sensitive system settings.
/// Credentials and secrets are never allowed in system_settings.
/// </summary>
public static class SystemSettingValidator
{
    public const string SiteName = "SiteName";
    public const string ExportRetentionDays = "ExportRetentionDays";
    public const string DefaultTimezone = "DefaultTimezone";

    public static readonly IReadOnlyDictionary<string, SettingDefinition> Definitions =
        new Dictionary<string, SettingDefinition>(StringComparer.Ordinal)
        {
            [SiteName] = new("企业后台管理框架", "string", "系统显示名称"),
            [ExportRetentionDays] = new("7", "integer", "导出文件保留天数（1-30天）"),
            [DefaultTimezone] = new("Asia/Shanghai", "string", "默认显示时区")
        };

    public static string Validate(string key, string value)
    {
        if (!Definitions.ContainsKey(key))
        {
            throw ApiException.BadRequest("SETTING_KEY_NOT_ALLOWED", $"不允许修改或未注册的系统参数：{key}");
        }

        var trimmed = value?.Trim() ?? string.Empty;
        switch (key)
        {
            case SiteName:
                if (trimmed.Length is < 1 or > 60)
                {
                    throw ApiException.BadRequest("VALIDATION_ERROR", "系统名称长度须在 1 到 60 个字符之间");
                }
                return trimmed;

            case ExportRetentionDays:
                if (!int.TryParse(trimmed, out var days) || days is < 1 or > 30)
                {
                    throw ApiException.BadRequest("VALIDATION_ERROR", "导出文件保留天数必须为 1 到 30 之间的整数");
                }
                return days.ToString();

            case DefaultTimezone:
                if (trimmed.Length is < 2 or > 64 || !TimeZoneInfo.TryFindSystemTimeZoneById(trimmed, out _))
                {
                    throw ApiException.BadRequest("VALIDATION_ERROR", $"无效的时区标识：{trimmed}");
                }
                return trimmed;

            default:
                throw ApiException.BadRequest("SETTING_KEY_NOT_ALLOWED", $"不允许修改的系统参数：{key}");
        }
    }
}
