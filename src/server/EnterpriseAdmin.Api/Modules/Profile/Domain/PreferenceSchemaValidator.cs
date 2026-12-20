using System.Text.Json;
using System.Text.RegularExpressions;
using EnterpriseAdmin.Api.Modules.Profile.Dtos;
using EnterpriseAdmin.Api.Modules.Profile.Entities;

namespace EnterpriseAdmin.Api.Modules.Profile.Domain;

public sealed record ProfileSiteDefaults(
    string DefaultLocale,
    string DefaultTimezone,
    string DefaultDateFormat);

public static partial class PreferenceSchemaValidator
{
    public const string GroupAppearance = "appearance";
    public const string GroupLocale = "locale";
    public const string GroupHome = "home";
    public const string GroupNotifications = "notifications";
    public const string GroupTables = "tables";
    public const int CurrentSchemaVersion = 1;
    public const int MaxTablePreferenceEntries = 100;
    public const int MaxPreferenceJsonBytes = 64 * 1024;
    public const int MaxHomeListEntries = 50;

    private static readonly HashSet<string> ValidGroups = new(
        [GroupAppearance, GroupLocale, GroupHome, GroupNotifications, GroupTables],
        StringComparer.Ordinal);
    private static readonly HashSet<string> SupportedLocales =
        new HashSet<string>(["zh-CN", "en-US"], StringComparer.Ordinal);
    private static readonly HashSet<string> SupportedDateFormats =
        new HashSet<string>(["YYYY-MM-DD", "YYYY/MM/DD", "MM/DD/YYYY"], StringComparer.Ordinal);

    public static bool IsValidGroup(string group) => ValidGroups.Contains(group);

    public static PreferenceGroupDto BuildGroupDto(
        string group,
        UserPreference? row,
        ProfileSiteDefaults siteDefaults,
        string brandPrimaryColor)
    {
        var overrides = ParseStoredOverrides(row?.ValuesJson);
        var effective = BuildDefaultsForGroup(group, siteDefaults, brandPrimaryColor);
        foreach (var (key, value) in overrides)
        {
            if (TryValidateField(group, key, value, out var normalized, out _))
            {
                effective[key] = normalized;
            }
        }

        return new PreferenceGroupDto(
            group,
            row?.SchemaVersion ?? CurrentSchemaVersion,
            row?.RowVersion,
            overrides,
            effective,
            row?.UpdatedAtUtc);
    }

