using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Application;
using EnterpriseAdmin.Api.Modules.Audit.Persistence;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Audit;

public static class AuditModule
{
    public const string Read = "audit.read";

    public static readonly ModuleManifest Manifest = new(
        Key: "audit",
        DisplayName: "审计日志",
        Permissions:
        [
            new(Read, "audit", "read", "查看审计日志", false),
        ],
        Menus:
        [
            new("menu.audit", MenuType.Menu, "审计日志", null, "/audit", "AuditLogPage", "FileSearchOutlined", Read, 60),
            new("btn.audit.export", MenuType.Button, "导出审计日志", "menu.audit", null, null, null, Read, 10),
            new("menu.login_logs", MenuType.Menu, "登录日志", null, "/audit/login-logs", "LoginLogsPage", "LoginOutlined", Read, 61),
        ],
        BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SYSTEMADMIN"] = ["menu.audit", "btn.audit.export", "menu.login_logs"],
            ["AUDITOR"] = ["menu.audit", "btn.audit.export", "menu.login_logs"]
        },
        AuditMetadataKeys: ["failureCode", "reason", "departmentId", "fileId", "jobType"],
        IsRequired: true,
        Dependencies: ["core"]);
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<IAuditWriter, AuditWriter>();
        services.AddScoped<IDataRetentionStore, EfAuditDataRetentionStore>();
        services.AddScoped<IAuditEventReader, EfAuditEventReader>();
        services.AddScoped<AuditEventQueries>();
        services.AddScoped<ILoginLogReader, EfLoginLogReader>();
        services.AddScoped<LoginLogQueries>();
        services.AddScoped<AuditTraceService>();
        services.AddScoped<ILoginLogWriter, LoginLogWriter>();
    }

    public static void ConfigureModel(ModelBuilder model)
    {
        model.ApplyConfiguration(new AuditEventConfiguration());
        model.ApplyConfiguration(new LoginLogConfiguration());
    }
}
