using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.Files;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Persistence;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs;

public static class JobsModule
{
    public const string ModuleKey = "jobs";
    public const string FilesManage = FilesModule.FilesManage;
    public const string RecurringManage = "jobs.recurring.manage";

    public static readonly ModuleManifest Manifest = new(
        Key: "jobs",
        DisplayName: "后台任务",
        Permissions:
        [
            new(RecurringManage, "jobs", "recurring_manage", "管理定时任务", false),
        ],
        Menus:
        [
            new("menu.jobs", MenuType.Menu, "任务中心", null, "/jobs", "JobsPage", "CloudSyncOutlined", null, 30, IsVisible: true, IsPublic: true),
            new("menu.recurring_jobs", MenuType.Menu, "定时任务", null, "/jobs/recurring", "RecurringJobsPage", "ClockCircleOutlined", RecurringManage, 35),
        ],

BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SYSTEMADMIN"] = ["menu.recurring_jobs"]
        },
        AuditMetadataKeys: ["jobId", "jobType", "taskKey", "templateKey", "retryGeneration", "executionId", "originalTraceId"],
        IsRequired: true,
        Dependencies: ["core", "system", "audit", "organization", "files"],
        WorkbenchCardKeys: ["recent-jobs"],
        JobTypes: [AuditExportContract.JobType]);
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddOptions<ExportsOptions>()
            .BindConfiguration(ExportsOptions.SectionName)
            .PostConfigure(options =>
            {
                options.RetentionDays = Math.Clamp(options.RetentionDays, ExportsOptions.MinDays, ExportsOptions.MaxDays);
                options.MaxRows = Math.Clamp(options.MaxRows, 100, 50000);
            })
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton(sp => sp.GetRequiredService<IOptions<ExportsOptions>>().Value.RetentionSetting());
        services.AddOptions<RetentionOptions>().BindConfiguration("Retention").ValidateDataAnnotations().ValidateOnStart();
        services.AddScoped<UserJobDispatcher>();
        services.AddScoped<IDataRetentionStore, EfJobDataRetentionStore>();
        services.AddScoped<AuditExportJob>();
        services.AddScoped<IAuditExportEnqueuer, AuditExportEnqueuer>();
        services.AddJobResultAccess<AuditExportJob>(AuditExportContract.JobType);
        services.AddJobRetryDispatcher<AuditExportJob>(AuditExportContract.JobType);
        services.AddScoped<JobExecutionHelper>();
        services.AddScoped<JobsApplicationService>();
        services.AddScoped<AuditJobTraceReader>();
        services.AddScoped<IAuditJobTraceReader>(sp => sp.GetRequiredService<AuditJobTraceReader>());
        services.AddScoped<IAuditTraceProvider>(sp => sp.GetRequiredService<AuditJobTraceReader>());
        services.AddScoped<MaintenanceJobs>();
        services.AddRecurringTaskHandler<MaintenanceCleanupRecurringHandler>();
        services.AddRecurringTaskHandler<MaintenanceRetentionRecurringHandler>();
        services.AddRecurringTaskHandler<DataRetentionRecurringHandler>();
        services.AddScoped<RecurringTaskExecutor>();
        services.AddScoped<RecurringTaskService>();
        services.AddSingleton<RecurringJobsRegistrar>();
        services.AddHostedService(sp => sp.GetRequiredService<RecurringJobsRegistrar>());
        services.AddScoped<FileCenterService>();
        services.AddScoped<IFileReferences, FileReferences>();
        services.AddScoped<ISystemBrandFileAccess, EfSystemBrandFileAccess>();
        services.AddScoped<IFileStorageStatisticsReader, EfFileStorageStatisticsReader>();
        services.AddScoped<IAvatarFileManager, EfAvatarFileManager>();
        services.AddSingleton<IFileStorage, LocalFileStorage>();
    }

    public static void ConfigureModel(ModelBuilder model)
    {
        model.ApplyConfiguration(new StoredFileConfiguration());
        model.ApplyConfiguration(new FileLinkConfiguration());
        model.ApplyConfiguration(new BackgroundJobConfiguration());
        model.ApplyConfiguration(new JobExecutionConfiguration());
        model.ApplyConfiguration(new RecurringTaskConfiguration());
    }
}
