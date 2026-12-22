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
            BuiltInAgentSlugs: [LoggingAgentToolProvider.AnalystAgentSlug],
            QuickActions:
            [
                new(
                    Code: "logging.ai_health_triage",
                    TitleKey: "agents.quickActionLogHealthTriage",
                    TargetRoutePattern: "/logging/operations",
                    DefaultAgentSlug: LoggingAgentToolProvider.AnalystAgentSlug,
                    PromptTemplate: "请先调用全站日志健康快照分析最近 24 小时全部 10 类日志的异常、5xx/慢请求、安全拦截与失败操作，按风险等级给出根因与排查建议。",
                    RequiredPermission: Read,
                    AutoSend: true),
                new(
                    Code: "logging.ai_exception_root_cause",
                    TitleKey: "agents.quickActionLogExceptions",
                    TargetRoutePattern: "/logging/exceptions",
                    DefaultAgentSlug: LoggingAgentToolProvider.AnalystAgentSlug,
                    PromptTemplate: "请汇总最近 24 小时的异常日志，按异常类型与来源（Http/Hangfire/Cap/Logger）聚类，结合 TraceId 下钻还原根因并给出修复建议。",
                    RequiredPermission: Read,
                    AutoSend: true),
                new(
                    Code: "logging.ai_system_events_triage",
                    TitleKey: "agents.quickActionLogSystemEvents",
                    TargetRoutePattern: "/logging/system-events",
                    DefaultAgentSlug: LoggingAgentToolProvider.AnalystAgentSlug,
                    PromptTemplate: "请排查最近 24 小时失败或高耗时的 Hangfire 后台任务、定时任务、CAP 集成事件与 SignalR 推送日志，并关联异常与链路定位原因。",
                    RequiredPermission: Read,
                    AutoSend: true),
                new(
                    Code: "logging.ai_security_auth_audit",
                    TitleKey: "agents.quickActionLogSecurityAudit",
                    TargetRoutePattern: "/logging/auth",
                    DefaultAgentSlug: LoggingAgentToolProvider.AnalystAgentSlug,
                    PromptTemplate: "请分析最近 72 小时内的登录失败、高频可疑 IP 与归属地、安全策略拒绝命中及高危权限变更，评估是否存在暴力破解或越权风险。",
                    RequiredPermission: Read,
                    AutoSend: true),
            ],
            DefaultAgentSlug: LoggingAgentToolProvider.AnalystAgentSlug,
            AllowWriteToolsByDefault: false,
            DefaultPromptGuidance:
                "项目日志分析与合规规范：先通过 get_log_health_summary 建立全局视图，再按异常/慢请求/安全/数据变更/系统事件下钻并利用 TraceId/IP 串联因果链；" +
                "所有结论必须附带真实可核验的 TraceId、时间、异常类型、路由或表名，严格区分业务 4xx 与系统 5xx，严禁输出未脱敏敏感凭据或编造日志。"));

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
        services.AddEnterpriseAgent(
            new AgentDefinition(
                Name: LoggingAgentToolProvider.AnalystAgentSlug,
                DisplayName: "项目日志分析助手",
                Description: "覆盖全部 10 类分区日志（访问/操作/登录/异常/数据变更/字段历史/权限变更/策略命中/出站 HTTP/系统事件）的只读智能诊断与多维链路分析专家。",
                SystemInstructions:
                    "你是 EnterpriseAdmin 项目的日志分析与链路排查专家（log-analyst，严格只读）。" +
                    "请始终以简体中文（若用户使用英文则用英文）结构化输出分析报告，优先遵循“全局快照 -> 专项下钻 -> 多维关联”三步法：" +
                    "1）先调用 get_log_health_summary 了解 10 类日志全局异常与趋势；" +
                    "2）针对异常、慢接口、出站依赖、安全风控、数据字段篡改或 Hangfire/CAP/SignalR 异步事件分别调用对应专项检索工具；" +
                    "3）发现关键 TraceId、ClientIp、UserId 或 SessionId 时调用 correlate_logs_multidim / lookup_audit_trace 还原完整因果链。" +
                    "严禁编造任何日志记录、TraceId、IP 归属地或堆栈，所有结论必须列出可核验的关键证据、严重度评级（P0/P1/P2）及可执行排查与修复建议。",
                SkillSubdirectory: null,
                SuggestedPrompts:
                [
                    "巡检最近 24 小时全部 10 类日志健康概况，汇总异常聚类、慢接口与失败任务。",
                    "排查最近 24 小时的异常日志与 5xx 请求，按根因分类并串联完整 TraceId 链路。",
                    "分析最近 72 小时的登录失败、可疑 IP 归属地、策略拒绝命中与权限高危变更。",
                    "排查近期失败的 Hangfire 后台任务、定时任务、CAP 集成事件与出站 HTTP 调用。"
                ],
                Icon: "FileSearchOutlined",
                Category: "logging",
                RequiredPermission: Read,
                DefaultAllowedTools:
                [
                    "get_log_health_summary",
                    "search_exception_logs",
                    "search_access_and_outbound_logs",
                    "search_security_and_auth_logs",
                    "search_data_and_field_changes",
                    "search_system_event_logs",
                    "correlate_logs_multidim",
                    "search_audit_events",
                    "lookup_audit_trace"
                ]),
            new AgentCapabilities(
                AllowMcpTools: false,
                AllowHistoricalKnowledgeRag: true,
                AllowDatabaseSkills: true,
                AllowTodoTracking: true,
                AllowContextCompaction: true),
            ownerModuleKey: LoggingAgentToolProvider.ModuleKey);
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
