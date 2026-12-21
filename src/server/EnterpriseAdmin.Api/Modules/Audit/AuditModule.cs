using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.Audit.Application;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Filters;
using EnterpriseAdmin.Api.Modules.Audit.Persistence;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Audit;

public static class AuditModule
{
    public const string Read = "audit.read";

    public static readonly ModuleManifest Manifest = new(
        Key: "audit",
        DisplayName: "日志中心",
        Permissions:
        [
            new(Read, "audit", "read", "查看日志与审计记录", false),
        ],
        Menus:
        [
            new("dir.logs", MenuType.Directory, "日志中心", null, null, null, "AuditOutlined", null, 60),
            new("menu.login_logs", MenuType.Menu, "登录日志", "dir.logs", "/audit/login-logs", "LoginLogsPage", "LoginOutlined", Read, 10),
            new("menu.audit", MenuType.Menu, "操作日志", "dir.logs", "/audit", "AuditLogPage", "FileSearchOutlined", Read, 20),
            new("btn.audit.export", MenuType.Button, "导出审计日志", "menu.audit", null, null, null, Read, 10),
            new("menu.exception_logs", MenuType.Menu, "异常日志", "dir.logs", "/logs/exceptions", "ExceptionLogsPage", "BugOutlined", Read, 30),
            new("menu.diff_logs", MenuType.Menu, "差异日志", "dir.logs", "/logs/diffs", "DiffLogsPage", "DiffOutlined", Read, 40),
            new("menu.message_logs", MenuType.Menu, "消息日志", "dir.logs", "/logs/messages", "MessageLogsPage", "MailOutlined", Read, 50),
            new("menu.request_logs", MenuType.Menu, "请求日志", "dir.logs", "/logs/requests", "RequestLogsPage", "SendOutlined", Read, 60),
            new("menu.event_logs", MenuType.Menu, "事件日志", "dir.logs", "/logs/events", "EventLogsPage", "CloudSyncOutlined", Read, 70),
            new("menu.file_logs", MenuType.Menu, "文件日志", "dir.logs", "/logs/files", "FileLogsPage", "FileTextOutlined", Read, 80),
        ],
        BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SYSTEMADMIN"] =
            [
                "dir.logs", "menu.login_logs", "menu.audit", "btn.audit.export",
                "menu.exception_logs", "menu.diff_logs", "menu.message_logs",
                "menu.request_logs", "menu.event_logs", "menu.file_logs"
            ],
            ["AUDITOR"] =
            [
                "dir.logs", "menu.login_logs", "menu.audit", "btn.audit.export",
                "menu.exception_logs", "menu.diff_logs", "menu.message_logs",
                "menu.request_logs", "menu.event_logs", "menu.file_logs"
            ]
        },
        AuditMetadataKeys: ["failureCode", "reason", "departmentId", "fileId", "jobType"],
        IsRequired: true,
        Dependencies: ["core"]);

    public static void RegisterServices(IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddSingleton<LogIngestionChannel>();
        services.AddSingleton<ILogIngestionChannel>(sp => sp.GetRequiredService<LogIngestionChannel>());
        services.AddSingleton<IStructuredLogWriter, StructuredLogWriter>();
        services.AddSingleton<ILoggerProvider, ExceptionLogLoggerProvider>();
        services.AddHostedService<LogIngestionWorker>();
        services.AddScoped<IAuditWriter, AuditWriter>();
        services.AddScoped<AutoAuditActionFilter>();
        services.AddScoped<AutoFileLogFilter>();
        services.AddScoped<IDataRetentionStore, EfAuditDataRetentionStore>();
        services.AddScoped<IAuditEventReader, EfAuditEventReader>();
        services.AddScoped<AuditEventQueries>();
        services.AddScoped<ILoginLogReader, EfLoginLogReader>();
        services.AddScoped<LoginLogQueries>();
        services.AddScoped<IStructuredLogReader, EfStructuredLogReader>();
        services.AddScoped<StructuredLogQueries>();
        services.AddScoped<AuditTraceService>();
        services.AddScoped<ILoginLogWriter, LoginLogWriter>();
    }

    public static void ConfigureModel(ModelBuilder model)
    {
        model.ApplyConfiguration(new AuditEventConfiguration());
        model.ApplyConfiguration(new LoginLogConfiguration());
        model.ApplyConfiguration(new ExceptionLogConfiguration());
        model.ApplyConfiguration(new DataDiffLogConfiguration());
        model.ApplyConfiguration(new RequestLogConfiguration());
        model.ApplyConfiguration(new MessageLogConfiguration());
        model.ApplyConfiguration(new EventLogConfiguration());
        model.ApplyConfiguration(new FileLogConfiguration());
    }
}
