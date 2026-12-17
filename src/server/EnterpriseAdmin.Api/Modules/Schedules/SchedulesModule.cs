using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Schedules.Configuration;
using EnterpriseAdmin.Api.Modules.Schedules.Persistence;
using EnterpriseAdmin.Api.Modules.Schedules.Services;

namespace EnterpriseAdmin.Api.Modules.Schedules;

public static class SchedulesModule
{
    public const string ModuleKey = "schedules";
    public const string Read = "schedules.read";
    public const string Manage = "schedules.manage";
    public const string Run = "schedules.run";

    public static readonly ModuleManifest Manifest = new(
        Key: ModuleKey,
        DisplayName: "定时计划",
        Permissions:
        [
            new(Read, "schedules", "read", "查看定时计划与执行记录", false),
            new(Manage, "schedules", "manage", "管理定时计划", false),
            new(Run, "schedules", "run", "手动触发或重试定时计划", false),
        ],
        Menus:
        [
            new("dir.operations", MenuType.Directory, "运行管理", null, null, null, "ScheduleOutlined", null, 55),
            new("menu.schedules", MenuType.Menu, "计划管理", "dir.operations", "/operations/schedules", "SchedulesPage", "ClockCircleOutlined", Read, 10),
            new("btn.schedules.manage", MenuType.Button, "管理计划", "menu.schedules", null, null, null, Manage, 10),
            new("btn.schedules.run", MenuType.Button, "触发执行", "menu.schedules", null, null, null, Run, 20),
        ],
        RegisterServices: services =>
        {
            services.AddOptions<SchedulerOptions>()
                .BindConfiguration(SchedulerOptions.SectionName)
                .ValidateDataAnnotations()
                .ValidateOnStart();
            services.AddSingleton<ScheduleProcessor>();
            services.AddHostedService<ScheduleWorkerService>();
            services.AddScoped<ScheduleService>();
            services.AddScoped<ScheduleRuntimeCoordinator>();
            services.AddScoped<IScheduleRegistrar>(sp => sp.GetRequiredService<ScheduleRuntimeCoordinator>());
            services.AddScoped<IScheduleRunLifecycle>(sp => sp.GetRequiredService<ScheduleRuntimeCoordinator>());
            services.AddScoped<IUserDeactivationHook>(sp => sp.GetRequiredService<ScheduleRuntimeCoordinator>());
        },
        ConfigureModel: model =>
        {
            model.ApplyConfiguration(new JobScheduleConfiguration());
            model.ApplyConfiguration(new ScheduleRunConfiguration());
        },
        BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SYSTEMADMIN"] =
            [
                "dir.operations",
                "menu.schedules",
                "btn.schedules.manage",
                "btn.schedules.run"
            ]
        },
        AuditMetadataKeys:
        [
            "scheduleId",
            "scheduleRunId",
            "newOwnerId",
            "previousOwnerId",
            "targetUserId",
            "triggerType",
            "requestKey",
            "retryOfRunId"
        ],
        IsRequired: false,
        Dependencies: ["core", "jobs", "system", "audit", "permissions"]);
}
