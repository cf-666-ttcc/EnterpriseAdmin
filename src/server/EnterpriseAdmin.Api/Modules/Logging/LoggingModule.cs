using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.Logging.Agents;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Queries;
using EnterpriseAdmin.Api.Modules.Logging.Collectors;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Categories;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Configurations;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.GeoIp;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Partitioning;
using EnterpriseAdmin.Api.Modules.Logging.Pipeline;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Http;

namespace EnterpriseAdmin.Api.Modules.Logging;

public static class LoggingModule
{
    public const string Read = "logging.read";
    public const string Export = "logging.export";

    public static readonly ModuleManifest Manifest = new(
        Key: "logging",
        DisplayName: "审计与日志追踪",
        Permissions:
        [
            new(Read, "logging", "read", "查看审计日志、安全策略与链路追踪", false),
            new(Export, "logging", "export", "导出操作日志与审计报表", false),
        ],
        Menus:
        [
            new("dir.logging", MenuType.Directory, "日志与追踪", null, null, null, "AuditOutlined", null, 60),
            new("menu.logging.correlation", MenuType.Menu, "链路追踪关联", "dir.logging", "/logging/correlation", "LogCorrelationPage", "NodeIndexOutlined", Read, 5),
            new("menu.logging.access", MenuType.Menu, "访问日志", "dir.logging", "/logging/access", "AccessLogsPage", "GlobalOutlined", Read, 10),
            new("menu.logging.operations", MenuType.Menu, "操作日志", "dir.logging", "/logging/operations", "OperationLogsPage", "FileSearchOutlined", Read, 20),
            new("btn.logging.operations.export", MenuType.Button, "导出操作日志", "menu.logging.operations", null, null, null, Export, 10),
            new("menu.logging.auth", MenuType.Menu, "登录日志", "dir.logging", "/logging/auth", "AuthLogsPage", "LoginOutlined", Read, 30),
            new("menu.logging.exceptions", MenuType.Menu, "异常日志", "dir.logging", "/logging/exceptions", "ExceptionLogsPage", "BugOutlined", Read, 40),
            new("menu.logging.data_changes", MenuType.Menu, "数据变更日志", "dir.logging", "/logging/data-changes", "DataChangeLogsPage", "DiffOutlined", Read, 50),
            new("menu.logging.field_changes", MenuType.Menu, "字段变更历史", "dir.logging", "/logging/field-changes", "FieldChangeLogsPage", "HistoryOutlined", Read, 60),
            new("menu.logging.permission_changes", MenuType.Menu, "权限变更日志", "dir.logging", "/logging/permission-changes", "PermissionChangeLogsPage", "SafetyCertificateOutlined", Read, 70),
            new("menu.logging.policy_hits", MenuType.Menu, "策略命中日志", "dir.logging", "/logging/policy-hits", "PolicyHitLogsPage", "SecurityScanOutlined", Read, 80),
            new("menu.logging.outbound_http", MenuType.Menu, "出站 HTTP 日志", "dir.logging", "/logging/outbound-http", "OutboundHttpLogsPage", "ApiOutlined", Read, 90),
            new("menu.logging.system_events", MenuType.Menu, "系统事件与消息日志", "dir.logging", "/logging/system-events", "SystemEventLogsPage", "ThunderboltOutlined", Read, 100),
        ],
        BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SYSTEMADMIN"] =
            [
                "dir.logging",
                "menu.logging.correlation",
                "menu.logging.access",
                "menu.logging.operations",
                "btn.logging.operations.export",
                "menu.logging.auth",
                "menu.logging.exceptions",
                "menu.logging.data_changes",
                "menu.logging.field_changes",
                "menu.logging.permission_changes",
                "menu.logging.policy_hits",
                "menu.logging.outbound_http",
                "menu.logging.system_events"
            ],
            ["AUDITOR"] =
            [
                "dir.logging",
                "menu.logging.correlation",
                "menu.logging.access",
                "menu.logging.operations",
                "btn.logging.operations.export",
                "menu.logging.auth",
                "menu.logging.exceptions",
                "menu.logging.data_changes",
                "menu.logging.field_changes",
                "menu.logging.permission_changes",
                "menu.logging.policy_hits",
                "menu.logging.outbound_http",
                "menu.logging.system_events"
            ]
        },
        AuditMetadataKeys: [],
        IsRequired: true,
        Dependencies: ["core", "permissions"],
        Agent: new ModuleAgentSpec(
            Tools: LoggingAgentToolProvider.DeclaredSpecs,
            QuickActions:
            [
                new(
                    Code: "logging.ai_analyze_anomalies",
                    TitleKey: "agents.quickActionAuditAnomalies",
                    TargetRoutePattern: "/logging/operations",
                    DefaultAgentSlug: "audit-compliance-analyst",
                    PromptTemplate: "请汇总最近 72 小时内所有 Denied 或 Failed 的操作与审计事件，识别异常模式、高频来源并给出合规整改建议。",
                    RequiredPermission: Read,
                    AutoSend: true),
            ],
            DefaultAgentSlug: "audit-compliance-analyst",
            DefaultPromptGuidance:
                "审计与日志追踪合规规范：回答审计追踪问题必须提供真实可核验的 Action、Outcome、TraceId 与发生时间；" +
                "重点标注 Denied/Failed 高频操作与越权/异常登录模式，严禁输出未脱敏敏感凭据或编造日志记录。"));

    public static void RegisterServices(IServiceCollection services)
    {
        services.AddHttpContextAccessor();

        // Runtime policy & resolvers
        services.AddSingleton<LogRuntimePolicyHolder>();
        services.AddSingleton<IIpLocationResolver, Ip2RegionLocationResolver>();
        services.AddSingleton<IOperationTitleResolver, DefaultOperationTitleResolver>();

        // Pluggable pipeline (Enrichers -> Filters -> Redactors -> Sinks)
        services.AddSingleton<ILogEnricher, HttpContextLogEnricher>();
        services.AddSingleton<ILogFilter, RuntimePolicyLogFilter>();
        services.AddSingleton<ILogRedactor, SensitiveLogRedactor>();
        services.AddSingleton<LogIngestionChannel>();
        services.AddSingleton<ILogPublisher, LogPipeline>();
        services.AddHostedService<LogIngestionWorker>();

        // Open/Closed category handlers (10 partitioned tables)
        services.AddSingleton<ILogCategoryHandler, AccessLogCategoryHandler>();
        services.AddSingleton<ILogCategoryHandler, OperationLogCategoryHandler>();
        services.AddSingleton<ILogCategoryHandler, AuthLogCategoryHandler>();
        services.AddSingleton<ILogCategoryHandler, ExceptionLogCategoryHandler>();
        services.AddSingleton<ILogCategoryHandler, DataChangeLogCategoryHandler>();
        services.AddSingleton<ILogCategoryHandler, FieldChangeLogCategoryHandler>();
        services.AddSingleton<ILogCategoryHandler, PermissionChangeLogCategoryHandler>();
        services.AddSingleton<ILogCategoryHandler, PolicyHitLogCategoryHandler>();
        services.AddSingleton<ILogCategoryHandler, OutboundHttpLogCategoryHandler>();
        services.AddSingleton<ILogCategoryHandler, SystemEventLogCategoryHandler>();
        services.AddSingleton<ILogSink, EfBatchLogSink>();

        // Partition management & startup bootstrap
        services.AddSingleton<LogPartitionManager>();
        services.AddHostedService<LogPartitionBootstrapService>();

        // Automatic collectors
        services.AddSingleton<EntityChangeLogInterceptor>();
        services.AddSingleton<IHttpMessageHandlerBuilderFilter, LoggingHttpMessageHandlerBuilderFilter>();
        services.AddSingleton<ILoggerProvider, LoggerExceptionCaptureProvider>();
        services.AddScoped<OperationLogActionFilter>();

        // Queries, correlation, export & data retention
        services.AddScoped<LogQueries>();
        services.AddScoped<ILoginHistoryReader>(sp => sp.GetRequiredService<LogQueries>());
        services.AddScoped<IOperationLogExportReader>(sp => sp.GetRequiredService<LogQueries>());
        services.AddScoped<LogCorrelationService>();
        services.AddScoped<IDataRetentionStore, LoggingDataRetentionStore>();
        services.AddScoped<LoggingAgentTools>();
        services.AddScoped<IAgentOpsLogReader>(sp => sp.GetRequiredService<LoggingAgentTools>());
        services.AddAgentToolCatalogProvider<LoggingAgentToolProvider>();
        services.AddAgentContextEnricher<LoggingAgentContextEnricher>();
    }

    public static void ConfigureModel(ModelBuilder model)
    {
        model.ApplyConfiguration(new AccessLogConfiguration());
        model.ApplyConfiguration(new OperationLogConfiguration());
        model.ApplyConfiguration(new AuthLogConfiguration());
        model.ApplyConfiguration(new ExceptionLogConfiguration());
        model.ApplyConfiguration(new DataChangeLogConfiguration());
        model.ApplyConfiguration(new FieldChangeLogConfiguration());
        model.ApplyConfiguration(new PermissionChangeLogConfiguration());
        model.ApplyConfiguration(new PolicyHitLogConfiguration());
        model.ApplyConfiguration(new OutboundHttpLogConfiguration());
        model.ApplyConfiguration(new SystemEventLogConfiguration());
    }
}