    public static Dictionary<string, JsonElement> BuildDefaultsForGroup(
        string group,
        ProfileSiteDefaults siteDefaults,
        string brandPrimaryColor)
    {
        return group switch
        {
            GroupAppearance => new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["navTheme"] = JsonSerializer.SerializeToElement("light"),
                ["colorPrimary"] = JsonSerializer.SerializeToElement(brandPrimaryColor),
                ["layout"] = JsonSerializer.SerializeToElement("mix"),
                ["contentWidth"] = JsonSerializer.SerializeToElement("Fluid"),
                ["fixedHeader"] = JsonSerializer.SerializeToElement(false),
                ["fixSiderbar"] = JsonSerializer.SerializeToElement(true),
                ["siderMenuType"] = JsonSerializer.SerializeToElement("sub"),
                ["splitMenus"] = JsonSerializer.SerializeToElement(false),
                ["siderCollapsed"] = JsonSerializer.SerializeToElement(false),
                ["tableDensity"] = JsonSerializer.SerializeToElement("middle"),
                ["footerRender"] = JsonSerializer.SerializeToElement(false),
                ["menuHeaderRender"] = JsonSerializer.SerializeToElement(true),
            },
            GroupLocale => new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["locale"] = JsonSerializer.SerializeToElement(siteDefaults.DefaultLocale),
                ["timezone"] = JsonSerializer.SerializeToElement(siteDefaults.DefaultTimezone),
                ["dateFormat"] = JsonSerializer.SerializeToElement(siteDefaults.DefaultDateFormat),
            },
            GroupHome => new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["defaultHomePath"] = JsonSerializer.SerializeToElement("/"),
                ["favorites"] = JsonSerializer.SerializeToElement(Array.Empty<string>()),
                ["cardOrder"] = JsonSerializer.SerializeToElement(Array.Empty<string>()),
                ["hiddenCards"] = JsonSerializer.SerializeToElement(Array.Empty<string>()),
            },
            GroupNotifications => new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                ["inAppEnabled"] = JsonSerializer.SerializeToElement(true),
            },
            _ => new Dictionary<string, JsonElement>(StringComparer.Ordinal)
        };
    }

    public static Dictionary<string, JsonElement> ParseStoredOverrides(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        }

        var parsed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        return parsed is null
            ? new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            : new Dictionary<string, JsonElement>(parsed, StringComparer.Ordinal);
    }

    public static bool IsSupportedKey(string group, string key) =>
        group switch
        {
            GroupAppearance => key is "navTheme" or "colorPrimary" or "layout" or "contentWidth"
                or "fixedHeader" or "fixSiderbar" or "siderMenuType" or "splitMenus"
                or "siderCollapsed" or "tableDensity" or "footerRender" or "menuHeaderRender",
            GroupLocale => key is "locale" or "timezone" or "dateFormat",
            GroupHome => key is "defaultHomePath" or "favorites" or "cardOrder" or "hiddenCards",
            GroupNotifications => key is "inAppEnabled",
            GroupTables => TableKeyRegex().IsMatch(key),
            _ => false
        };

    public static bool TryValidateField(
        string group,
        string key,
        JsonElement raw,
        out JsonElement normalized,
        out string? error)
    {
        normalized = default;
        error = null;

        if (!IsSupportedKey(group, key))
        {
            error = $"分组 {group} 不支持配置项 {key}";
            return false;
        }

        switch (group)
        {
            case GroupAppearance:
                switch (key)
                {
                    case "navTheme":
                        if (raw.ValueKind == JsonValueKind.String && raw.GetString() is "light" or "realDark" or "system")
                        {
                            normalized = JsonSerializer.SerializeToElement(raw.GetString());
                            return true;
                        }
                        error = "主题模式仅支持 light、realDark 或 system";
                        return false;
                    case "colorPrimary":
                        if (raw.ValueKind == JsonValueKind.String && HexColorRegex().IsMatch(raw.GetString() ?? string.Empty))
                        {
                            normalized = JsonSerializer.SerializeToElement(raw.GetString());
                            return true;
                        }
                        error = "主题色须为 6 位十六进制色值（如 #1890ff）";
                        return false;
                    case "layout":
                        if (raw.ValueKind == JsonValueKind.String && raw.GetString() is "side" or "top" or "mix")
                        {
                            normalized = JsonSerializer.SerializeToElement(raw.GetString());
                            return true;
                        }
                        error = "布局模式仅支持 side、top 或 mix";
                        return false;
                    case "contentWidth":
                        if (raw.ValueKind == JsonValueKind.String && raw.GetString() is "Fluid" or "Fixed")
                        {
                            normalized = JsonSerializer.SerializeToElement(raw.GetString());
                            return true;
                        }
                        error = "内容宽度仅支持 Fluid 或 Fixed";
                        return false;
                    case "siderMenuType":
                        if (raw.ValueKind == JsonValueKind.String && raw.GetString() is "sub" or "group")
                        {
                            normalized = JsonSerializer.SerializeToElement(raw.GetString());
                            return true;
                        }
                        error = "菜单类型仅支持 sub 或 group";
                        return false;
                    case "tableDensity":
                        if (raw.ValueKind == JsonValueKind.String && raw.GetString() is "large" or "middle" or "small")
                        {
                            normalized = JsonSerializer.SerializeToElement(raw.GetString());
                            return true;
                        }
                        error = "表格密度仅支持 large、middle 或 small";
                        return false;
                    case "fixedHeader" or "fixSiderbar" or "splitMenus" or "siderCollapsed" or "footerRender" or "menuHeaderRender":
                        if (raw.ValueKind is JsonValueKind.True or JsonValueKind.False)
                        {
                            normalized = JsonSerializer.SerializeToElement(raw.GetBoolean());
                            return true;
                        }
                        error = $"{key} 必须为布尔值";
                        return false;
                }
                break;

            case GroupLocale:
                switch (key)
                {
                    case "locale":
                        var loc = raw.ValueKind == JsonValueKind.String ? raw.GetString()?.Trim() : null;
                        if (loc is not null && SupportedLocales.Contains(loc))
                        {
                            normalized = JsonSerializer.SerializeToElement(loc);
                            return true;
                        }
                        error = "语言仅支持 zh-CN 或 en-US";
                        return false;
                    case "timezone":
                        var tz = raw.ValueKind == JsonValueKind.String ? raw.GetString()?.Trim() : null;
                        if (TryNormalizeIanaTimezone(tz, out var iana))
                        {
                            normalized = JsonSerializer.SerializeToElement(iana);
                            return true;
                        }
                        error = "无效的 IANA 时区标识（例如 Asia/Shanghai、UTC）";
                        return false;
                    case "dateFormat":
                        var fmt = raw.ValueKind == JsonValueKind.String ? raw.GetString()?.Trim() : null;
                        if (fmt is not null && SupportedDateFormats.Contains(fmt))
                        {
                            normalized = JsonSerializer.SerializeToElement(fmt);
                            return true;
                        }
                        error = "日期格式仅支持 YYYY-MM-DD、YYYY/MM/DD 或 MM/DD/YYYY";
                        return false;
                }
                break;

            case GroupHome:
                switch (key)
                {
                    case "defaultHomePath":
                        var path = raw.ValueKind == JsonValueKind.String ? raw.GetString()?.Trim() : null;
                        if (IsSafeHomePath(path))
                        {
                            normalized = JsonSerializer.SerializeToElement(path!);
                            return true;
                        }
                        error = "默认首页必须为合法的站内路径";
                        return false;
                    case "favorites" or "cardOrder" or "hiddenCards":
                        if (TryParseStableCodeList(raw, out var items, out error))
                        {
                            normalized = JsonSerializer.SerializeToElement(items);
                            return true;
                        }
                        return false;
                }
                break;

            case GroupNotifications:
                if (raw.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    normalized = JsonSerializer.SerializeToElement(raw.GetBoolean());
                    return true;
                }
                error = "inAppEnabled 必须为布尔值";
                return false;

            case GroupTables:
                return TryNormalizeTablePreference(raw, out normalized, out error);
        }

        error = $"配置项 {key} 值无效";
        return false;
    }

    private static bool TryParseStableCodeList(JsonElement value, out List<string> items, out string? error)
    {
        items = [];
        error = null;
        if (value.ValueKind != JsonValueKind.Array)
        {
            error = "工作台偏好列表须为字符串数组";
            return false;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                error = "列表元素须为字符串";
                return false;
            }
            var code = item.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(code) || !TableKeyRegex().IsMatch(code))
            {
                error = $"无效的标识编码：{code}";
                return false;
            }
            if (seen.Add(code))
            {
                items.Add(code);
            }
            if (items.Count > MaxHomeListEntries)
            {
                error = $"单组工作台列表最多保存 {MaxHomeListEntries} 项";
                return false;
            }
        }

        return true;
    }

    private static bool IsSafeHomePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 128)
        {
            return false;
        }
        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) || path.Contains('\\'))
        {
            return false;
        }
        if (path.Equals("/login", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/login?", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        return true;
    }

    // Profile preferences own their accepted-value rules so this Domain layer stays independent of System.
    // Keep these supported locale/date/timezone values aligned with SystemSettingValidator; ArchitectureTests
    // verifies representative values on both paths.
    private static bool TryNormalizeIanaTimezone(string? raw, out string iana)
    {
        iana = string.Empty;
        if (string.IsNullOrWhiteSpace(raw)) return false;

        var trimmed = raw.Trim();
        if (trimmed.Length is < 2 or > 64) return false;

        var isIana = string.Equals(trimmed, "UTC", StringComparison.Ordinal)
            || TimeZoneInfo.TryConvertIanaIdToWindowsId(trimmed, out _);
        if (!isIana || !TimeZoneInfo.TryFindSystemTimeZoneById(trimmed, out _)) return false;

        iana = trimmed;
        return true;
    }

    private static bool TryNormalizeTablePreference(JsonElement raw, out JsonElement normalized, out string? error)
    {
        normalized = default;
        error = null;
        if (raw.ValueKind != JsonValueKind.Object)
        {
            error = "表格偏好须为对象结构";
            return false;
        }

        string? density = null;
        List<string>? hiddenColumns = null;
        List<string>? columnOrder = null;
        Dictionary<string, int>? columnWidths = null;

        foreach (var prop in raw.EnumerateObject())
        {
            switch (prop.Name)
            {
                case "density":
                    if (prop.Value.ValueKind == JsonValueKind.Null) break;
                    if (prop.Value.ValueKind != JsonValueKind.String
                        || prop.Value.GetString() is not ("large" or "middle" or "small"))
                    {
                        error = "表格密度仅支持 large、middle 或 small";
                        return false;
                    }
                    density = prop.Value.GetString();
                    break;
                case "hiddenColumns":
                    if (!TryParseColumnKeys(prop.Value, out hiddenColumns, out error)) return false;
                    break;
                case "columnOrder":
                    if (!TryParseColumnKeys(prop.Value, out columnOrder, out error)) return false;
                    break;
                case "columnWidths":
                    if (!TryParseColumnWidths(prop.Value, out columnWidths, out error)) return false;
                    break;
                default:
                    error = $"表格偏好不支持字段 {prop.Name}";
                    return false;
            }
        }

        var output = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (density is not null) output["density"] = density;
        if (hiddenColumns is not null) output["hiddenColumns"] = hiddenColumns;
        if (columnOrder is not null) output["columnOrder"] = columnOrder;
        if (columnWidths is not null) output["columnWidths"] = columnWidths;
        normalized = JsonSerializer.SerializeToElement(output);
        return true;
    }

    private static bool TryParseColumnKeys(JsonElement value, out List<string>? keys, out string? error)
    {
        keys = null;
        error = null;
        if (value.ValueKind == JsonValueKind.Null) return true;
        if (value.ValueKind != JsonValueKind.Array)
        {
            error = "列键列表须为数组";
            return false;
        }

        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                error = "列键须为字符串";
                return false;
            }
            var k = item.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(k) || !TableKeyRegex().IsMatch(k))
            {
                error = $"无效的列键：{k}";
                return false;
            }
            if (seen.Add(k))
            {
                list.Add(k);
            }
            if (list.Count > 50)
            {
                error = "单表列偏好最多保存 50 项";
                return false;
            }
        }

        keys = list;
        return true;
    }

    private static bool TryParseColumnWidths(JsonElement value, out Dictionary<string, int>? widths, out string? error)
    {
        widths = null;
        error = null;
        if (value.ValueKind == JsonValueKind.Null) return true;
        if (value.ValueKind != JsonValueKind.Object)
        {
            error = "列宽配置须为对象结构";
            return false;
        }

        var dict = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var prop in value.EnumerateObject())
        {
            var k = prop.Name.Trim();
            if (string.IsNullOrWhiteSpace(k) || !TableKeyRegex().IsMatch(k))
            {
                error = $"无效的列键：{prop.Name}";
                return false;
            }
            if (prop.Value.ValueKind == JsonValueKind.Null) continue;
            if (prop.Value.ValueKind != JsonValueKind.Number || !prop.Value.TryGetDouble(out var numericWidth) || double.IsNaN(numericWidth) || double.IsInfinity(numericWidth))
            {
                error = $"列 {k} 宽度须为有效数字";
                return false;
            }
            var rounded = (int)Math.Round(numericWidth, MidpointRounding.AwayFromZero);
            if (rounded is < 48 or > 2000)
            {
                error = $"列 {k} 宽度须在 48 到 2000 之间";
                return false;
            }
            dict[k] = rounded;
            if (dict.Count > 50)
            {
                error = "单表列宽度最多保存 50 项";
                return false;
            }
        }

        widths = dict;
        return true;
    }

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColorRegex();

    [GeneratedRegex("^[a-zA-Z0-9._-]{1,64}$")]
    private static partial Regex TableKeyRegex();
}
