using EnterpriseAdmin.Api.Modules.Announcements.Jobs;
using EnterpriseAdmin.Api.Modules.Announcements.Persistence;
using EnterpriseAdmin.Api.Modules.Announcements.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Contracts;

namespace EnterpriseAdmin.Api.Modules.Announcements;

public static class AnnouncementsModule
{
    public const string ModuleKey = "announcements";
    public const string Manage = "announcements.manage";
    public const string Publish = "announcements.publish";
    public const string Withdraw = "announcements.withdraw";
    public const string Receipts = "announcements.receipts";
    internal const string Purpose = "announcement";
    internal const string ScheduledResourceType = "Announcement";
    public const string Delivery = "announcements.deliver";
    public const string ScheduledPublish = "announcements.scheduled_publish";

    public static readonly ModuleManifest Manifest = new(
        Key: ModuleKey,
        DisplayName: "站内公告",
        Permissions:
        [
            new(Manage, "announcements", "manage", "编辑公告", true),
            new(Publish, "announcements", "publish", "发布公告", true),
            new(Withdraw, "announcements", "withdraw", "撤回公告", true),
            new(Receipts, "announcements", "receipts", "查看公告回执", true)
        ],
        Menus:
        [
            new("menu.announcements", MenuType.Menu, "公告管理", "dir.system", "/system/announcements", "AnnouncementsPage", "BellOutlined", null, 30),
            new("btn.announcements.manage", MenuType.Button, "编辑公告", "menu.announcements", null, null, null, Manage, 10),
            new("btn.announcements.publish", MenuType.Button, "发布公告", "menu.announcements", null, null, null, Publish, 20),
            new("btn.announcements.withdraw", MenuType.Button, "撤回公告", "menu.announcements", null, null, null, Withdraw, 30),
            new("btn.announcements.receipts", MenuType.Button, "查看回执", "menu.announcements", null, null, null, Receipts, 40)
        ],
        RegisterServices: services =>
        {
            services.AddScoped<AnnouncementService>();
            services.AddScoped<AnnouncementQueries>();
            services.AddScoped<DeliveryService>();
            services.AddScoped<INotificationReceipts, AnnouncementReceipts>();
            services.AddScoped<IScheduledResourceCallback, AnnouncementScheduleCallback>();
            services.AddSingleton(new FilePurpose(Purpose, "公告附件", null, FileCenterService.StagingRetentionHours, false));
            services.AddJobHandler<AnnouncementDelivery>(Delivery);
            services.AddJobHandler<ScheduledAnnouncementJobHandler>(ScheduledPublish);
            services.AddSingleton(new SchedulableJobSpec(
                JobType: ScheduledPublish,
                DisplayName: "公告预约发布",
                ModuleKey: ModuleKey,
                CurrentPayloadVersion: 1,
                SupportedPayloadVersions: [1],
                ExecutionIdentity: ScheduleExecutionIdentity.Owner,
                DefaultMisfirePolicy: ScheduleMisfirePolicy.Expire,
                SupportsOverlap: false,
                AllowManualCreate: false,
                Description: "到达预约时间后动态重算并固化受众、绑定附件并触发站内公告投递"));
        },
        ConfigureModel: model =>
        {
            model.ApplyConfiguration(new AnnouncementConfiguration());
            model.ApplyConfiguration(new RecipientConfiguration());
        },
        BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SYSTEMADMIN"] =
            [
                "menu.announcements",
                "btn.announcements.manage",
                "btn.announcements.publish",
                "btn.announcements.withdraw",
                "btn.announcements.receipts"
            ]
        },
        AuditMetadataKeys: ["recipientCount", "announcementVersion", "scheduleId", "scheduleRunId", "scheduledAtUtc", "timezone"],
        IsRequired: false,
        // Soft-depends on schedules & files only: immediate publish works when schedules is disabled,
        // and plain-text announcements work when files is disabled.
        Dependencies: ["system", "jobs", "audit", "permissions"],
        JobTypes: [Delivery, ScheduledPublish],
        WorkbenchCardKeys: ["recent-announcements", "pending-ack"]);

    internal static readonly string[] Operations = [Manage, Publish, Withdraw, Receipts];
}
