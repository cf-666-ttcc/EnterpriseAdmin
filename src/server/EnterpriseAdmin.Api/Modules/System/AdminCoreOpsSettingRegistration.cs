using System.Globalization;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.Api.Modules.System;

internal static class AdminCoreOpsSettingRegistration
{
    public static void Register(IServiceCollection services)
    {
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

    }
}
