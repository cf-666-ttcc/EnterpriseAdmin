using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Modules.Announcements;
using EnterpriseAdmin.Api.Modules.Announcements.Dtos;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using EnterpriseAdmin.Api.Modules.Announcements.Jobs;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Controllers;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit.Abstractions;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class S3SchedulingAndAnnouncementsTests(ITestOutputHelper output)
{
    private static async Task<string?> ReadProblemCodeAsync(HttpResponseMessage response)
    {
        var doc = await response.Content.ReadFromJsonAsync<JsonElement>();
        return doc.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    private static async Task<ApplicationUser> CreateActiveUserAsync(
        PostgresApp app,
        string userName,
        string displayName,
        Guid departmentId,
        params string[] roles)
    {
        using var scope = app.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var user = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = userName,
            DisplayName = displayName,
            Email = $"{userName}@example.local",
            EmailConfirmed = true,
            DepartmentId = departmentId,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        var created = await userManager.CreateAsync(user, app.SeedPassword);
        Assert.True(created.Succeeded, string.Join("; ", created.Errors.Select(e => e.Description)));
        foreach (var role in roles)
        {
            var added = await userManager.AddToRoleAsync(user, role);
            Assert.True(added.Succeeded, string.Join("; ", added.Errors.Select(e => e.Description)));
        }
        return user;
    }

    [PostgresFact]
    public async Task V01_ScheduledAnnouncement_DynamicAudience_ReadAckWithdraw_AndCancelRace()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero));
        await using var app = new PostgresApp { CustomTimeProvider = clock };
        using var admin = await app.LoginAsync("sysadmin");
        await using var db = app.CreateDb();

        var hq = await db.Departments.SingleAsync(d => d.Code == "HQ");
        var deptA = await db.Departments.SingleAsync(d => d.Code == "DEPT-A");
        var deptB = await db.Departments.SingleAsync(d => d.Code == "DEPT-B");
        var empAUser = await db.Users.SingleAsync(u => u.UserName == "emp.a");

        // Create role R1 and synthetic users to prove dynamic execution-time recomputation + union deduplication
        using (var scope = app.Services.CreateScope())
        {
            var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
            var r1 = new ApplicationRole
            {
                Id = Guid.CreateVersion7(),
                Name = "V01Role",
                Description = "V01 dynamic audience role",
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
                UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
            };
            Assert.True((await roleManager.CreateAsync(r1)).Succeeded);
        }

        var roleR1 = await db.Roles.SingleAsync(r => r.Name == "V01Role");
        var moverIn = await CreateActiveUserAsync(app, "v01.mover.in", "调入员工", deptB.Id, "Employee");
        var moverOut = await CreateActiveUserAsync(app, "v01.mover.out", "调出员工", deptA.Id, "Employee");
        var overlapUser = await CreateActiveUserAsync(app, "v01.overlap", "重叠受众员工", deptA.Id, "Employee", "V01Role");
        var r1Only = await CreateActiveUserAsync(app, "v01.r1only", "角色受众员工", hq.Id, "Employee", "V01Role");

        var initialDeptAActiveIds = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.DepartmentId == deptA.Id)
            .Select(u => u.Id)
            .ToListAsync();
        var expectedPreviewIds = initialDeptAActiveIds
            .Concat([overlapUser.Id, r1Only.Id])
            .Distinct()
            .Order()
            .ToArray();

        // Upload announcement attachment
        using var uploadContent = new MultipartFormDataContent();
        uploadContent.Add(new ByteArrayContent(Encoding.UTF8.GetBytes("v01-attachment-body")), "file", "policy.txt");
        var uploadResp = await admin.PostAsync("/api/v1/files?purpose=announcement", uploadContent);
        var uploadedFile = (await uploadResp.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<StoredFileDto>())!;

        // Create draft: Dept A U Role R1 (users empty), requireAcknowledgement=true
        var draft = new Draft(
            Title: "V01 预约制度公告",
            Body: "请在规定时间内阅读并确认本公告。",
            Audience: new Audience(false, [deptA.Id], [roleR1.Id], []),
            RequireAcknowledgement: true,
            Files: [uploadedFile.Id],
            Summary: "V01 摘要");
        var createResp = await admin.PostAsJsonAsync("/api/v1/announcements", draft);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var announcement = (await createResp.Content.ReadFromJsonAsync<AnnouncementDto>())!;
        var annPath = $"/api/v1/announcements/{announcement.Id}";

        // Preview audience before scheduling
        var previewResp = await admin.PostAsync(annPath + "/preview", null);
        var preview = (await previewResp.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AudiencePreview>())!;
        Assert.False(string.IsNullOrWhiteSpace(preview.RuleSummary));
        Assert.False(preview.EmptyFilterWarning);
        // Overlapping user (in both Dept A and Role R1) is counted once
        Assert.Equal(expectedPreviewIds.Length, preview.Count);

        // Schedule for T_due = 09:00:00Z in Asia/Shanghai
        var dueUtc = new DateTime(2026, 12, 17, 9, 0, 0, DateTimeKind.Utc);
        var schedResp = await admin.PostAsJsonAsync(
            annPath + "/schedule",
            new ScheduleAnnouncementInput(announcement.Version, dueUtc, "Asia/Shanghai", dueUtc.AddHours(2)));
        var scheduled = (await schedResp.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementSummary>())!;
        Assert.Equal("Scheduled", scheduled.Status);
        Assert.False(string.IsNullOrWhiteSpace(scheduled.ScheduledJobId));
        Assert.Equal(dueUtc, scheduled.ScheduledAtUtc);
        Assert.Equal("Asia/Shanghai", scheduled.ScheduleTimezone);

        // BEFORE T_due: move moverIn into Dept A, move moverOut out of Dept A -> Dept B
        await db.Users.Where(u => u.Id == moverIn.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DepartmentId, deptA.Id));
        await db.Users.Where(u => u.Id == moverOut.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DepartmentId, deptB.Id));

        // Advance to T_due = 09:00:00Z -> trigger Hangfire scheduled publish + deliver
        clock.Advance(TimeSpan.FromHours(1));
        using (var scope = app.Services.CreateScope())
        {
            var annJobs = scope.ServiceProvider.GetRequiredService<AnnouncementJobs>();
            await annJobs.RunScheduledPublishAsync(announcement.Id, scheduled.Version, default);
        }

        // Verify dynamically recomputed & frozen recipients at T_due
        await using var verifyDb = app.CreateDb();
        var publishedEntity = await verifyDb.Set<Announcement>().AsNoTracking().SingleAsync(a => a.Id == announcement.Id);
        Assert.NotNull(publishedEntity.PublishedAtUtc);
        Assert.False(string.IsNullOrWhiteSpace(publishedEntity.ScheduledJobId));
        Assert.NotNull(publishedEntity.JobId);

        using (var scope = app.Services.CreateScope())
        {
            var annJobs = scope.ServiceProvider.GetRequiredService<AnnouncementJobs>();
            await annJobs.RunDeliveryAsync(publishedEntity.JobId!.Value, default);
        }

        var recipientIds = await verifyDb.Set<Recipient>().AsNoTracking()
            .Where(r => r.AnnouncementId == announcement.Id)
            .Select(r => r.UserId)
            .Order()
            .ToArrayAsync();
        var expectedIds = expectedPreviewIds
            .Where(id => id != moverOut.Id)
            .Append(moverIn.Id)
            .Distinct()
            .Order()
            .ToArray();
        Assert.Equal(expectedIds, recipientIds);
        Assert.Contains(moverIn.Id, recipientIds);
        Assert.DoesNotContain(moverOut.Id, recipientIds);

        // Overlap user received exactly 1 notification
        Assert.Equal(1, await verifyDb.Notifications.CountAsync(n =>
            n.RecipientId == overlapUser.Id && n.EventKey == $"announcement:{publishedEntity.Version}:inbox"));

        // Scheduled Hangfire invocation is recorded as a structured job event with its business correlation payload.
        var publishEvent = Assert.Single(await StructuredLogAssertions.WaitForEventLogsAsync(
            verifyDb,
            entry => entry.EventName == "announcements.scheduled_publish"
                && entry.PayloadJson != null
                && entry.PayloadJson.Contains(announcement.Id.ToString()),
            expectedCount: 1));
        Assert.Equal("Succeeded", publishEvent.Status);
        using (var payload = JsonDocument.Parse(publishEvent.PayloadJson!))
        {
            Assert.Equal(announcement.Id, payload.RootElement.GetProperty("announcementId").GetGuid());
            Assert.Equal(scheduled.Version, payload.RootElement.GetProperty("scheduledVersion").GetGuid());
        }

        // Changing org membership AFTER publish must NOT alter frozen recipients
        await verifyDb.Users.Where(u => u.Id == moverIn.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DepartmentId, deptB.Id));
        await verifyDb.Users.Where(u => u.Id == moverOut.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DepartmentId, deptA.Id));
        var postChangeRecipientIds = await verifyDb.Set<Recipient>().AsNoTracking()
            .Where(r => r.AnnouncementId == announcement.Id)
            .Select(r => r.UserId)
            .Order()
            .ToArrayAsync();
        Assert.Equal(expectedIds, postChangeRecipientIds);

        // Re-authenticate after the 1-hour clock jump exceeds the 30-minute session idle timeout.
        using var adminActive = await app.LoginAsync("sysadmin");
        using var empAActive = await app.LoginAsync("emp.a");
        using var auditorActive = await app.LoginAsync("auditor");

        // Recent announcements card endpoint (F07)
        var recentForEmpA = await empAActive.GetFromJsonAsync<List<RecentAnnouncementDto>>("/api/v1/me/announcements/recent?limit=5");
        Assert.Contains(recentForEmpA!, r => r.Id == announcement.Id && r.RequireAcknowledgement && r.AcknowledgedAtUtc is null);
        var recentForAuditor = await auditorActive.GetFromJsonAsync<List<RecentAnnouncementDto>>("/api/v1/me/announcements/recent?limit=5");
        Assert.DoesNotContain(recentForAuditor!, r => r.Id == announcement.Id);

        // Unauthorized user blocked from list, personal detail, attachment
        var personalPath = $"/api/v1/me/announcements/{announcement.Id}";
        var attachmentPath = $"{personalPath}/files/{uploadedFile.Id}";
        Assert.Equal(HttpStatusCode.Forbidden, (await auditorActive.GetAsync("/api/v1/announcements")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await auditorActive.GetAsync(personalPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await auditorActive.GetAsync(attachmentPath)).StatusCode);

        // Authorized user: read-all leaves pendingAcknowledgement unchanged; double ack preserves first timestamp
        (await empAActive.PostAsync($"/api/v1/notifications/read-all?before={clock.GetUtcNow().UtcDateTime.AddMinutes(1):O}", null))
            .EnsureSuccessStatusCode();
        var unreadAfterReadAll = await empAActive.GetFromJsonAsync<UnreadCountDto>("/api/v1/notifications/unread-count");
        Assert.Equal(0, unreadAfterReadAll!.Count);
        Assert.Equal(1, unreadAfterReadAll.PendingAcknowledgement);

        var opened = await empAActive.GetFromJsonAsync<PersonalAnnouncement>(personalPath);
        Assert.Equal(draft.Body, opened!.Body);
        Assert.Single(opened.Files, f => f.Id == uploadedFile.Id);
        Assert.Equal("v01-attachment-body", await empAActive.GetStringAsync(attachmentPath));

        var ackUrl = $"{personalPath}/acknowledge?versionId={publishedEntity.Version}";
        var ack1 = await (await empAActive.PostAsync(ackUrl, null)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<DateTime>();
        clock.Advance(TimeSpan.FromSeconds(15));
        var ack2 = await (await empAActive.PostAsync(ackUrl, null)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<DateTime>();
        Assert.Equal(ack1, ack2);

        // Cancel-schedule AFTER publish -> 409 ANNOUNCEMENT_ALREADY_PUBLISHED
        var cancelPublished = await adminActive.PostAsync($"{annPath}/cancel-schedule?versionId={publishedEntity.Version}", null);
        Assert.Equal(HttpStatusCode.Conflict, cancelPublished.StatusCode);
        Assert.Equal("ANNOUNCEMENT_ALREADY_PUBLISHED", await ReadProblemCodeAsync(cancelPublished));

        // Withdraw published announcement -> unread moverIn loses body/attachment & pending badge; receipts remain protected
        using var moverInClient = await app.LoginAsync("v01.mover.in");
        var beforeWithdrawUnread = await moverInClient.GetFromJsonAsync<UnreadCountDto>("/api/v1/notifications/unread-count");
        Assert.Equal(1, beforeWithdrawUnread!.PendingAcknowledgement);

        (await adminActive.PostAsync($"{annPath}/withdraw?versionId={publishedEntity.Version}", null)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, (await moverInClient.GetAsync(personalPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await moverInClient.GetAsync(attachmentPath)).StatusCode);
        var afterWithdrawUnread = await moverInClient.GetFromJsonAsync<UnreadCountDto>("/api/v1/notifications/unread-count");
        Assert.Equal(0, afterWithdrawUnread!.PendingAcknowledgement);

        Assert.Equal(HttpStatusCode.Forbidden, (await empAActive.GetAsync(annPath + "/receipts")).StatusCode);
        var report = await adminActive.GetFromJsonAsync<ReceiptReport>(annPath + "/receipts");
        Assert.Equal(expectedIds.Length, report!.Total);
        Assert.Equal(expectedIds.Length, report.Delivered);
        Assert.Equal(1, report.Acknowledged);
        Assert.Contains(report.Items, r => r.UserId == empAUser.Id && r.AcknowledgedAtUtc == ack1);

        // Separate scheduled announcement cancelled before T_due -> 0 jobs/recipients/notifications at T_due
        var draft2Resp = await adminActive.PostAsJsonAsync(
            "/api/v1/announcements",
            new Draft("V01 待取消预约", "取消后不发送", new Audience(false, [deptA.Id], [], []), false, []));
        var ann2 = (await draft2Resp.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementDto>())!;
        var due2 = clock.GetUtcNow().UtcDateTime.AddMinutes(20);
        var scheduleResponse = await adminActive.PostAsJsonAsync(
            $"/api/v1/announcements/{ann2.Id}/schedule",
            new ScheduleAnnouncementInput(ann2.Version, due2, "UTC"));
        Assert.True(scheduleResponse.IsSuccessStatusCode, await scheduleResponse.Content.ReadAsStringAsync());
        var sched2 = (await scheduleResponse.Content.ReadFromJsonAsync<AnnouncementSummary>())!;
        var cancelled2 = (await (await adminActive.PostAsync(
            $"/api/v1/announcements/{ann2.Id}/cancel-schedule?versionId={sched2.Version}", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementSummary>())!;
        Assert.Equal("Draft", cancelled2.Status);
        Assert.Null(cancelled2.ScheduledJobId);

        clock.Advance(TimeSpan.FromMinutes(25));
        using (var scope = app.Services.CreateScope())
        {
            var annJobs = scope.ServiceProvider.GetRequiredService<AnnouncementJobs>();
            await annJobs.RunScheduledPublishAsync(ann2.Id, sched2.Version, default);
        }
        Assert.Equal(0, await verifyDb.Set<Recipient>().CountAsync(r => r.AnnouncementId == ann2.Id));
        output.WriteLine($"V01 passed: dynamicRecipients={recipientIds.Length} ack={ack1:O} cancelled2=0-deliveries");
    }

    [PostgresFact]
    public async Task V02_ScheduledPublish_ConcurrencyIdempotency_AndImmediatePublish()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero));
        await using var app = new PostgresApp { CustomTimeProvider = clock };
        using var admin = await app.LoginAsync("sysadmin");
        using var empA = await app.LoginAsync("emp.a");

        await using var db = app.CreateDb();
        var deptA = await db.Departments.SingleAsync(d => d.Code == "DEPT-A");
        var deptB = await db.Departments.SingleAsync(d => d.Code == "DEPT-B");
        var expectedDeptRecipientCount = await db.Users.AsNoTracking()
            .CountAsync(u => u.IsActive && (u.DepartmentId == deptA.Id || u.DepartmentId == deptB.Id));

        // 1. Concurrent Hangfire scheduled-publish execution publishes and creates 1 delivery job once
        var draftResp = await admin.PostAsJsonAsync(
            "/api/v1/announcements",
            new Draft("V02 并发测试公告", "双实例并发触发只发一次", new Audience(false, [deptA.Id, deptB.Id], [], []), false, []));
        var ann = (await draftResp.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementDto>())!;
        var dueUtc = clock.GetUtcNow().UtcDateTime.AddMinutes(5);
        var scheduled = (await (await admin.PostAsJsonAsync(
            $"/api/v1/announcements/{ann.Id}/schedule",
            new ScheduleAnnouncementInput(ann.Version, dueUtc, "UTC"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementSummary>())!;

        clock.Advance(TimeSpan.FromMinutes(5));
        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task RunPublishAsync() => Task.Run(async () =>
        {
            await startGate.Task;
            using var scope = app.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AnnouncementJobs>()
                .RunScheduledPublishAsync(ann.Id, scheduled.Version, default);
        });
        var t1 = RunPublishAsync();
        var t2 = RunPublishAsync();
        startGate.SetResult();
        await Task.WhenAll(t1, t2);

        await using (var freshDb = app.CreateDb())
        {
            var entity = await freshDb.Set<Announcement>().AsNoTracking().SingleAsync(a => a.Id == ann.Id);
            Assert.NotNull(entity.PublishedAtUtc);
            Assert.NotNull(entity.JobId);
            var scheduledEvents = await StructuredLogAssertions.WaitForEventLogsAsync(
                freshDb,
                entry => entry.EventName == "announcements.scheduled_publish"
                    && entry.PayloadJson != null
                    && entry.PayloadJson.Contains(ann.Id.ToString()),
                expectedCount: 1);
            Assert.Contains(scheduledEvents, entry => entry.Status == "Succeeded");

            using var scope = app.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<AnnouncementJobs>().RunDeliveryAsync(entity.JobId.Value, default);
        }

        await using (var freshDb = app.CreateDb())
        {
            var entity = await freshDb.Set<Announcement>().AsNoTracking().SingleAsync(a => a.Id == ann.Id);
            var notifications = await freshDb.Notifications.AsNoTracking()
                .Where(n => n.EventKey == $"announcement:{entity.Version}:inbox")
                .ToListAsync();
            Assert.Equal(expectedDeptRecipientCount, notifications.Count);
            Assert.Equal(expectedDeptRecipientCount, notifications.Select(n => n.RecipientId).Distinct().Count());
        }

        // 2. Immediate publish + delivery + ack + withdraw
        var draft2 = (await (await admin.PostAsJsonAsync(
            "/api/v1/announcements",
            new Draft("V02 立即发布测试", "立即发布与签收闭环", new Audience(false, [deptA.Id], [], []), true, [])))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementDto>())!;
        var annPath = $"/api/v1/announcements/{draft2.Id}";
        var audPreview = (await (await admin.PostAsync(annPath + "/preview", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AudiencePreview>())!;
        var immPublish = await admin.PostAsJsonAsync(annPath + "/publish", new PublishInput(draft2.Version, audPreview.Digest));
        Assert.Equal(HttpStatusCode.Accepted, immPublish.StatusCode);
        var queuedJob = (await immPublish.Content.ReadFromJsonAsync<EnqueuedJobResponse>())!;
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<AnnouncementJobs>().RunDeliveryAsync(queuedJob.JobId, default);
        }

        var opened = await empA.GetFromJsonAsync<PersonalAnnouncement>($"/api/v1/me/announcements/{draft2.Id}");
        Assert.Equal("立即发布与签收闭环", opened!.Body);
        var ackedAt = await (await empA.PostAsync($"/api/v1/me/announcements/{draft2.Id}/acknowledge?versionId={draft2.Version}", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<DateTime>();
        Assert.NotEqual(default, ackedAt);
        (await admin.PostAsync($"{annPath}/withdraw?versionId={draft2.Version}", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await empA.GetAsync($"/api/v1/me/announcements/{draft2.Id}")).StatusCode);

        output.WriteLine("V02 scheduled publish concurrency + immediate publish passed.");
    }
}
