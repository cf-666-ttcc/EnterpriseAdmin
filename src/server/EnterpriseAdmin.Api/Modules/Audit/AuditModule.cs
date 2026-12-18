using EnterpriseAdmin.Api.Modules.Audit.Jobs;
using EnterpriseAdmin.Api.Modules.Audit.Persistence;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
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
        RegisterServices: services =>
        {
            services.AddHttpContextAccessor();
            services.AddScoped<IAuditWriter, AuditWriter>();
            services.AddScoped<ILoginLogWriter, LoginLogWriter>();
            services.AddScoped<AuditTraceService>();
            services.AddScoped<AuditExportJob>();
            services.AddJobResultAccess<AuditExportJob>(AuditExportJob.JobType);
            services.AddJobRetryDispatcher<AuditExportJob>(AuditExportJob.JobType);
        },
        ConfigureModel: model =>
        {
            model.ApplyConfiguration(new AuditEventConfiguration());
            model.ApplyConfiguration(new LoginLogConfiguration());
        },
        BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SYSTEMADMIN"] = ["menu.audit", "btn.audit.export", "menu.login_logs"],
            ["AUDITOR"] = ["menu.audit", "btn.audit.export", "menu.login_logs"]
        },
        AuditMetadataKeys: ["failureCode", "reason", "departmentId", "fileId", "jobType"],
        IsRequired: true,
        Dependencies: ["core"],
        JobTypes: [AuditExportJob.JobType]);
}
