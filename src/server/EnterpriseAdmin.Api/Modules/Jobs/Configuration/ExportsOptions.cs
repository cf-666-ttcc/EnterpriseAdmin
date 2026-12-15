using System.ComponentModel.DataAnnotations;
using System.Globalization;
using EnterpriseAdmin.Api.Modules.System.Domain;

namespace EnterpriseAdmin.Api.Modules.Jobs.Configuration;

public sealed class ExportsOptions
{
    public const string SectionName = "Exports";
    public const string RetentionKey = "ExportRetentionDays";

    public const int MinDays = 1;
    public const int MaxDays = 30;

    [Range(MinDays, MaxDays)]
    public int RetentionDays { get; set; } = 7;

    [Range(100, 50000)]
    public int MaxRows { get; set; } = 50000;

    public SettingDefinition RetentionSetting() => new(
        RetentionKey, RetentionDays.ToString(CultureInfo.InvariantCulture), "integer", "导出文件保留天数（1-30天）",
        value => int.TryParse(value, CultureInfo.InvariantCulture, out var days) && days is >= MinDays and <= MaxDays
            ? days.ToString(CultureInfo.InvariantCulture)
            : null,
        "导出文件保留天数必须为 1 到 30 之间的整数");
}
