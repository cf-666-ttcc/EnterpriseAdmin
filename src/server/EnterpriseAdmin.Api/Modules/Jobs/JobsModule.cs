using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Persistence;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Jobs;

public static class JobsModule
{
    public static readonly ModuleManifest Manifest = new(
        Key: "jobs",
        DisplayName: "后台任务",
        Permissions: [],
        Menus:
        [
            new("menu.jobs", MenuType.Menu, "任务中心", null, "/jobs", "JobsPage", "CloudSyncOutlined", null, 30, IsVisible: true, IsPublic: true),
        ],
        RegisterServices: services =>
        {
            services.AddOptions<ExportsOptions>().BindConfiguration(ExportsOptions.SectionName)
                .PostConfigure(options =>
                {
                    options.RetentionDays = Math.Clamp(options.RetentionDays, ExportsOptions.MinDays, ExportsOptions.MaxDays);
                    options.MaxRows = Math.Clamp(options.MaxRows, 100, 50000);
                });
            services.AddSingleton(sp => sp.GetRequiredService<IOptions<ExportsOptions>>().Value.RetentionSetting());
            services.AddScoped<JobQueue>();
            services.AddSingleton<IFileStorage, LocalFileStorage>();
            services.AddHostedService<JobWorkerService>();
        },
        ConfigureModel: model =>
        {
            model.ApplyConfiguration(new StoredFileConfiguration());
            model.ApplyConfiguration(new BackgroundJobConfiguration());
        });
}
