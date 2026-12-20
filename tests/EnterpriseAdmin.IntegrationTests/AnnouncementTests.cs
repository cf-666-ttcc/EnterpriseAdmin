using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.Announcements;
using EnterpriseAdmin.Api.Modules.Announcements.Dtos;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using EnterpriseAdmin.Api.Modules.Announcements.Jobs;
using EnterpriseAdmin.Api.Modules.Announcements.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.System.Controllers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class AnnouncementTests(ITestOutputHelper output)
{
    [PostgresFact]
    public Task F04AB_F03C_T07_Recipients_Read_Acknowledge_Withdraw() => RunAsync(true);

    [PostgresFact]
    public Task T09_TextOnly_WithoutStorage() => RunAsync(false);

    [PostgresFact]
    public async Task F04A_ChangedAudience_And_PartialDelivery_Retry()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");
        await using var db = app.CreateDb();
        var department = await db.Departments.SingleAsync(d => d.Code == "DEPT-A");
        var draft = new Draft("partial", "synthetic", new Audience(false, [department.Id], [], []), false, []);
        var save = await admin.PostAsJsonAsync("/api/v1/announcements", draft);
        Assert.Equal(HttpStatusCode.Created, save.StatusCode);
        var item = (await save.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementDto>())!;
        var path = $"/api/v1/announcements/{item.Id}";
        var initial = (await (await admin.PostAsync(path + "/preview", null)).Content.ReadFromJsonAsync<AudiencePreview>())!;
        db.Users.AddRange(Enumerable.Range(1, 101).Select(i => new ApplicationUser
        {
            Id = Guid.CreateVersion7(), UserName = $"delivery{i}", NormalizedUserName = $"DELIVERY{i}",
            DisplayName = "同名合成用户", DepartmentId = department.Id
        }));
        await db.SaveChangesAsync();
        var stale = await admin.PostAsJsonAsync(path + "/publish", new PublishInput(item.Version, initial.Digest));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.False(await db.Set<Recipient>().AnyAsync());
        Assert.False(await db.Jobs.AnyAsync(j => j.JobType == AnnouncementsModule.Delivery));
        var preview = (await (await admin.PostAsync(path + "/preview", null)).Content.ReadFromJsonAsync<AudiencePreview>())!;
        Assert.Equal(initial.Count + 101, preview.Count);
        var publish = await admin.PostAsJsonAsync(path + "/publish", new PublishInput(item.Version, preview.Digest));
        Assert.Equal(HttpStatusCode.Accepted, publish.StatusCode);
        var queuedJob = (await publish.Content.ReadFromJsonAsync<EnqueuedJobResponse>())!;
        Assert.Equal(queuedJob.StatusUrl, publish.Headers.Location?.OriginalString);
        var jobId = queuedJob.JobId;
        var job = await db.Jobs.SingleAsync(j => j.Id == jobId);
        await db.Users.Where(u => u.UserName == "delivery101").ExecuteUpdateAsync(s => s.SetProperty(u => u.DepartmentId, (Guid?)null));
        var saves = 0;
        app.AfterTransactionalSave = _ =>
        {
            if (++saves == 2) throw new OperationCanceledException("Interrupted during the second delivery transaction");
        };
        using (var scope = app.Services.CreateScope())
        {
            var delivery = scope.ServiceProvider.GetRequiredService<DeliveryService>();
            await Assert.ThrowsAsync<OperationCanceledException>(() => delivery.DeliverAsync(item.Id, job.Id, job.OwnerId, default));
        }
        app.AfterTransactionalSave = null;
        var delivered = db.Notifications.Where(n => n.EventKey == $"announcement:{item.Version}:inbox");
        var first = await delivered.Select(n => n.Id).ToArrayAsync();
        Assert.Equal(100, first.Length);
        Assert.Equal(100, await db.Set<Recipient>().CountAsync(r => r.DeliveredAtUtc != null));
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AnnouncementJobs>().RunDeliveryAsync(jobId, default);
        }
        Assert.Equal(100, await delivered.CountAsync(n => first.Contains(n.Id)));
        Assert.Equal(preview.Count, await delivered.CountAsync());
        Assert.Equal(preview.Count, await delivered.Select(n => n.RecipientId).Distinct().CountAsync());
        Assert.Equal(preview.Count, await db.Set<Recipient>().CountAsync(r => r.DeliveredAtUtc != null));
        await PostgresApp.WaitUntilAsync(() =>
            db.AuditEvents.AnyAsync(a => a.Action == "announcements.publish" && a.ResourceId == item.Id.ToString() && a.Outcome == "Success"));
        var audit = await db.AuditEvents.SingleAsync(a => a.Action == "announcements.publish" && a.ResourceId == item.Id.ToString() && a.Outcome == "Success");
        Assert.Equal("Success", audit.Outcome);
        var page1 = await admin.GetFromJsonAsync<ReceiptReport>(path + "/receipts?page=1&pageSize=100");
        var page2 = await admin.GetFromJsonAsync<ReceiptReport>(path + "/receipts?page=2&pageSize=100");
        var empty = await admin.GetFromJsonAsync<ReceiptReport>(path + "/receipts?page=3&pageSize=100");
        Assert.Equal(100, page1!.Items.Count);
        Assert.Equal(preview.Count - 100, page2!.Items.Count);
        Assert.Empty(empty!.Items);
        Assert.All(new[] { page1, page2, empty }, p => Assert.Equal((preview.Count, preview.Count), (p.Total, p.Delivered)));
        var expectedIds = await db.Set<Recipient>().OrderBy(r => r.Name).ThenBy(r => r.UserId).Select(r => r.UserId).ToListAsync();
        Assert.Equal(expectedIds, page1.Items.Concat(page2.Items).Select(r => r.UserId));
        output.WriteLine($"F04-B receipts={page1.Items.Count}/{page2.Items.Count}/{empty.Items.Count} total={empty.Total} auditJobId={jobId}");
        output.WriteLine($"F04-A batch delivery id={item.Id} version={item.Version} job={jobId} changedAudience=409 first=100 final={preview.Count} publishAudits=1");
    }

    [PostgresFact]
    public async Task F04B_Summaries_AuthorDetail_And_ScopedReceiptViewer()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");
        await using var db = app.CreateDb();
        const string path = "/api/v1/announcements";
        var draft = new Draft("同名公告", "synthetic", new Audience(true, [], [], []), true, []);
        for (var i = 0; i < 2; i++)
            (await admin.PostAsJsonAsync(path, draft)).EnsureSuccessStatusCode();
        var now = DateTime.UtcNow;
        await db.Set<Announcement>().ExecuteUpdateAsync(s => s.SetProperty(a => a.CreatedAtUtc, now));
        var ids = await db.Set<Announcement>().OrderByDescending(a => a.Id).Select(a => a.Id).ToListAsync();
        for (var page = 1; page <= 3; page++)
        {
            var list = await admin.GetFromJsonAsync<JsonElement>($"{path}?page={page}&pageSize=1");
            Assert.Equal(2, list.GetProperty("total").GetInt32());
            var rows = list.GetProperty("items");
            Assert.Equal(page == 3 ? 0 : 1, rows.GetArrayLength());
            if (page == 3) continue;
            Assert.Equal(ids[page - 1], rows[0].GetProperty("id").GetGuid());
            Assert.True(rows[0].GetProperty("canEdit").GetBoolean());
            foreach (var field in new[] { "body", "audience", "files" })
                Assert.False(rows[0].TryGetProperty(field, out _));
        }
        var detail = $"{path}/{ids[0]}";
        var preview = (await (await admin.PostAsync(detail + "/preview", null)).Content.ReadFromJsonAsync<AudiencePreview>())!;
        (await admin.PostAsJsonAsync(detail + "/publish", new PublishInput(preview.Version, preview.Digest))).EnsureSuccessStatusCode();
        var auditorRole = await db.Roles.SingleAsync(r => r.Name == "Auditor");
        var grant = new RolePermissionGrant { Id = Guid.CreateVersion7(), RoleId = auditorRole.Id,
            PermissionCode = AnnouncementsModule.Receipts, ScopeType = DataScopeType.Company };
        db.Add(grant);
        await db.SaveChangesAsync();
        using var viewer = await app.LoginAsync("auditor");
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync(detail)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync(detail + "/preview", null)).StatusCode);
        var listForViewer = await viewer.GetFromJsonAsync<JsonElement>(path);
        Assert.All(listForViewer.GetProperty("items").EnumerateArray(), r => Assert.False(r.GetProperty("canEdit").GetBoolean()));
        var report = await viewer.GetFromJsonAsync<ReceiptReport>(detail + "/receipts");
        Assert.Equal(preview.Count, report!.Total);
        var department = (await db.Set<Announcement>().SingleAsync(a => a.Id == ids[0])).DepartmentId;
        Assert.NotNull(department);
        grant.ScopeType = DataScopeType.SpecificDepartments;
        grant.SpecificDepartmentIdsJson = JsonSerializer.Serialize(new[] { department });
        await db.SaveChangesAsync();
        var narrowed = await viewer.GetFromJsonAsync<ReceiptReport>(detail + "/receipts?pageSize=1");
        var expected = await db.Set<Recipient>().CountAsync(r => r.DepartmentId == department);
        Assert.InRange(expected, 1, preview.Count - 1);
        Assert.Equal(expected, narrowed!.Total);
        Assert.Single(narrowed.Items);
        output.WriteLine($"F04-B summaries=1/1/0 managerDetail=403 receipts={report.Total} scoped={expected}");
    }

    private async Task RunAsync(bool withFiles)
    {
        await using var app = new PostgresApp { DisableFileStorage = !withFiles };
        using var admin = await app.LoginAsync("sysadmin");
        using var reader = await app.LoginAsync("emp.a");
        using var outsider = await app.LoginAsync("auditor");
        await using var db = app.CreateDb();
        var user = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        var role = await db.Roles.SingleAsync(r => r.Name == "Employee");
        var files = new List<Guid>();
        if (withFiles)
        {
            using var content = new MultipartFormDataContent();
            content.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("synthetic")), "file", "note.txt");
            var upload = await admin.PostAsync("/api/v1/files?purpose=announcement", content);
            files.Add((await upload.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<StoredFileDto>())!.Id);
        }
        else Assert.Null(app.Services.GetService<IFileStorage>());
        var draft = new Draft("公告已撤回", "synthetic", new Audience(false, [], [], []), true, files.ToArray());
        var save = await admin.PostAsJsonAsync("/api/v1/announcements", draft);
        Assert.Equal(HttpStatusCode.Created, save.StatusCode);
        var item = (await save.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementDto>())!;
        var path = $"/api/v1/announcements/{item.Id}";
        Assert.Equal(path, save.Headers.Location?.AbsolutePath);
        Assert.Equal(item.Body, (await admin.GetFromJsonAsync<AnnouncementDto>(path))!.Body);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync(path)).StatusCode);
        var personal = $"/api/v1/me/announcements/{item.Id}";
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsync(path + "/preview", null)).StatusCode);
        var edit = await admin.PatchAsJsonAsync(path, draft with
        {
            Version = item.Version, Audience = new Audience(false, [user.DepartmentId!.Value], [role.Id], [user.Id])
        });
        item = (await edit.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementDto>())!;
        var preview = await admin.PostAsync(path + "/preview", null);
        var audience = (await preview.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AudiencePreview>())!;
        var active = db.Users.Where(u => u.IsActive);
        var expected = await active.Where(u => u.DepartmentId == user.DepartmentId).Select(u => u.Id)
            .Union(from u in active join ur in db.UserRoles on u.Id equals ur.UserId
                   where ur.RoleId == role.Id select u.Id).Order().ToArrayAsync();
        Assert.Equal(expected.Length, audience.Count);
        Assert.Equal(item.Body, audience.Body);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync(path + "/publish",
            new PublishInput(item.Version, "stale"))).StatusCode);
        var publish = await admin.PostAsJsonAsync(path + "/publish", new PublishInput(item.Version, audience.Digest));
        Assert.Equal(HttpStatusCode.Accepted, publish.StatusCode);
        var queuedJob = (await publish.Content.ReadFromJsonAsync<EnqueuedJobResponse>())!;
        Assert.Equal(queuedJob.StatusUrl, publish.Headers.Location?.OriginalString);
        var jobId = queuedJob.JobId;
        Assert.Equal(expected, await db.Set<Recipient>().Where(r => r.AnnouncementId == item.Id)
            .Select(r => r.UserId).Order().ToArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync(personal)).StatusCode);
        using var scope = app.Services.CreateScope();
        var announcementJobs = scope.ServiceProvider.GetRequiredService<AnnouncementJobs>();
        await announcementJobs.RunDeliveryAsync(jobId, default);
        var deliveryService = scope.ServiceProvider.GetRequiredService<DeliveryService>();
        var job = await db.Jobs.SingleAsync(j => j.Id == jobId);
        await deliveryService.DeliverAsync(item.Id, job.Id, job.OwnerId, default);
        Assert.Equal(expected, await db.Notifications.Where(n => n.EventKey == $"announcement:{item.Version}:inbox")
            .Select(n => n.RecipientId).Order().ToArrayAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(personal)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.GetAsync(path + "/receipts")).StatusCode);
        const string inboxUrl = "/api/v1/notifications";
        var delivered = Assert.Single((await reader.GetFromJsonAsync<PagedResult<NotificationDto>>(inboxUrl))!.Items,
            n => n.LinkUrl == $"/notifications?announcement={item.Id}");
        Assert.Equal(draft.Title, delivered.Title);
        Assert.Null(delivered.MessageKey);
        Assert.Empty(delivered.MessageParams);
        Assert.True(delivered.PendingAcknowledgement);
        var read = await reader.PostAsync($"/api/v1/notifications/read-all?before={DateTime.UtcNow:O}", null);
        read.EnsureSuccessStatusCode();
        var count = await reader.GetFromJsonAsync<UnreadCountDto>("/api/v1/notifications/unread-count");
        Assert.Equal((0, 1), (count!.Count, count.PendingAcknowledgement));
        var detail = await reader.GetFromJsonAsync<PersonalAnnouncement>(personal);
        Assert.Equal("synthetic", detail!.Body);
        var ackUrl = $"{personal}/acknowledge?versionId={item.Version}";
        var ack = await reader.PostAsync(ackUrl, null);
        var first = await ack.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<DateTime>();
        Assert.Equal(first, await (await reader.PostAsync(ackUrl, null)).Content.ReadFromJsonAsync<DateTime>());
        var link = $"{personal}/files/{files.FirstOrDefault()}";
        if (withFiles)
        {
            Assert.Equal("synthetic", await reader.GetStringAsync(link));
            Assert.Equal(HttpStatusCode.NotFound, (await outsider.GetAsync(link)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/files/{files[0]}/download")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/files/{files[0]}/preview")).StatusCode);
            Assert.Equal(1, await db.FileLinks.CountAsync(l => l.FileId == files[0]));
        }
        var withdraw = await admin.PostAsync($"{path}/withdraw?versionId={item.Version}", null);
        withdraw.EnsureSuccessStatusCode();
        var withdrawn = Assert.Single((await reader.GetFromJsonAsync<PagedResult<NotificationDto>>(inboxUrl))!.Items,
            n => n.Id == delivered.Id);
        Assert.Equal("announcement.withdrawn", withdrawn.MessageKey);
        Assert.Empty(withdrawn.Title);
        Assert.Empty(withdrawn.MessageParams);
        Assert.Null(withdrawn.LinkUrl);
        Assert.True(withdrawn.IsRead);
        Assert.False(withdrawn.PendingAcknowledgement);
        Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync(personal)).StatusCode);
        if (withFiles)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await reader.GetAsync(link)).StatusCode);
            Assert.False(await db.FileLinks.AnyAsync(l => l.FileId == files[0]));
        }
        await scope.ServiceProvider.GetRequiredService<IInbox>().DeleteExpiredAsync(DateTime.UtcNow.AddDays(1), default);
        var report = await admin.GetFromJsonAsync<ReceiptReport>(path + "/receipts");
        Assert.Equal((expected.Length, expected.Length, 1, 1), (report!.Total, report.Delivered, report.Read, report.Acknowledged));
        await PostgresApp.WaitUntilAsync(async () =>
        {
            var recorded = await db.AuditEvents.AsNoTracking()
                .Where(a => a.ResourceId == item.Id.ToString() && a.Outcome == "Success")
                .Select(a => a.Action)
                .ToListAsync();
            return recorded.Contains("announcements.withdraw") && recorded.Contains("announcements.acknowledge");
        });
        var events = await db.AuditEvents.AsNoTracking()
            .Where(a => a.ResourceId == item.Id.ToString() && a.Outcome == "Success")
            .Select(a => a.Action)
            .ToListAsync();
        Assert.Contains("announcements.withdraw", events);
        Assert.Contains("announcements.acknowledge", events);
        output.WriteLine($"F04 storage={withFiles} id={item.Id} version={item.Version} job={jobId} union={expected.Length} delivered={report.Delivered} read=1 pendingBeforeAck=1 acknowledged=1 first={first:O} file={files.FirstOrDefault()} revoked=404 events={string.Join(",", events)}");
    }
}
