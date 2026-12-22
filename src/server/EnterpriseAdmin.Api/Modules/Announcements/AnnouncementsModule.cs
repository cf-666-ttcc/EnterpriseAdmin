using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Api.Modules.Announcements.Agents;
using EnterpriseAdmin.Api.Modules.Announcements.Jobs;
using EnterpriseAdmin.Api.Modules.Announcements.Persistence;
using EnterpriseAdmin.Api.Modules.Announcements.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Announcements;

public static class AnnouncementsModule
{
    public const string ModuleKey = "announcements";
    public const string Manage = "announcements.manage";
    public const string Publish = "announcements.publish";
    public const string Withdraw = "announcements.withdraw";
    public const string Receipts = "announcements.receipts";
    internal const string Purpose = "announcement";
    public const string Delivery = "announcements.deliver";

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
        AuditMetadataKeys: ["recipientCount", "announcementVersion", "scheduleRunId", "scheduledJobId", "scheduledAtUtc", "timezone"],
        IsRequired: false,
        Dependencies: ["system", "jobs", "permissions", "organization"],
        JobTypes: [Delivery],
        WorkbenchCardKeys: ["recent-announcements", "pending-ack"],
        Agent: new ModuleAgentSpec(
            Tools: AnnouncementsAgentToolProvider.DeclaredSpecs,
            DefaultAgentSlug: "ops-troubleshooter",
            AllowWriteToolsByDefault: true));

    internal static readonly string[] Operations = [Manage, Publish, Withdraw, Receipts];
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddScoped<AnnouncementService>();
        services.AddScoped<AnnouncementQueries>();
        services.AddScoped<DeliveryService>();
        services.AddScoped<AnnouncementJobs>();
        services.AddJobRetryDispatcher<AnnouncementDeliveryRetryDispatcher>(Delivery);
        services.AddScoped<INotificationReceipts, AnnouncementReceipts>();
        services.AddSingleton(new FilePurpose(Purpose, "公告附件", null, FileCenterService.StagingRetentionHours, false));
        services.AddScoped<AnnouncementsAgentTools>();
        services.AddAgentToolCatalogProvider<AnnouncementsAgentToolProvider>();
    }

    public static void ConfigureModel(ModelBuilder model)
    {
        model.ApplyConfiguration(new AnnouncementConfiguration());
        model.ApplyConfiguration(new RecipientConfiguration());
        model.ApplyConfiguration(new AnnouncementScheduleRunConfiguration());
    }
}
