using System.Threading.Channels;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Persistence;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Jobs;

public static class JobsModule
{
    public const string FilesManage = "files.manage";

    public static readonly ModuleManifest Manifest = new(
        Key: "jobs",
        DisplayName: "后台任务",
        Permissions:
        [
            new(FilesManage, "files", "manage", "查看文件存储容量与清理统计", false),
        ],
        Menus:
        [
            new("menu.jobs", MenuType.Menu, "任务中心", null, "/jobs", "JobsPage", "CloudSyncOutlined", null, 30, IsVisible: true, IsPublic: true),
            new("menu.files", MenuType.Menu, "我的文件", null, "/files", "FilesPage", "FolderOpenOutlined", null, 32, IsVisible: true, IsPublic: true),
        ],
        RegisterServices: services =>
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
            services.AddOptions<WorkerOptions>().BindConfiguration("Worker").ValidateDataAnnotations()
                .Validate(o => o.HeartbeatIntervalSeconds < o.LeaseDurationSeconds, "Heartbeat must precede lease expiry.")
                .ValidateOnStart();
            services.AddOptions<RetentionOptions>().BindConfiguration("Retention").ValidateDataAnnotations().ValidateOnStart();
            services.AddOptions<HostOptions>().Configure<IOptions<WorkerOptions>>((host, worker) =>
                host.ShutdownTimeout = TimeSpan.FromSeconds(worker.Value.ShutdownDrainSeconds + 10));
            services.AddSingleton<IJobWakeupSignal, JobWakeupSignal>();
            services.AddSingleton<JobProcessor>();
            services.AddScoped<JobQueue>();
            services.AddScoped<FileCenterService>();
            services.AddScoped<IFileReferences, FileReferences>();
            services.AddSingleton<IFileStorage, LocalFileStorage>();
            services.AddHostedService<JobWorkerService>();
            services.AddSingleton(Channel.CreateBounded<bool>(1));
            services.AddScoped<IOutboxWriter, OutboxWriter>();
            services.AddHostedService<OutboxDispatcherService>();
        },
        ConfigureModel: model =>
        {
            model.Entity<OutboxMessage>(entity =>
            {
                entity.ToTable("outbox_messages");
                entity.Property(m => m.EventType).HasMaxLength(128);
                entity.Property(m => m.PayloadJson).HasColumnType("jsonb");
                entity.Property(m => m.LeaseToken).IsConcurrencyToken();
                entity.HasIndex(m => new { m.AvailableAtUtc, m.Id }).HasFilter("\"ProcessedAtUtc\" IS NULL");
            });
            model.ApplyConfiguration(new StoredFileConfiguration());
            model.ApplyConfiguration(new FileLinkConfiguration());
            model.ApplyConfiguration(new BackgroundJobConfiguration());
            model.Entity<JobReceipt>(entity =>
            {
                entity.ToTable("job_receipts");
                entity.Property(r => r.JobType).HasMaxLength(64);
                entity.Property(r => r.DeduplicationKey).HasMaxLength(128);
                entity.HasIndex(r => new { r.OwnerId, r.JobType, r.DeduplicationKey }).IsUnique();
            });
        },
        AuditMetadataKeys: ["jobId", "jobType", "fileId", "fileName", "sizeBytes"],
        IsRequired: true,
        Dependencies: ["core", "system", "audit"]);
}
