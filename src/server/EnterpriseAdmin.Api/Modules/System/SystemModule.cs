using System.Globalization;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Modules.CacheManagement.Services;
using EnterpriseAdmin.Api.Modules.Auth.Services;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Configuration;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Filters;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Persistence;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Agents;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Application;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Persistence;
using EnterpriseAdmin.Api.Modules.System.Services;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.Setup.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System;

public static class SystemModule
{
    public const string DictionariesManage = "dictionaries.manage";
    public const string SettingsManage = "settings.manage";
    public const string ModulesRead = "modules.read";
    public const string ModulesManage = "modules.manage";
    public const string CacheRead = "cache.read";
    public const string CacheManage = "cache.manage";
    public const string SessionsRead = "sessions.read";
    public const string SessionsManage = "sessions.manage";

    public static readonly ModuleManifest Manifest = new(
        Key: "system",
        DisplayName: "系统管理",
        Permissions:
        [
            new(DictionariesManage, "dictionaries", "manage", "管理数据字典", false),
            new(SettingsManage, "settings", "manage", "管理系统参数", false),
            new(ModulesRead, "modules", "read", "查看运行态模块状态", false),
            new(ModulesManage, "modules", "manage", "管理运行态模块启停", false),
            new(CacheRead, "cache", "read", "查看缓存运行态与区域统计", false),
            new(CacheManage, "cache", "manage", "管理缓存清理与预热", false),
            new(SessionsRead, "sessions", "read", "查看在线会话列表", true),
            new(SessionsManage, "sessions", "manage", "强制踢下线在线会话", true),
        ],
        Menus:
        [
            new("menu.notifications", MenuType.Menu, "站内通知", null, "/notifications", "NotificationsPage", "BellOutlined", null, 35, IsVisible: false, IsPublic: true),
            new("dir.system", MenuType.Directory, "系统管理", null, null, null, "ControlOutlined", null, 70),
            new("menu.dictionaries", MenuType.Menu, "数据字典", "dir.system", "/system/dictionaries", "DictionariesPage", "BookOutlined", DictionariesManage, 10),
            new("btn.dictionaries.manage", MenuType.Button, "管理数据字典", "menu.dictionaries", null, null, null, DictionariesManage, 10),
            new("menu.settings", MenuType.Menu, "系统参数", "dir.system", "/system/settings", "SettingsPage", "SettingOutlined", SettingsManage, 20),
            new("btn.settings.save", MenuType.Button, "保存系统参数", "menu.settings", null, null, null, SettingsManage, 10),
            new("menu.modules", MenuType.Menu, "模块管理", "dir.system", "/system/modules", "ModulesPage", "AppstoreOutlined", ModulesRead, 25),
            new("btn.modules.manage", MenuType.Button, "管理模块启停", "menu.modules", null, null, null, ModulesManage, 10),
            new("menu.cache", MenuType.Menu, "缓存管理", "dir.system", "/system/cache", "CacheManagementPage", "DatabaseOutlined", CacheRead, 30),
            new("btn.cache.manage", MenuType.Button, "清理与预热缓存", "menu.cache", null, null, null, CacheManage, 10),
            new("menu.sessions", MenuType.Menu, "在线会话", "dir.system", "/system/sessions", "SessionsPage", "LaptopOutlined", SessionsRead, 35),
            new("btn.sessions.revoke", MenuType.Button, "强制下线", "menu.sessions", null, null, null, SessionsManage, 10),
        ],

BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SYSTEMADMIN"] =
            [
                "dir.system",
                "menu.dictionaries", "btn.dictionaries.manage",
                "menu.settings", "btn.settings.save",
                "menu.modules", "btn.modules.manage",
                "menu.cache", "btn.cache.manage",
                "menu.sessions", "btn.sessions.revoke"
            ]
        },
        AuditMetadataKeys:
        [
            "settingKey",
            "settingGroup",
            "settingVersion",
            "restoredFromRevisionId",
            "moduleKey",
            "fromStatus",
            "toStatus",
            "targetStatus",
            "cacheRegion",
            "cacheTargetId",
            "cacheEvictScope",
            "cacheAffectedRegions",
            "sessionId",
            "revokedCount",
            "revokeReason",
            "clientIp",
            "path",
            "skipped",
            "deletedTotal",
            "durationMs",
            "retentionSummary",
            "edition",
            "initializedMenusCount",
            "enabledModules"
        ],
        IsRequired: true,
        Dependencies: ["core", "permissions", "logging", "organization"],
        Agent: new ModuleAgentSpec(
            Tools: SystemAgentToolProvider.DeclaredSpecs,
            DefaultAgentSlug: "ops-troubleshooter",
            AllowWriteToolsByDefault: true));
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddScoped<DictionaryService>();
        services.AddScoped<NotificationWriter>();
        services.AddScoped<INotificationStore, EfNotificationStore>();
        services.AddScoped<NotificationService>();
        services.AddScoped<IInbox>(sp => sp.GetRequiredService<NotificationWriter>());
        services.AddScoped<SystemSettingsService>();
        services.AddScoped<SystemSettingsCatalogQueries>();
        services.AddScoped<ISystemSettingsCatalogReader, EfSystemSettingsCatalogReader>();
        services.AddScoped<SystemSettingsHistoryQueries>();
        services.AddScoped<ISystemSettingRevisionHistoryReader, EfSystemSettingRevisionHistoryReader>();
        services.AddScoped<SystemSettingsGroupQueries>();
        services.AddScoped<ISystemSettingsGroupReader, EfSystemSettingsGroupReader>();
        services.AddScoped<SystemSettingAdminService>();
        services.AddScoped<EfSystemSettingsReader>();
        services.AddScoped<ISystemSettingsReader>(sp => sp.GetRequiredService<EfSystemSettingsReader>());
        services.AddScoped<IPositionCategoryReader, EfPositionCategoryReader>();

        services.AddSingleton(new FilePurpose(
            SystemSettingValidator.BrandLogoPurpose,
            "品牌 Logo",
            [".png", ".jpg", ".jpeg"],
            FileStorageRetention.StagingHours,
            AllowOwnerDownload: true,
            ExtensionError: "BRAND_LOGO_TYPE_INVALID",
            ExtensionMessage: "品牌 Logo 仅支持 PNG、JPG、JPEG 图片格式"));

        // Brand group
        services.AddSingleton(new SettingDefinition(
            Key: SystemSettingValidator.SiteName,
            DefaultValue: "企业后台管理框架",
            ValueType: "string",
            Description: "系统显示名称",
            Normalize: value => value.Length is >= 1 and <= 60 ? value : null,
            ValidationMessage: "系统名称长度须在 1 到 60 个字符之间",
            Group: SystemSettingValidator.GroupBrand,
            DisplayName: "站点名称",
            AllowedRange: "1 - 60 个字符",
            EffectiveTiming: "立即生效",
            IsPublic: true));

        services.AddSingleton(new SettingDefinition(
            Key: SystemSettingValidator.BrandPrimaryColor,
            DefaultValue: SystemSettingValidator.DefaultBrandPrimaryColor,
            ValueType: "color",
            Description: "站点品牌默认主题主色（未自定义主题色的用户自动继承）",
            Normalize: value => SystemSettingValidator.TryNormalizeHexColor(value, out var hex) ? hex : null,
            ValidationMessage: "品牌主色须为 6 位十六进制色值（例如 #1890ff）",
            Group: SystemSettingValidator.GroupBrand,
            DisplayName: "品牌主色",
            AllowedRange: "#RRGGBB 六位十六进制色值",
            EffectiveTiming: "未覆盖主题色的用户刷新后生效",
            IsPublic: true));

        services.AddSingleton(new SettingDefinition(
            Key: SystemSettingValidator.SiteLogoFileId,
            DefaultValue: string.Empty,
            ValueType: "file",
            Description: "站点品牌 Logo 文件引用（留空时恢复内置默认图标）",
            Normalize: SystemSettingValidator.NormalizeOptionalGuid,
            ValidationMessage: "站点 Logo 必须为有效的已上传品牌图片文件标识或留空",
            Group: SystemSettingValidator.GroupBrand,
            DisplayName: "站点 Logo",
            AllowedRange: "PNG/JPG/JPEG 图片，最大 2MB",
            EffectiveTiming: "立即生效",
            IsPublic: false,
            ModuleKey: "files"));

        // Regional group
        services.AddSingleton(new SettingDefinition(
            Key: SystemSettingValidator.DefaultLocale,
            DefaultValue: "zh-CN",
            ValueType: "string",
            Description: "站点默认语言与地区",
            Normalize: value => SystemSettingValidator.SupportedLocales.Contains(value) ? value : null,
            ValidationMessage: "仅支持 zh-CN 或 en-US 语言标识",
            Group: SystemSettingValidator.GroupRegional,
            DisplayName: "默认语言",
            AllowedRange: "zh-CN / en-US",
            EffectiveTiming: "未自定义偏好的用户立即继承",
            IsPublic: true));

        services.AddSingleton(new SettingDefinition(
            Key: SystemSettingValidator.DefaultTimezone,
            DefaultValue: "Asia/Shanghai",
            ValueType: "string",
            Description: "默认显示时区",
            Normalize: value => SystemSettingValidator.TryNormalizeIanaTimezone(value, out var iana) ? iana : null,
            ValidationMessage: "无效的 IANA 时区标识（例如 Asia/Shanghai、UTC）",
            Group: SystemSettingValidator.GroupRegional,
            DisplayName: "默认显示时区",
            AllowedRange: "合法 IANA 时区标识",
            EffectiveTiming: "未自定义偏好的用户立即继承",
            IsPublic: true));

        services.AddSingleton(new SettingDefinition(
            Key: SystemSettingValidator.DefaultDateFormat,
            DefaultValue: "YYYY-MM-DD",
            ValueType: "string",
            Description: "默认日期格式",
            Normalize: value => SystemSettingValidator.SupportedDateFormats.Contains(value) ? value : null,
            ValidationMessage: "仅支持 YYYY-MM-DD、YYYY/MM/DD 或 MM/DD/YYYY 日期格式",
            Group: SystemSettingValidator.GroupRegional,
            DisplayName: "默认日期格式",
            AllowedRange: "YYYY-MM-DD / YYYY/MM/DD / MM/DD/YYYY",
            EffectiveTiming: "未自定义偏好的用户立即继承",
            IsPublic: true));

        // Files group (ExportRetentionDays is registered by JobsModule/ExportsOptions and auto-grouped into "files")
        services.AddSingleton(new SettingDefinition(
            Key: SystemSettingValidator.TempFileRetentionHours,
            DefaultValue: "24",
            ValueType: "integer",
            Description: "未引用暂存文件的保留时长（小时）",
            Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var hours) && hours is >= 1 and <= 168
                ? hours.ToString(CultureInfo.InvariantCulture)
                : null,
            ValidationMessage: "暂存文件保留时长必须为 1 到 168 之间的整数（小时）",
            Group: SystemSettingValidator.GroupFiles,
            DisplayName: "暂存文件保留时长（小时）",
            AllowedRange: "1 - 168 小时",
            EffectiveTiming: "新上传暂存文件生效",
            IsPublic: false,
            ModuleKey: "files"));

        // Messaging group
        services.AddSingleton(new SettingDefinition(
            Key: SystemSettingValidator.AnnouncementDefaultRequireAck,
            DefaultValue: "false",
            ValueType: "boolean",
            Description: "新建公告草稿时是否默认要求受众确认回执",
            Normalize: SystemSettingValidator.NormalizeBoolean,
            ValidationMessage: "公告默认回执设置必须为 true 或 false",
            Group: SystemSettingValidator.GroupMessaging,
            DisplayName: "公告默认要求确认",
            AllowedRange: "true / false",
            EffectiveTiming: "新建公告草稿生效",
            IsPublic: false,
            ModuleKey: "announcements"));

        services.AddSingleton(new SettingDefinition(
            Key: SystemSettingValidator.AnnouncementMaxPinned,
            DefaultValue: "3",
            ValueType: "integer",
            Description: "首页与通知中心同时置顶公告的最大数量",
            Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var count) && count is >= 0 and <= 20
                ? count.ToString(CultureInfo.InvariantCulture)
                : null,
            ValidationMessage: "置顶公告上限必须为 0 到 20 之间的整数",
            Group: SystemSettingValidator.GroupMessaging,
            DisplayName: "置顶公告数量上限",
            AllowedRange: "0 - 20 条",
            EffectiveTiming: "立即生效",
            IsPublic: false,
            ModuleKey: "announcements"));

        AdminCoreOpsSettingRegistration.Register(services);
        services.AddSingleton<SystemSettingValidator>();

        // F14 Runtime Module Management services
        services.AddOptions<ModulesOptions>()
            .BindConfiguration(ModulesOptions.SectionName)
            .Configure<IConfiguration>((options, config) =>
            {
                var csv = config[$"{ModulesOptions.SectionName}:{nameof(ModulesOptions.RequireRestartKeys)}"];
                if (!string.IsNullOrWhiteSpace(csv))
                {
                    var extra = csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    options.RequireRestartKeys = options.RequireRestartKeys
                        .Concat(extra)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                }
            });
        services.AddSingleton<ModuleStateProvider>();
        services.AddSingleton<IModuleStateProvider>(sp => sp.GetRequiredService<ModuleStateProvider>());
        services.AddSingleton<ModuleAgentPolicyProvider>();
        services.AddSingleton<IModuleAgentPolicyProvider>(sp => sp.GetRequiredService<ModuleAgentPolicyProvider>());
        services.AddScoped<ModuleStateService>();
        services.AddScoped<ModuleAgentPolicyService>();
        services.AddScoped<ModuleStateFilter>();
        services.AddScoped<IModulePreconditionCheck, PendingMigrationsPreconditionCheck>();
        services.AddSingleton<ModuleStartupReconciler>();
        services.AddHostedService(sp => sp.GetRequiredService<ModuleStartupReconciler>());

        // Cache Management services & system cache regions
        services.AddScoped<CacheManagementService>();
        services.AddHttpContextAccessor();
        services.AddScoped<ISecurityPolicyProvider, SecurityPolicyProvider>();
        services.AddScoped<IDataRetentionStore, EfSystemDataRetentionStore>();
        services.AddScoped<DataRetentionService>();
        services.AddScoped<IDataRetentionMaintenance>(sp => sp.GetRequiredService<DataRetentionService>());
        services.AddSingleton<ICacheRegionRegistration, SecurityPolicyCacheRegion>();
        services.AddScoped<UserSessionService>();
        services.AddScoped<IUserDeactivationHook, UserSessionDeactivationHook>();
        services.AddScoped<IUserSessionCacheInvalidator, UserSessionCacheInvalidator>();
        services.AddSingleton<ICacheRegionRegistration, AuthSessionsCacheRegion>();
        services.AddSingleton<SetupStateCache>();
        services.AddScoped<SetupWizardService>();
        services.AddSingleton<ICacheRegionRegistration, ModuleStateCacheRegion>();
        services.AddSingleton<ICacheRegionRegistration, DictionariesCacheRegion>();
        services.AddSingleton<ICacheRegionRegistration, PublicBrandCacheRegion>();
        services.AddScoped<SystemAgentTools>();
        services.AddAgentToolCatalogProvider<SystemAgentToolProvider>();
    }

    public static void ConfigureModel(ModelBuilder model)
    {
        model.ApplyConfiguration(new DictionaryTypeConfiguration());
        model.ApplyConfiguration(new DictionaryItemConfiguration());
        model.ApplyConfiguration(new SystemSettingConfiguration());
        model.ApplyConfiguration(new SettingRevisionConfiguration());
        model.ApplyConfiguration(new NotificationConfiguration());
        model.ApplyConfiguration(new ModuleStateConfiguration());
        model.ApplyConfiguration(new ModuleAgentPolicyConfiguration());
    }
}
