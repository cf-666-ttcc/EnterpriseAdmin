using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Modules.System.Domain;

/// <summary>
/// Whitelist and type/range validation for non-sensitive system settings.
/// Credentials and secrets are never allowed in system_settings.
/// </summary>
public static class SystemSettingValidator
{
    public const string SiteName = "SiteName";
    public const string ExportRetentionDays = "ExportRetentionDays";
    public const string DefaultTimezone = "DefaultTimezone";

    public static readonly IReadOnlyDictionary<string, (string DefaultValue, string Description)> Definitions =
        new Dictionary<string, (string, string)>(StringComparer.Ordinal)
        {
            [SiteName] = ("企业后台管理框架", "系统显示名称"),
            [ExportRetentionDays] = ("7", "导出文件保留天数（1-30天）"),
            [DefaultTimezone] = ("Asia/Shanghai", "默认显示时区")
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
                if (trimmed.Length is < 2 or > 64)
                {
                    throw ApiException.BadRequest("VALIDATION_ERROR", "时区格式无效");
                }
                return trimmed;

            default:
                throw ApiException.BadRequest("SETTING_KEY_NOT_ALLOWED", $"不允许修改的系统参数：{key}");
        }
    }
}
