using EnterpriseAdmin.Api.Modules.System.Domain;

namespace EnterpriseAdmin.Api.Modules.Jobs.Configuration;

public sealed class ExportsOptions
{
    public const string SectionName = "Exports";
    public const string RetentionKey = "ExportRetentionDays";

    public const int MinDays = 1;
    public const int MaxDays = 30;

    public int RetentionDays { get; set; } = 7;
    public int MaxRows { get; set; } = 50000;

    public SettingDefinition RetentionSetting() => new(
        RetentionKey, RetentionDays.ToString(), "integer", "导出文件保留天数（1-30天）",
        value => int.TryParse(value, out var days) && days is >= MinDays and <= MaxDays ? days.ToString() : null,
        "导出文件保留天数必须为 1 到 30 之间的整数");
}
