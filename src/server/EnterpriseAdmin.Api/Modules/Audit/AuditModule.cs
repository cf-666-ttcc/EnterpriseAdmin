using EnterpriseAdmin.Api.Modules.Audit.Persistence;
using EnterpriseAdmin.Api.Modules.Audit.Services;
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
        ],
        RegisterServices: services =>
        {
            services.AddScoped<IAuditWriter, AuditWriter>();
            services.AddScoped<AuditTraceService>();
        },
        ConfigureModel: model =>
        {
            model.ApplyConfiguration(new AuditEventConfiguration());
            model.ApplyConfiguration(new LoginLogConfiguration());
        },
        BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["AUDITOR"] = ["menu.audit"]
        },
        AuditMetadataKeys: ["failureCode", "reason", "departmentId"],
        IsRequired: true,
        Dependencies: ["core"]);
}
