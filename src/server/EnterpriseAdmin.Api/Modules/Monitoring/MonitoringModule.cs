using System.Globalization;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Monitoring.Persistence;
using EnterpriseAdmin.Api.Modules.Monitoring.Services;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Monitoring;

public static class MonitoringModule
{
    public const string ModuleKey = "monitoring";

    public const string Read = "monitoring.read";
    public const string AlertsHandle = "alerts.handle";
    public const string AlertsManage = "alerts.manage";

    public const string SettingGroup = "monitoring";
    public const string SettingSampleStaleSeconds = "MonitoringSampleStaleSeconds";
    public const string SettingHttpWindowSeconds = "MonitoringHttpWindowSeconds";
    public const string SettingLowTrafficMinSamples = "MonitoringLowTrafficMinSamples";

    /// <summary>
    /// F12 Operational Monitoring & In-App Alerting module.
    /// BuiltInRoleMenus omits non-admin roles so ordinary/custom roles are NOT automatically
    /// granted monitoring permissions; ProductionMenuInitializer binds default menus to SystemAdmin.
    /// </summary>
    public static readonly ModuleManifest Manifest = new(
        Key: ModuleKey,
        DisplayName: "系统监控与告警",
        Permissions:
        [
            new(Read, "monitoring", "read", "查看运行概况与告警摘要", false),
            new(AlertsHandle, "alerts", "handle", "确认与处置站内告警", false),
            new(AlertsManage, "alerts", "manage", "管理站内告警规则与阈值", false),
        ],
        Menus:
        [
            new("dir.operations", MenuType.Directory, "运行管理", null, null, null, "MonitorOutlined", null, 65),
            new("menu.monitoring", MenuType.Menu, "运行概况", "dir.operations", "/operations/monitoring", "MonitoringOverviewPage", "DashboardOutlined", Read, 10),
            new("menu.alerts", MenuType.Menu, "告警中心", "dir.operations", "/operations/alerts", "AlertsPage", "AlertOutlined", Read, 20),
            new("btn.alerts.handle", MenuType.Button, "确认告警", "menu.alerts", null, null, null, AlertsHandle, 10),
            new("btn.alerts.manage", MenuType.Button, "管理告警规则", "menu.alerts", null, null, null, AlertsManage, 20),
        ],
        BuiltInRoleMenus: null,
        AuditMetadataKeys:
        [
            "alertIncidentId",
            "alertRuleKey",
            "alertScope",
            "alertStatus",
            "alertRuleEnabled",
            "alertThreshold"
        ],
        IsRequired: false,
        Dependencies: ["core", "system", "jobs", "audit", "organization"]);
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddSingleton<MonitoringSnapshotStore>();
        services.AddScoped<MonitoringAlertEvaluator>();
        services.AddScoped<MonitoringSamplerService>();
        services.AddScoped<MonitoringQueryAndAlertService>();
        services.AddScoped<IDataRetentionStore, EfMonitoringDataRetentionStore>();
        services.AddRecurringTaskHandler<MonitoringEvaluationRecurringHandler>();

        // Reuse F09 system settings entry for configurable monitoring defaults (not production standards)
        services.AddSingleton(new SettingDefinition(
            Key: SettingSampleStaleSeconds,
            DefaultValue: "180",
            ValueType: "integer",
            Description: "监控采样超过该秒数未更新时标记为陈旧（可配置初值，非生产标准）",
            Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 30 and <= 3600
                ? seconds.ToString(CultureInfo.InvariantCulture)
                : null,
            ValidationMessage: "采样陈旧阈值必须为 30 到 3600 之间的整数（秒）",
            Group: SettingGroup,
            DisplayName: "采样陈旧判定阈值（秒）",
            AllowedRange: "30 - 3600 秒",
            EffectiveTiming: "立即生效",
            IsPublic: false,
            ModuleKey: ModuleKey));

        services.AddSingleton(new SettingDefinition(
            Key: SettingHttpWindowSeconds,
            DefaultValue: "300",
            ValueType: "integer",
            Description: "API 请求量、5xx 错误率与 P95 耗时统计的滑动观察窗口（可配置初值）",
            Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var seconds) && seconds is >= 60 and <= 900
                ? seconds.ToString(CultureInfo.InvariantCulture)
                : null,
            ValidationMessage: "API 观察窗口必须为 60 到 900 之间的整数（秒）",
            Group: SettingGroup,
            DisplayName: "API 性能观察窗口（秒）",
            AllowedRange: "60 - 900 秒",
            EffectiveTiming: "下次采样生效",
            IsPublic: false,
            ModuleKey: ModuleKey));

        services.AddSingleton(new SettingDefinition(
            Key: SettingLowTrafficMinSamples,
            DefaultValue: "20",
            ValueType: "integer",
            Description: "观察窗口内请求数低于此值时视为低流量样本不足，不触发错误率/延迟告警（可配置初值）",
            Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var count) && count is >= 1 and <= 10000
                ? count.ToString(CultureInfo.InvariantCulture)
                : null,
            ValidationMessage: "最小样本量必须为 1 到 10000 之间的整数",
            Group: SettingGroup,
            DisplayName: "API 告警最小样本量",
            AllowedRange: "1 - 10000 次请求",
            EffectiveTiming: "下次采样生效",
            IsPublic: false,
            ModuleKey: ModuleKey));
    }

    public static void ConfigureModel(ModelBuilder model)
    {
        model.ApplyConfiguration(new AlertRuleConfiguration());
        model.ApplyConfiguration(new AlertIncidentConfiguration());
    }
}
