using System.Net;
using System.Net.Http.Json;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Announcements.Jobs;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Controllers;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using EnterpriseAdmin.Api.Modules.Transfers.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class ModuleCompositionTests(ITestOutputHelper output)
{
    [PostgresFact]
    public async Task EnabledModules_ControlGrants_Files_Jobs_And_OrdinaryInbox()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");
        using var scope = app.Services.CreateScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AppDbContext>();
        var actor = await db.Users.SingleAsync(u => u.UserName == "sysadmin");
        var grants = await db.RolePermissionGrants.Where(g => g.Role.NormalizedName == "SYSTEMADMIN")
            .Select(g => g.PermissionCode).ToListAsync();
        var purposes = (await admin.GetFromJsonAsync<FilePurposesResponseDto>("/api/v1/files/purposes"))!.Purposes;
        var transfers = ModuleCatalog.All.Any(m => m.Key == "transfers");
        var announcements = ModuleCatalog.All.Any(m => m.Key == "announcements");
        Assert.Equal(transfers, purposes.Any(p => p.Purpose == "positions-csv"));
        Assert.Equal(announcements, purposes.Any(p => p.Purpose == "announcement"));
        Assert.Equal(transfers, services.GetServices<FailedSourceRetention>().Any());
        Assert.Equal(announcements, services.GetServices<INotificationReceipts>().Any());
        foreach (var code in new[] { "positions.import", "positions.export", "announcements.manage",
                     "announcements.publish", "announcements.withdraw", "announcements.receipts" })
        {
            var loaded = code.StartsWith("positions.", StringComparison.Ordinal) ? transfers : announcements;
            Assert.Equal(loaded, PermissionCatalog.AllCodes.Contains(code));
            Assert.Equal(loaded, grants.Contains(code));
            Assert.Equal(loaded, ModuleCatalog.AllMenus.Any(m => m.PermissionCode == code));
        }
        Assert.Equal(transfers, services.GetKeyedService<IJobResultAccess>("positions.export") != null);
        Assert.Equal(transfers, services.GetService<PositionsTransferJobs>() != null);
        Assert.Equal(announcements, services.GetService<AnnouncementJobs>() != null);

        var inbox = services.GetRequiredService<IInbox>();
        var id = inbox.Stage(new StageNotificationCommand(
            actor.Id, "合成通知", null, "/jobs", "ordinary-test", DateTime.UtcNow));
        var historical = new StoredFile
        {
            Id = Guid.CreateVersion7(),
            OwnerId = actor.Id,
            Purpose = announcements ? "unregistered" : "announcement",
            OriginalFileName = "history.png",
            StorageKey = $"{Guid.NewGuid():N}.png",
            ContentType = "image/png",
            CreatedAtUtc = DateTime.UtcNow
        };
        db.Files.Add(historical);
        await db.SaveChangesAsync();
        var file = Assert.Single((await admin.GetFromJsonAsync<PagedResult<FileListItemDto>>("/api/v1/files"))!.Items);
        Assert.False(file.CanDownload);
        Assert.False(file.CanPreview);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/files/{file.Id}/preview")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/files/{file.Id}/download")).StatusCode);
        var count = await admin.GetFromJsonAsync<UnreadCountDto>("/api/v1/notifications/unread-count");
        Assert.Equal((1, 0), (count!.Count, count.PendingAcknowledgement));
        var list = await admin.GetFromJsonAsync<PagedResult<NotificationDto>>("/api/v1/notifications");
        Assert.False(Assert.Single(list!.Items).PendingAcknowledgement);
        (await admin.PostAsync($"/api/v1/notifications/{id}/read", null)).EnsureSuccessStatusCode();
        await inbox.DeleteExpiredAsync(DateTime.UtcNow.AddDays(1), default);
        Assert.False(await db.Notifications.AnyAsync(n => n.Id == id));
        output.WriteLine($"transfers={transfers} announcements={announcements} adminGrants={grants.Count} unread=1 pending=0 cleaned=1 protected={file.Purpose}");
    }
}
