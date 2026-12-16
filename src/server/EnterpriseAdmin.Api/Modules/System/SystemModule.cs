using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Persistence;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System;

public static class SystemModule
{
    public const string DictionariesManage = "dictionaries.manage";
    public const string SettingsManage = "settings.manage";

    public static readonly ModuleManifest Manifest = new(
        Key: "system",
        DisplayName: "系统管理",
        Permissions:
        [
            new(DictionariesManage, "dictionaries", "manage", "管理数据字典", false),
            new(SettingsManage, "settings", "manage", "管理系统参数", false),
        ],
        Menus:
        [
            new("menu.notifications", MenuType.Menu, "站内通知", null, "/notifications", "NotificationsPage", "BellOutlined", null, 35, IsVisible: false, IsPublic: true),
            new("dir.system", MenuType.Directory, "系统管理", null, null, null, "ControlOutlined", null, 70),
            new("menu.dictionaries", MenuType.Menu, "数据字典", "dir.system", "/system/dictionaries", "DictionariesPage", "BookOutlined", DictionariesManage, 10),
            new("btn.dictionaries.manage", MenuType.Button, "管理数据字典", "menu.dictionaries", null, null, null, DictionariesManage, 10),
            new("menu.settings", MenuType.Menu, "系统参数", "dir.system", "/system/settings", "SettingsPage", "SettingOutlined", SettingsManage, 20),
            new("btn.settings.save", MenuType.Button, "保存系统参数", "menu.settings", null, null, null, SettingsManage, 10),
        ],
        RegisterServices: services =>
        {
            services.AddScoped<DictionaryService>();
            services.AddScoped<NotificationWriter>();
            services.AddScoped<IInbox>(sp => sp.GetRequiredService<NotificationWriter>());
            services.AddSingleton(new SettingDefinition(SystemSettingValidator.SiteName,
                "企业后台管理框架", "string", "系统显示名称",
                value => value.Length is >= 1 and <= 60 ? value : null,
                "系统名称长度须在 1 到 60 个字符之间"));
            services.AddSingleton(new SettingDefinition(SystemSettingValidator.DefaultLocale,
                "zh-CN", "string", "站点默认语言与地区",
                value => SystemSettingValidator.SupportedLocales.Contains(value) ? value : null,
                "仅支持 zh-CN 或 en-US 语言标识"));
            services.AddSingleton(new SettingDefinition(SystemSettingValidator.DefaultTimezone,
                "Asia/Shanghai", "string", "默认显示时区",
                value => SystemSettingValidator.TryNormalizeIanaTimezone(value, out var iana) ? iana : null,
                "无效的 IANA 时区标识（例如 Asia/Shanghai、UTC）"));
            services.AddSingleton(new SettingDefinition(SystemSettingValidator.DefaultDateFormat,
                "YYYY-MM-DD", "string", "默认日期格式",
                value => SystemSettingValidator.SupportedDateFormats.Contains(value) ? value : null,
                "仅支持 YYYY-MM-DD、YYYY/MM/DD 或 MM/DD/YYYY 日期格式"));
            services.AddSingleton<SystemSettingValidator>();
        },
        ConfigureModel: model =>
        {
            model.ApplyConfiguration(new DictionaryTypeConfiguration());
            model.ApplyConfiguration(new DictionaryItemConfiguration());
            model.ApplyConfiguration(new SystemSettingConfiguration());
            model.ApplyConfiguration(new NotificationConfiguration());
        },
        BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SYSTEMADMIN"] = ["dir.system", "menu.dictionaries", "btn.dictionaries.manage", "menu.settings", "btn.settings.save"]
        },
        AuditMetadataKeys: ["settingKey"],
        IsRequired: true,
        Dependencies: ["core", "permissions", "audit"]);
}
