using System.Globalization;
using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Auth.Services;
using EnterpriseAdmin.Api.Modules.CacheManagement.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Configuration;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Filters;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Persistence;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Setup.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Persistence;
using EnterpriseAdmin.Api.Modules.System.Services;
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
        RegisterServices: services =>
        {
            services.AddScoped<DictionaryService>();
            services.AddScoped<NotificationWriter>();
            services.AddScoped<IInbox>(sp => sp.GetRequiredService<NotificationWriter>());
            services.AddScoped<SystemSettingsService>();

            services.AddSingleton(new FilePurpose(
                SystemSettingValidator.BrandLogoPurpose,
                "品牌 Logo",
                [".png", ".jpg", ".jpeg"],
                FileCenterService.StagingRetentionHours,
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

            // Maintenance & Banner group
            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.MaintenanceModeEnabled,
                DefaultValue: "false",
                ValueType: "boolean",
                Description: "开启后拦截除系统管理员与白名单 IP 外的所有业务接口请求（返回 503）",
                Normalize: SystemSettingValidator.NormalizeBoolean,
                ValidationMessage: "维护模式开关必须为 true 或 false",
                Group: SystemSettingValidator.GroupMaintenance,
                DisplayName: "开启维护模式",
                AllowedRange: "true / false",
                EffectiveTiming: "立即生效",
                IsPublic: true));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.MaintenanceMessage,
                DefaultValue: SystemSettingValidator.DefaultMaintenanceMessage,
                ValueType: "string",
                Description: "维护模式开启期间向被拦截用户展示的提示文案",
                Normalize: value => value.Length is >= 1 and <= 300 ? value : null,
                ValidationMessage: "维护提示文案长度须在 1 到 300 个字符之间",
                Group: SystemSettingValidator.GroupMaintenance,
                DisplayName: "维护提示文案",
                AllowedRange: "1 - 300 个字符",
                EffectiveTiming: "立即生效",
                IsPublic: true));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.MaintenanceAllowIps,
                DefaultValue: string.Empty,
                ValueType: "string",
                Description: "维护模式期间放行的客户端 IP 或 CIDR 列表（逗号分隔，最多 50 项）",
                Normalize: value => ClientNetworkHelper.TryNormalizeIpAllowlist(value, 50, out var normalized) ? normalized : null,
                ValidationMessage: "维护放行白名单必须为逗号分隔的合法 IPv4/IPv6 或 CIDR（最多 50 项）",
                Group: SystemSettingValidator.GroupMaintenance,
                DisplayName: "维护期间放行 IP 白名单",
                AllowedRange: "最多 50 个 IP / CIDR，留空表示仅放行系统管理员",
                EffectiveTiming: "立即生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.SiteBannerEnabled,
                DefaultValue: "false",
                ValueType: "boolean",
                Description: "是否在管理后台顶部展示全站运维公告横幅",
                Normalize: SystemSettingValidator.NormalizeBoolean,
                ValidationMessage: "全站横幅开关必须为 true 或 false",
                Group: SystemSettingValidator.GroupMaintenance,
                DisplayName: "启用全站公告横幅",
                AllowedRange: "true / false",
                EffectiveTiming: "立即生效",
                IsPublic: true));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.SiteBannerMessage,
                DefaultValue: string.Empty,
                ValueType: "string",
                Description: "全站顶部横幅展示的公告内容（开启横幅时不可为空）",
                Normalize: value => value.Length <= 200 ? value : null,
                ValidationMessage: "全站横幅内容不能超过 200 个字符",
                Group: SystemSettingValidator.GroupMaintenance,
                DisplayName: "全站横幅内容",
                AllowedRange: "0 - 200 个字符（开启时必填）",
                EffectiveTiming: "立即生效",
                IsPublic: true));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.SiteBannerLevel,
                DefaultValue: SystemSettingValidator.DefaultSiteBannerLevel,
                ValueType: "string",
                Description: "全站公告横幅样式级别（信息 / 警告 / 紧急）",
                Normalize: value => SystemSettingValidator.SupportedBannerLevels.Contains(value) ? value.ToLowerInvariant() : null,
                ValidationMessage: "全站横幅级别仅支持 info、warning 或 error",
                Group: SystemSettingValidator.GroupMaintenance,
                DisplayName: "全站横幅级别",
                AllowedRange: "info / warning / error",
                EffectiveTiming: "立即生效",
                IsPublic: true));

            // Security policy group
            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.PasswordMinLength,
                DefaultValue: "8",
                ValueType: "integer",
                Description: "新建账号、修改密码及重置密码的最小长度要求",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 8 and <= 64
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "密码最小长度须为 8 到 64 之间的整数",
                Group: SystemSettingValidator.GroupSecurity,
                DisplayName: "密码最小长度",
                AllowedRange: "8 - 64 位",
                EffectiveTiming: "新建/改密/重置密码立即生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.PasswordRequireDigit,
                DefaultValue: "true",
                ValueType: "boolean",
                Description: "密码是否必须包含至少一位数字（0-9）",
                Normalize: SystemSettingValidator.NormalizeBoolean,
                ValidationMessage: "必须为 true 或 false",
                Group: SystemSettingValidator.GroupSecurity,
                DisplayName: "密码要求包含数字",
                AllowedRange: "true / false",
                EffectiveTiming: "立即生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.PasswordRequireLowercase,
                DefaultValue: "true",
                ValueType: "boolean",
                Description: "密码是否必须包含至少一个小写字母（a-z）",
                Normalize: SystemSettingValidator.NormalizeBoolean,
                ValidationMessage: "必须为 true 或 false",
                Group: SystemSettingValidator.GroupSecurity,
                DisplayName: "密码要求包含小写字母",
                AllowedRange: "true / false",
                EffectiveTiming: "立即生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.PasswordRequireUppercase,
                DefaultValue: "true",
                ValueType: "boolean",
                Description: "密码是否必须包含至少一个大写字母（A-Z）",
                Normalize: SystemSettingValidator.NormalizeBoolean,
                ValidationMessage: "必须为 true 或 false",
                Group: SystemSettingValidator.GroupSecurity,
                DisplayName: "密码要求包含大写字母",
                AllowedRange: "true / false",
                EffectiveTiming: "立即生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.PasswordRequireNonAlphanumeric,
                DefaultValue: "false",
                ValueType: "boolean",
                Description: "密码是否必须包含至少一个特殊符号",
                Normalize: SystemSettingValidator.NormalizeBoolean,
                ValidationMessage: "必须为 true 或 false",
                Group: SystemSettingValidator.GroupSecurity,
                DisplayName: "密码要求包含特殊字符",
                AllowedRange: "true / false",
                EffectiveTiming: "立即生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.LockoutMaxFailedAttempts,
                DefaultValue: "5",
                ValueType: "integer",
                Description: "连续登录密码错误达到该次数后自动锁定账号",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 3 and <= 20
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "最大连续失败次数须为 3 到 20 之间的整数",
                Group: SystemSettingValidator.GroupSecurity,
                DisplayName: "登录失败锁定阈值",
                AllowedRange: "3 - 20 次",
                EffectiveTiming: "下次登录失败校验生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.LockoutMinutes,
                DefaultValue: "15",
                ValueType: "integer",
                Description: "触发账号锁定后的自动锁定时长（分钟）",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 1440
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "锁定时长须为 1 到 1440 之间的整数（分钟）",
                Group: SystemSettingValidator.GroupSecurity,
                DisplayName: "账号锁定时长（分钟）",
                AllowedRange: "1 - 1440 分钟",
                EffectiveTiming: "下次触发锁定生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.SessionIdleTimeoutMinutes,
                DefaultValue: "30",
                ValueType: "integer",
                Description: "会话无操作空闲超时时长（分钟）",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 5 and <= 1440
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "空闲超时须为 5 到 1440 之间的整数（分钟）",
                Group: SystemSettingValidator.GroupSecurity,
                DisplayName: "会话空闲超时（分钟）",
                AllowedRange: "5 - 1440 分钟",
                EffectiveTiming: "活跃会话校验立即生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.SessionAbsoluteTimeoutHours,
                DefaultValue: "12",
                ValueType: "integer",
                Description: "单次登录会话的最长有效时长（小时），到期后须重新登录",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 168
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "绝对超时须为 1 到 168 之间的整数（小时）",
                Group: SystemSettingValidator.GroupSecurity,
                DisplayName: "会话绝对超时（小时）",
                AllowedRange: "1 - 168 小时",
                EffectiveTiming: "新建与校验会话生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.AdminIpAllowlist,
                DefaultValue: string.Empty,
                ValueType: "string",
                Description: "允许访问后台 API 的客户端 IP/CIDR 白名单（留空表示不限制，逗号分隔，最多 100 项）",
                Normalize: value => ClientNetworkHelper.TryNormalizeIpAllowlist(value, 100, out var normalized) ? normalized : null,
                ValidationMessage: "IP 白名单必须为逗号分隔的合法 IPv4/IPv6 或 CIDR（最多 100 项）",
                Group: SystemSettingValidator.GroupSecurity,
                DisplayName: "后台访问 IP 白名单",
                AllowedRange: "最多 100 个 IP / CIDR，留空不限制（保存时强制防自锁）",
                EffectiveTiming: "立即生效",
                IsPublic: false));

            // Logging collection group
            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.RequestLogMode,
                DefaultValue: SystemSettingValidator.DefaultRequestLogMode,
                ValueType: "string",
                Description: "HTTP 请求日志采集模式：off（关闭）、mutations_and_errors（写操作 + 4xx/5xx + 慢请求）、all（全部 API 请求）",
                Normalize: value => SystemSettingValidator.SupportedRequestLogModes.Contains(value) ? value.ToLowerInvariant() : null,
                ValidationMessage: "请求日志采集模式仅支持 off、mutations_and_errors 或 all",
                Group: SystemSettingValidator.GroupLogging,
                DisplayName: "请求日志采集模式",
                AllowedRange: "off / mutations_and_errors / all",
                EffectiveTiming: "立即生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.SlowRequestThresholdMs,
                DefaultValue: "1000",
                ValueType: "integer",
                Description: "超过该耗时（毫秒）的 API 请求将被标记为慢请求并强制记录",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var ms) && ms is >= 100 and <= 30000
                    ? ms.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "慢请求阈值须为 100 到 30000 之间的整数（毫秒）",
                Group: SystemSettingValidator.GroupLogging,
                DisplayName: "慢请求判定阈值（毫秒）",
                AllowedRange: "100 - 30000 毫秒",
                EffectiveTiming: "立即生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.DiffLogEnabled,
                DefaultValue: "true",
                ValueType: "boolean",
                Description: "是否自动采集业务与配置实体的字段级变更前后差异日志",
                Normalize: SystemSettingValidator.NormalizeBoolean,
                ValidationMessage: "差异日志开关必须为 true 或 false",
                Group: SystemSettingValidator.GroupLogging,
                DisplayName: "启用数据差异日志",
                AllowedRange: "true / false",
                EffectiveTiming: "立即生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.ExceptionLogRecord4xx,
                DefaultValue: "false",
                ValueType: "boolean",
                Description: "异常日志是否额外记录 4xx 业务/并发异常（默认仅记录 5xx 与后台未捕获异常）",
                Normalize: SystemSettingValidator.NormalizeBoolean,
                ValidationMessage: "必须为 true 或 false",
                Group: SystemSettingValidator.GroupLogging,
                DisplayName: "异常日志包含 4xx 错误",
                AllowedRange: "true / false",
                EffectiveTiming: "立即生效",
                IsPublic: false));

            // Data retention group
            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.RetentionCleanupEnabled,
                DefaultValue: "false",
                ValueType: "boolean",
                Description: "是否允许定时任务按以下保留天数自动清理历史数据（默认关闭，需显式开启）",
                Normalize: SystemSettingValidator.NormalizeBoolean,
                ValidationMessage: "定期清理开关必须为 true 或 false",
                Group: SystemSettingValidator.GroupRetention,
                DisplayName: "启用定期数据清理",
                AllowedRange: "true / false",
                EffectiveTiming: "下次定时任务执行生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.AuditRetentionDays,
                DefaultValue: "180",
                ValueType: "integer",
                Description: "审计日志保留天数（安全下限 30 天）",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 30 and <= 3650
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "审计日志保留天数须在 30 到 3650 天之间",
                Group: SystemSettingValidator.GroupRetention,
                DisplayName: "审计日志保留天数",
                AllowedRange: "30 - 3650 天",
                EffectiveTiming: "下次清理执行生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.LoginLogRetentionDays,
                DefaultValue: "180",
                ValueType: "integer",
                Description: "独立登录日志保留天数（安全下限 30 天）",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 30 and <= 3650
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "登录日志保留天数须在 30 到 3650 天之间",
                Group: SystemSettingValidator.GroupRetention,
                DisplayName: "登录日志保留天数",
                AllowedRange: "30 - 3650 天",
                EffectiveTiming: "下次清理执行生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.ExceptionLogRetentionDays,
                DefaultValue: "90",
                ValueType: "integer",
                Description: "异常日志保留天数（7 - 3650 天）",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 7 and <= 3650
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "异常日志保留天数须在 7 到 3650 天之间",
                Group: SystemSettingValidator.GroupRetention,
                DisplayName: "异常日志保留天数",
                AllowedRange: "7 - 3650 天",
                EffectiveTiming: "下次清理执行生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.DiffLogRetentionDays,
                DefaultValue: "90",
                ValueType: "integer",
                Description: "数据差异日志保留天数（7 - 3650 天）",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 7 and <= 3650
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "差异日志保留天数须在 7 到 3650 天之间",
                Group: SystemSettingValidator.GroupRetention,
                DisplayName: "差异日志保留天数",
                AllowedRange: "7 - 3650 天",
                EffectiveTiming: "下次清理执行生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.RequestLogRetentionDays,
                DefaultValue: "30",
                ValueType: "integer",
                Description: "HTTP 请求日志保留天数（3 - 365 天）",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 3 and <= 365
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "请求日志保留天数须在 3 到 365 天之间",
                Group: SystemSettingValidator.GroupRetention,
                DisplayName: "请求日志保留天数",
                AllowedRange: "3 - 365 天",
                EffectiveTiming: "下次清理执行生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.MessageLogRetentionDays,
                DefaultValue: "90",
                ValueType: "integer",
                Description: "消息投递日志保留天数（7 - 3650 天）",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 7 and <= 3650
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "消息日志保留天数须在 7 到 3650 天之间",
                Group: SystemSettingValidator.GroupRetention,
                DisplayName: "消息日志保留天数",
                AllowedRange: "7 - 3650 天",
                EffectiveTiming: "下次清理执行生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.EventLogRetentionDays,
                DefaultValue: "90",
                ValueType: "integer",
                Description: "集成事件与任务事件日志保留天数（7 - 3650 天）",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 7 and <= 3650
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "事件日志保留天数须在 7 到 3650 天之间",
                Group: SystemSettingValidator.GroupRetention,
                DisplayName: "事件日志保留天数",
                AllowedRange: "7 - 3650 天",
                EffectiveTiming: "下次清理执行生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.FileLogRetentionDays,
                DefaultValue: "90",
                ValueType: "integer",
                Description: "文件上传/预览/下载/清理日志保留天数（7 - 3650 天）",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 7 and <= 3650
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "文件日志保留天数须在 7 到 3650 天之间",
                Group: SystemSettingValidator.GroupRetention,
                DisplayName: "文件日志保留天数",
                AllowedRange: "7 - 3650 天",
                EffectiveTiming: "下次清理执行生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.RevokedSessionRetentionDays,
                DefaultValue: "30",
                ValueType: "integer",
                Description: "已撤销或已过期在线会话记录的保留天数（不清理活跃会话）",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 7 and <= 365
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "失效会话保留天数须在 7 到 365 天之间",
                Group: SystemSettingValidator.GroupRetention,
                DisplayName: "失效会话保留天数",
                AllowedRange: "7 - 365 天",
                EffectiveTiming: "下次清理执行生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.ReadNotificationRetentionDays,
                DefaultValue: "90",
                ValueType: "integer",
                Description: "仅清理已读站内通知的保留天数（绝不删除未读通知）",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 7 and <= 365
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "已读通知保留天数须在 7 到 365 天之间",
                Group: SystemSettingValidator.GroupRetention,
                DisplayName: "已读通知保留天数",
                AllowedRange: "7 - 365 天",
                EffectiveTiming: "下次清理执行生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.JobExecutionRetentionDays,
                DefaultValue: "90",
                ValueType: "integer",
                Description: "已完成/失败/取消的后台任务尝试记录保留天数",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 7 and <= 365
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "任务执行记录保留天数须在 7 到 365 天之间",
                Group: SystemSettingValidator.GroupRetention,
                DisplayName: "任务执行记录保留天数",
                AllowedRange: "7 - 365 天",
                EffectiveTiming: "下次清理执行生效",
                IsPublic: false));

            services.AddSingleton(new SettingDefinition(
                Key: SystemSettingValidator.MonitoringSampleRetentionDays,
                DefaultValue: "30",
                ValueType: "integer",
                Description: "监控中心已解决告警事件的保留天数",
                Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var n) && n is >= 7 and <= 365
                    ? n.ToString(CultureInfo.InvariantCulture)
                    : null,
                ValidationMessage: "已解决告警保留天数须在 7 到 365 天之间",
                Group: SystemSettingValidator.GroupRetention,
                DisplayName: "已解决告警保留天数",
                AllowedRange: "7 - 365 天",
                EffectiveTiming: "下次清理执行生效",
                IsPublic: false));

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
            services.AddScoped<ModuleStateService>();
            services.AddScoped<ModuleStateFilter>();
            services.AddScoped<IModulePreconditionCheck, PendingMigrationsPreconditionCheck>();
            services.AddSingleton<ModuleStartupReconciler>();
            services.AddHostedService(sp => sp.GetRequiredService<ModuleStartupReconciler>());

            // Cache Management services & system cache regions
            services.AddScoped<CacheManagementService>();
            services.AddScoped<ISecurityPolicyProvider, SecurityPolicyProvider>();
            services.AddScoped<DataRetentionService>();
            services.AddRecurringTaskHandler<DataRetentionRecurringHandler>();
            services.AddSingleton<ICacheRegionRegistration, ModuleStateCacheRegion>();
            services.AddSingleton<ICacheRegionRegistration, DictionariesCacheRegion>();
            services.AddSingleton<ICacheRegionRegistration, PublicBrandCacheRegion>();
            services.AddSingleton<ICacheRegionRegistration, SecurityPolicyCacheRegion>();

            // Online Session Management & deactivation hook
            services.AddScoped<UserSessionService>();
            services.AddScoped<IUserDeactivationHook, UserSessionDeactivationHook>();
            services.AddSingleton<ICacheRegionRegistration, AuthSessionsCacheRegion>();

            // First-Run Setup Wizard
            services.AddSingleton<SetupStateCache>();
            services.AddScoped<SetupWizardService>();
        },
        ConfigureModel: model =>
        {
            model.ApplyConfiguration(new DictionaryTypeConfiguration());
            model.ApplyConfiguration(new DictionaryItemConfiguration());
            model.ApplyConfiguration(new SystemSettingConfiguration());
            model.ApplyConfiguration(new SettingRevisionConfiguration());
            model.ApplyConfiguration(new NotificationConfiguration());
            model.ApplyConfiguration(new ModuleStateConfiguration());
        },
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
        Dependencies: ["core", "permissions", "audit"]);
}
