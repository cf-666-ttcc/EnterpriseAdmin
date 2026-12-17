using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Modules.Announcements;
using EnterpriseAdmin.Api.Modules.Announcements.Dtos;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Schedules;
using EnterpriseAdmin.Api.Modules.Schedules.Dtos;
using EnterpriseAdmin.Api.Modules.Schedules.Entities;
using EnterpriseAdmin.Api.Modules.Schedules.Services;
using EnterpriseAdmin.Api.Modules.System.Controllers;
using EnterpriseAdmin.Api.Modules.Transfers;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Xunit.Abstractions;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class S3SchedulingAndAnnouncementsTests(ITestOutputHelper output)
{
    private static async Task<int> DrainJobsAsync(PostgresApp app)
    {
        var processor = app.Services.GetRequiredService<JobProcessor>();
        var count = 0;
        while (await processor.ProcessNextJobAsync(default))
        {
            count++;
        }
        return count;
    }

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
        using var empA = await app.LoginAsync("emp.a");
        using var auditor = await app.LoginAsync("auditor");
        await using var db = app.CreateDb();

        var hq = await db.Departments.SingleAsync(d => d.Code == "HQ");
        var deptA = await db.Departments.SingleAsync(d => d.Code == "DEPT-A");
        var deptB = await db.Departments.SingleAsync(d => d.Code == "DEPT-B");
        var expectedDeptRecipientCount = await db.Users.AsNoTracking()
            .CountAsync(u => u.IsActive && (u.DepartmentId == deptA.Id || u.DepartmentId == deptB.Id));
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
        Assert.NotNull(scheduled.ScheduleId);
        Assert.Equal(dueUtc, scheduled.ScheduledAtUtc);
        Assert.Equal("Asia/Shanghai", scheduled.ScheduleTimezone);

        // BEFORE T_due: move moverIn into Dept A, move moverOut out of Dept A -> Dept B
        await db.Users.Where(u => u.Id == moverIn.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DepartmentId, deptA.Id));
        await db.Users.Where(u => u.Id == moverOut.Id).ExecuteUpdateAsync(s => s.SetProperty(u => u.DepartmentId, deptB.Id));

        // Advance to 08:30Z (before T_due) -> verify ZERO sends
        clock.Advance(TimeSpan.FromMinutes(30));
        var scheduler = app.Services.GetRequiredService<ScheduleProcessor>();
        Assert.Equal(0, await scheduler.ScanDueAsync(default));
        Assert.Equal(0, await db.Set<Recipient>().CountAsync(r => r.AnnouncementId == announcement.Id));
        Assert.Equal(0, await db.Jobs.CountAsync(j => j.JobType == AnnouncementsModule.Delivery));

        // Advance to T_due = 09:00:00Z -> trigger schedule + execute scheduled_publish + deliver
        clock.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal(1, await scheduler.ScanDueAsync(default));
        Assert.Equal(2, await DrainJobsAsync(app));

        // Verify dynamically recomputed & frozen recipients at T_due
        await using var verifyDb = app.CreateDb();
        var publishedEntity = await verifyDb.Set<Announcement>().AsNoTracking().SingleAsync(a => a.Id == announcement.Id);
        Assert.NotNull(publishedEntity.PublishedAtUtc);
        Assert.NotNull(publishedEntity.ScheduleId);
        Assert.NotNull(publishedEntity.ScheduleRunId);
        Assert.NotNull(publishedEntity.JobId);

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

        // Trace audit contains scheduleId, scheduleRunId, jobId
        var pubAudit = await verifyDb.AuditEvents.AsNoTracking()
            .SingleAsync(a => a.Action == "announcements.scheduled_publish" && a.ResourceId == announcement.Id.ToString());
        using (var meta = JsonDocument.Parse(pubAudit.MetadataJson!))
        {
            Assert.Equal(publishedEntity.ScheduleId!.Value, meta.RootElement.GetProperty("scheduleId").GetGuid());
            Assert.Equal(publishedEntity.ScheduleRunId!.Value, meta.RootElement.GetProperty("scheduleRunId").GetGuid());
            Assert.Equal(publishedEntity.JobId!.Value, meta.RootElement.GetProperty("jobId").GetGuid());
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

        // Recent announcements card endpoint (F07)
        var recentForEmpA = await empA.GetFromJsonAsync<List<RecentAnnouncementDto>>("/api/v1/me/announcements/recent?limit=5");
        Assert.Contains(recentForEmpA!, r => r.Id == announcement.Id && r.RequireAcknowledgement && r.AcknowledgedAtUtc is null);
        var recentForAuditor = await auditor.GetFromJsonAsync<List<RecentAnnouncementDto>>("/api/v1/me/announcements/recent?limit=5");
        Assert.DoesNotContain(recentForAuditor!, r => r.Id == announcement.Id);

        // Unauthorized user blocked from list, personal detail, attachment
        var personalPath = $"/api/v1/me/announcements/{announcement.Id}";
        var attachmentPath = $"{personalPath}/files/{uploadedFile.Id}";
        Assert.Equal(HttpStatusCode.Forbidden, (await auditor.GetAsync("/api/v1/announcements")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await auditor.GetAsync(personalPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await auditor.GetAsync(attachmentPath)).StatusCode);

        // Authorized user: read-all leaves pendingAcknowledgement unchanged; double ack preserves first timestamp
        (await empA.PostAsync($"/api/v1/notifications/read-all?before={clock.GetUtcNow().UtcDateTime.AddMinutes(1):O}", null))
            .EnsureSuccessStatusCode();
        var unreadAfterReadAll = await empA.GetFromJsonAsync<UnreadCountDto>("/api/v1/notifications/unread-count");
        Assert.Equal(0, unreadAfterReadAll!.Count);
        Assert.Equal(1, unreadAfterReadAll.PendingAcknowledgement);

        var opened = await empA.GetFromJsonAsync<PersonalAnnouncement>(personalPath);
        Assert.Equal(draft.Body, opened!.Body);
        Assert.Single(opened.Files, f => f.Id == uploadedFile.Id);
        Assert.Equal("v01-attachment-body", await empA.GetStringAsync(attachmentPath));

        var ackUrl = $"{personalPath}/acknowledge?versionId={publishedEntity.Version}";
        var ack1 = await (await empA.PostAsync(ackUrl, null)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<DateTime>();
        clock.Advance(TimeSpan.FromSeconds(15));
        var ack2 = await (await empA.PostAsync(ackUrl, null)).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<DateTime>();
        Assert.Equal(ack1, ack2);

        // Cancel-schedule AFTER publish -> 409 ANNOUNCEMENT_ALREADY_PUBLISHED
        var cancelPublished = await admin.PostAsync($"{annPath}/cancel-schedule?versionId={publishedEntity.Version}", null);
        Assert.Equal(HttpStatusCode.Conflict, cancelPublished.StatusCode);
        Assert.Equal("ANNOUNCEMENT_ALREADY_PUBLISHED", await ReadProblemCodeAsync(cancelPublished));

        // Withdraw published announcement -> unread moverIn loses body/attachment & pending badge; receipts remain protected
        using var moverInClient = await app.LoginAsync("v01.mover.in");
        var beforeWithdrawUnread = await moverInClient.GetFromJsonAsync<UnreadCountDto>("/api/v1/notifications/unread-count");
        Assert.Equal(1, beforeWithdrawUnread!.PendingAcknowledgement);

        (await admin.PostAsync($"{annPath}/withdraw?versionId={publishedEntity.Version}", null)).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.NotFound, (await moverInClient.GetAsync(personalPath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await moverInClient.GetAsync(attachmentPath)).StatusCode);
        var afterWithdrawUnread = await moverInClient.GetFromJsonAsync<UnreadCountDto>("/api/v1/notifications/unread-count");
        Assert.Equal(0, afterWithdrawUnread!.PendingAcknowledgement);

        Assert.Equal(HttpStatusCode.Forbidden, (await empA.GetAsync(annPath + "/receipts")).StatusCode);
        var report = await admin.GetFromJsonAsync<ReceiptReport>(annPath + "/receipts");
        Assert.Equal(expectedIds.Length, report!.Total);
        Assert.Equal(expectedIds.Length, report.Delivered);
        Assert.Equal(1, report.Acknowledged);
        Assert.Contains(report.Items, r => r.UserId == empAUser.Id && r.AcknowledgedAtUtc == ack1);

        // Separate scheduled announcement cancelled before T_due -> 0 jobs/recipients/notifications at T_due
        var draft2Resp = await admin.PostAsJsonAsync(
            "/api/v1/announcements",
            new Draft("V01 待取消预约", "取消后不发送", new Audience(false, [deptA.Id], [], []), false, []));
        var ann2 = (await draft2Resp.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementDto>())!;
        var due2 = clock.GetUtcNow().UtcDateTime.AddMinutes(20);
        var sched2 = (await (await admin.PostAsJsonAsync(
            $"/api/v1/announcements/{ann2.Id}/schedule",
            new ScheduleAnnouncementInput(ann2.Version, due2, "UTC"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementSummary>())!;
        var cancelled2 = (await (await admin.PostAsync(
            $"/api/v1/announcements/{ann2.Id}/cancel-schedule?versionId={sched2.Version}", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementSummary>())!;
        Assert.Equal("Draft", cancelled2.Status);
        Assert.Null(cancelled2.ScheduleId);

        clock.Advance(TimeSpan.FromMinutes(25));
        Assert.Equal(0, await scheduler.ScanDueAsync(default));
        Assert.Equal(0, await verifyDb.Set<Recipient>().CountAsync(r => r.AnnouncementId == ann2.Id));
        output.WriteLine($"V01 passed: dynamicRecipients={recipientIds.Length} ack={ack1:O} cancelled2=0-deliveries");
    }

    [PostgresFact]
    public async Task V02_DualScopeConcurrency_PreCommitFault_AndPostCommitWakeupDropRecovery()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero));
        await using var app = new PostgresApp { CustomTimeProvider = clock };
        using var admin = await app.LoginAsync("sysadmin");

        await using var db = app.CreateDb();
        var deptA = await db.Departments.SingleAsync(d => d.Code == "DEPT-A");
        var deptB = await db.Departments.SingleAsync(d => d.Code == "DEPT-B");
        var expectedDeptRecipientCount = await db.Users.AsNoTracking()
            .CountAsync(u => u.IsActive && (u.DepartmentId == deptA.Id || u.DepartmentId == deptB.Id));

        // 1. Dual-scope concurrency at exact T_due
        var draftResp = await admin.PostAsJsonAsync(
            "/api/v1/announcements",
            new Draft("V02 并发测试公告", "双实例并发触发只发一次", new Audience(false, [deptA.Id, deptB.Id], [], []), false, []));
        var ann = (await draftResp.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementDto>())!;
        var dueUtc = clock.GetUtcNow().UtcDateTime.AddMinutes(5);
        var scheduled = (await (await admin.PostAsJsonAsync(
            $"/api/v1/announcements/{ann.Id}/schedule",
            new ScheduleAnnouncementInput(ann.Version, dueUtc, "UTC"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementSummary>())!;
        var scheduleId = scheduled.ScheduleId!.Value;

        clock.Advance(TimeSpan.FromMinutes(5));

        var startGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var processor = app.Services.GetRequiredService<ScheduleProcessor>();
        var scan1 = Task.Run(async () =>
        {
            await startGate.Task;
            return await processor.ScanDueAsync(default);
        });
        var scan2 = Task.Run(async () =>
        {
            await startGate.Task;
            return await processor.ScanDueAsync(default);
        });
        startGate.SetResult();
        var counts = await Task.WhenAll(scan1, scan2);
        Assert.Equal(1, counts.Sum());

        await using (var freshDb = app.CreateDb())
        {
            var runs = await freshDb.ScheduleRuns.AsNoTracking().Where(r => r.ScheduleId == scheduleId).ToListAsync();
            Assert.Single(runs);
            var jobs = await freshDb.Jobs.AsNoTracking().Where(j => j.ScheduleRunId == runs[0].Id).ToListAsync();
            Assert.Single(jobs);
        }

        // Drain jobs and verify exactly 1 notification per recipient; restart re-scan produces 0 duplicates
        Assert.Equal(2, await DrainJobsAsync(app));
        Assert.Equal(0, await processor.ScanDueAsync(default));

        await using (var freshDb = app.CreateDb())
        {
            var entity = await freshDb.Set<Announcement>().AsNoTracking().SingleAsync(a => a.Id == ann.Id);
            var notifications = await freshDb.Notifications.AsNoTracking()
                .Where(n => n.EventKey == $"announcement:{entity.Version}:inbox")
                .ToListAsync();
            Assert.Equal(expectedDeptRecipientCount, notifications.Count);
            Assert.Equal(expectedDeptRecipientCount, notifications.Select(n => n.RecipientId).Distinct().Count());
        }

        // 2. Pre-commit fault injection -> 0 runs, 0 jobs, NextRunAtUtc unchanged; clear fault -> succeeds once
        var cleanupDue = clock.GetUtcNow().UtcDateTime.AddMinutes(5);
        var cleanupCreate = await admin.PostAsJsonAsync(
            "/api/v1/schedules",
            new CreateScheduleRequest(
                Name: "V02 故障注入清理计划",
                JobType: FileCleanupJobHandler.JobType,
                PayloadVersion: 1,
                PayloadJson: "{}",
                ScheduleKind: "OneShot",
                CronExpression: null,
                OneShotAtUtc: cleanupDue,
                Timezone: "UTC",
                OwnerId: null,
                OverlapPolicy: "Skip",
                MisfirePolicy: "Skip"));
        var cleanupSched = (await cleanupCreate.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JobScheduleDto>())!;

        clock.Advance(TimeSpan.FromMinutes(5));
        app.AfterTransactionalSave = _ => throw new OperationCanceledException("Injected pre-commit crash");
        await Assert.ThrowsAsync<OperationCanceledException>(() => processor.ScanDueAsync(default));
        app.AfterTransactionalSave = null;

        await using (var freshDb = app.CreateDb())
        {
            Assert.Equal(0, await freshDb.ScheduleRuns.CountAsync(r => r.ScheduleId == cleanupSched.Id));
            Assert.Equal(0, await freshDb.Jobs.CountAsync(j => j.JobType == FileCleanupJobHandler.JobType));
            var reloaded = await freshDb.JobSchedules.AsNoTracking().SingleAsync(s => s.Id == cleanupSched.Id);
            Assert.Equal(cleanupDue, reloaded.NextRunAtUtc);
            Assert.Equal(ScheduleStatus.Active, reloaded.Status);
        }

        // 3. Post-commit wakeup drop / restart recovery:
        // Atomic single-transaction commit persists ScheduleRun + BackgroundJob + NextRunAtUtc together
        // (eliminating split run/job intermediate states). Even with no active JobWorkerService listening
        // to the wakeup signal, a fresh JobProcessor claim completes it once with 0 duplicate runs.
        Assert.Equal(1, await processor.ScanDueAsync(default));
        Assert.Equal(0, await processor.ScanDueAsync(default)); // already advanced/completed
        Assert.Equal(1, await DrainJobsAsync(app));

        await using (var freshDb = app.CreateDb())
        {
            var run = await freshDb.ScheduleRuns.AsNoTracking().SingleAsync(r => r.ScheduleId == cleanupSched.Id);
            Assert.Equal(ScheduleRunStatus.Succeeded, run.Status);
            Assert.NotNull(run.JobId);
            var job = await freshDb.Jobs.AsNoTracking().SingleAsync(j => j.Id == run.JobId.Value);
            Assert.Equal(BackgroundJobStatus.Succeeded, job.Status);
        }
        output.WriteLine("V02 concurrency + pre-commit fault + post-commit restart recovery passed.");
    }

    [PostgresFact]
    public async Task V02_Lifecycle_ManualRun_Retry_OwnerDeactivationHandover_Overlap_Misfire_AndResultAuth()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero));
        await using var app = new PostgresApp { CustomTimeProvider = clock };
        using var admin = await app.LoginAsync("sysadmin");
        await using var db = app.CreateDb();
        var scheduler = app.Services.GetRequiredService<ScheduleProcessor>();
        var hq = await db.Departments.SingleAsync(d => d.Code == "HQ");

        // Ensure at least one position exists for scheduled export
        var posCreate = await admin.PostAsJsonAsync(
            "/api/v1/positions",
            new { code = "V02-POS", name = "V02 测试岗位", departmentId = hq.Id, sortOrder = 1, category = "tech" });
        posCreate.EnsureSuccessStatusCode();

        // 1. Manual trigger with RequestKey idempotency does NOT alter NextRunAtUtc
        var cronResp = await admin.PostAsJsonAsync(
            "/api/v1/schedules",
            new CreateScheduleRequest(
                Name: "V02 手动与重叠计划",
                JobType: FileCleanupJobHandler.JobType,
                PayloadVersion: 1,
                PayloadJson: "{}",
                ScheduleKind: "Cron",
                CronExpression: "0 10 * * *",
                OneShotAtUtc: null,
                Timezone: "UTC",
                OwnerId: null,
                OverlapPolicy: "Skip",
                MisfirePolicy: "Skip"));
        var cronSched = (await cronResp.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JobScheduleDto>())!;
        var originalNextRun = cronSched.NextRunAtUtc;
        Assert.Equal(new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc), originalNextRun);

        var run1 = (await (await admin.PostAsJsonAsync(
            $"/api/v1/schedules/{cronSched.Id}/run",
            new ManualRunScheduleRequest("v02-idem-key"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ScheduleRunDto>())!;
        var run1Dup = (await (await admin.PostAsJsonAsync(
            $"/api/v1/schedules/{cronSched.Id}/run",
            new ManualRunScheduleRequest("v02-idem-key"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ScheduleRunDto>())!;
        Assert.Equal(run1.Id, run1Dup.Id);

        var afterManual = await admin.GetFromJsonAsync<JobScheduleDto>($"/api/v1/schedules/{cronSched.Id}");
        Assert.Equal(originalNextRun, afterManual!.NextRunAtUtc);

        // 2. Active Pending run blocks overlap at scheduled due time (OVERLAP_ACTIVE, 0 extra jobs)
        clock.Advance(TimeSpan.FromHours(2)); // 10:00:00Z while run1 is still Pending
        Assert.Equal(1, await scheduler.ScanDueAsync(default));
        await using (var checkDb = app.CreateDb())
        {
            var overlapRun = await checkDb.ScheduleRuns.AsNoTracking()
                .SingleAsync(r => r.ScheduleId == cronSched.Id && r.TriggerType == ScheduleRunTriggerType.Scheduled);
            Assert.Equal(ScheduleRunStatus.Skipped, overlapRun.Status);
            Assert.Equal("OVERLAP_ACTIVE", overlapRun.SkipReason);
            Assert.Null(overlapRun.JobId);
        }
        Assert.Equal(1, await DrainJobsAsync(app));

        // 3. Scheduled positions export + independent result download auth (schedules.read vs IJobResultAccess)
        var exportResp = await admin.PostAsJsonAsync(
            "/api/v1/schedules",
            new CreateScheduleRequest(
                Name: "V02 定时岗位导出",
                JobType: TransfersModule.ScheduledPositionsExport,
                PayloadVersion: 1,
                PayloadJson: "{}",
                ScheduleKind: "Cron",
                CronExpression: "0 12 * * *",
                OneShotAtUtc: null,
                Timezone: "UTC",
                OwnerId: null,
                OverlapPolicy: "Skip",
                MisfirePolicy: "Skip"));
        var exportSched = (await exportResp.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JobScheduleDto>())!;
        var exportManual = (await (await admin.PostAsJsonAsync(
            $"/api/v1/schedules/{exportSched.Id}/run",
            new ManualRunScheduleRequest("v02-export-1"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ScheduleRunDto>())!;
        Assert.Equal(1, await DrainJobsAsync(app));

        // Grant ONLY schedules.read to Auditor (no positions.export, not job owner)
        var auditorRole = await db.Roles.SingleAsync(r => r.Name == "Auditor");
        db.RolePermissionGrants.Add(new RolePermissionGrant
        {
            Id = Guid.CreateVersion7(),
            RoleId = auditorRole.Id,
            PermissionCode = SchedulesModule.Read,
            ScopeType = DataScopeType.Company
        });
        await db.SaveChangesAsync();

        using var auditor = await app.LoginAsync("auditor");
        var runsForAuditor = await auditor.GetFromJsonAsync<PagedResult<ScheduleRunDto>>($"/api/v1/schedules/{exportSched.Id}/runs");
        var succeededRunForAuditor = Assert.Single(runsForAuditor!.Items);
        Assert.Equal("Succeeded", succeededRunForAuditor.Status);
        Assert.NotNull(succeededRunForAuditor.JobId);
        Assert.False(succeededRunForAuditor.CanDownloadResult);

        var auditorDownload = await auditor.GetAsync($"/api/v1/jobs/{succeededRunForAuditor.JobId}/result");
        Assert.True(auditorDownload.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound);

        var runsForAdmin = await admin.GetFromJsonAsync<PagedResult<ScheduleRunDto>>($"/api/v1/schedules/{exportSched.Id}/runs");
        Assert.True(runsForAdmin!.Items[0].CanDownloadResult);
        var csv = await admin.GetStringAsync($"/api/v1/jobs/{exportManual.JobId}/result");
        Assert.Contains("V02-POS", csv);

        // 4. Retry failed run + retry exhaustion terminal Failed with owner notification
        var failedRunId = Guid.CreateVersion7();
        var failedJobId = Guid.CreateVersion7();
        var adminUser = await db.Users.SingleAsync(u => u.UserName == "sysadmin");
        db.Jobs.Add(new BackgroundJob
        {
            Id = failedJobId,
            JobType = TransfersModule.ScheduledPositionsExport,
            OwnerId = adminUser.Id,
            Status = BackgroundJobStatus.Failed,
            Attempts = 3,
            MaxAttempts = 3,
            PayloadJson = "{}",
            PayloadVersion = 1,
            ScheduleRunId = failedRunId,
            ErrorMessage = "synthetic transient failure",
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
        });
        db.ScheduleRuns.Add(new ScheduleRun
        {
            Id = failedRunId,
            ScheduleId = exportSched.Id,
            TriggerType = ScheduleRunTriggerType.Scheduled,
            ScheduledAtUtc = clock.GetUtcNow().UtcDateTime.AddMinutes(-30),
            Status = ScheduleRunStatus.Failed,
            JobId = failedJobId,
            PayloadVersion = 1,
            Attempts = 3,
            ErrorMessage = "synthetic transient failure",
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync();

        var retriedRun = (await (await admin.PostAsync(
            $"/api/v1/schedules/{exportSched.Id}/runs/{failedRunId}/retry", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ScheduleRunDto>())!;
        Assert.Equal("Retry", retriedRun.TriggerType);
        Assert.Equal(failedRunId, retriedRun.RetryOfRunId);
        Assert.Equal(1, await DrainJobsAsync(app));

        // Exhaustion test: invalid JSON payload on scheduled job -> terminal Failed + owner notification
        var exhaustRunId = Guid.CreateVersion7();
        await using (var exhaustDb = app.CreateDb())
        {
            var badJob = new BackgroundJob
            {
                Id = Guid.CreateVersion7(),
                JobType = TransfersModule.ScheduledPositionsExport,
                OwnerId = adminUser.Id,
                Status = BackgroundJobStatus.Pending,
                Attempts = 0,
                MaxAttempts = 2,
                PayloadJson = "{invalid-json",
                PayloadVersion = 1,
                ScheduleRunId = exhaustRunId,
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
                UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
            };
            exhaustDb.Jobs.Add(badJob);
            exhaustDb.ScheduleRuns.Add(new ScheduleRun
            {
                Id = exhaustRunId,
                ScheduleId = exportSched.Id,
                TriggerType = ScheduleRunTriggerType.Manual,
                Status = ScheduleRunStatus.Pending,
                JobId = badJob.Id,
                PayloadVersion = 1,
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
                UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
            });
            await exhaustDb.SaveChangesAsync();
        }
        Assert.Equal(1, await DrainJobsAsync(app));
        await using (var checkDb = app.CreateDb())
        {
            var terminalRun = await checkDb.ScheduleRuns.AsNoTracking().SingleAsync(r => r.Id == exhaustRunId);
            Assert.Equal(ScheduleRunStatus.Failed, terminalRun.Status);
            Assert.True(await checkDb.Notifications.AnyAsync(n =>
                n.RecipientId == adminUser.Id && n.EventKey == $"schedule-run-failed:{exhaustRunId:N}"));
        }

        // 5. Owner deactivation atomically pauses Owner-identity schedule -> re-enable does NOT auto-resume -> handover keeps paused -> explicit resume activates
        var ownerUser = await CreateActiveUserAsync(app, "v02.owner", "计划负责人", hq.Id, "SystemAdmin");
        var ownerSchedResp = await admin.PostAsJsonAsync(
            "/api/v1/schedules",
            new CreateScheduleRequest(
                Name: "V02 负责人离职移交计划",
                JobType: TransfersModule.ScheduledPositionsExport,
                PayloadVersion: 1,
                PayloadJson: "{}",
                ScheduleKind: "Cron",
                CronExpression: "0 15 * * *",
                OneShotAtUtc: null,
                Timezone: "UTC",
                OwnerId: ownerUser.Id,
                OverlapPolicy: "Skip",
                MisfirePolicy: "Skip"));
        var ownerSched = (await ownerSchedResp.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JobScheduleDto>())!;

        (await admin.PostAsync($"/api/v1/users/{ownerUser.Id}/disable", null)).EnsureSuccessStatusCode();
        var afterDisable = await admin.GetFromJsonAsync<JobScheduleDto>($"/api/v1/schedules/{ownerSched.Id}");
        Assert.Equal("Paused", afterDisable!.Status);
        Assert.True(afterDisable.NeedsHandover);
        Assert.Equal("OWNER_DEACTIVATED", afterDisable.PauseReason);

        // Re-enabling old owner must NOT auto-resume
        (await admin.PostAsync($"/api/v1/users/{ownerUser.Id}/enable", null)).EnsureSuccessStatusCode();
        var afterReenableOwner = await admin.GetFromJsonAsync<JobScheduleDto>($"/api/v1/schedules/{ownerSched.Id}");
        Assert.Equal("Paused", afterReenableOwner!.Status);
        Assert.True(afterReenableOwner.NeedsHandover);

        // Resume before handover -> 409 SCHEDULE_NEEDS_HANDOVER
        var resumeBlocked = await admin.PostAsJsonAsync(
            $"/api/v1/schedules/{ownerSched.Id}/resume",
            new ResumeScheduleRequest(afterReenableOwner.RowVersion));
        Assert.Equal(HttpStatusCode.Conflict, resumeBlocked.StatusCode);
        Assert.Equal("SCHEDULE_NEEDS_HANDOVER", await ReadProblemCodeAsync(resumeBlocked));

        // Handover to sysadmin keeps schedule Paused until explicit resume
        var handedOver = (await (await admin.PostAsJsonAsync(
            $"/api/v1/schedules/{ownerSched.Id}/handover",
            new HandoverScheduleRequest(afterReenableOwner.RowVersion, adminUser.Id, "负责人调岗移交")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JobScheduleDto>())!;
        Assert.Equal(adminUser.Id, handedOver.OwnerId);
        Assert.False(handedOver.NeedsHandover);
        Assert.Equal("Paused", handedOver.Status);

        var resumed = (await (await admin.PostAsJsonAsync(
            $"/api/v1/schedules/{ownerSched.Id}/resume",
            new ResumeScheduleRequest(handedOver.RowVersion)))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JobScheduleDto>())!;
        Assert.Equal("Active", resumed.Status);
        Assert.NotNull(resumed.NextRunAtUtc);

        // 6. Multi-interval downtime recovery: Skip (0 runs, 1 skipped) vs CoalesceOnce (1 coalesced run, never N) vs Expire one-shot announcement
        var skipSched = (await (await admin.PostAsJsonAsync(
            "/api/v1/schedules",
            new CreateScheduleRequest("V02 Misfire Skip", FileCleanupJobHandler.JobType, 1, "{}", "Cron", "*/5 * * * *", null, "UTC", null, "Skip", "Skip")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JobScheduleDto>())!;
        var coalesceSched = (await (await admin.PostAsJsonAsync(
            "/api/v1/schedules",
            new CreateScheduleRequest("V02 Misfire CoalesceOnce", FileCleanupJobHandler.JobType, 1, "{}", "Cron", "*/5 * * * *", null, "UTC", null, "Skip", "CoalesceOnce")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JobScheduleDto>())!;

        var expAnnDraft = (await (await admin.PostAsJsonAsync(
            "/api/v1/announcements",
            new Draft("V02 过期公告", "超时不再发布", new Audience(false, [hq.Id], [], []), false, [])))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementDto>())!;
        var expDue = clock.GetUtcNow().UtcDateTime.AddMinutes(1);
        var expSchedAnn = (await (await admin.PostAsJsonAsync(
            $"/api/v1/announcements/{expAnnDraft.Id}/schedule",
            new ScheduleAnnouncementInput(expAnnDraft.Version, expDue, "UTC", expDue.AddMinutes(2))))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementSummary>())!;

        // Simulate 25-minute outage (5 missed cron ticks + expired announcement)
        clock.Advance(TimeSpan.FromMinutes(25));
        await scheduler.ScanDueAsync(default);
        Assert.Equal(0, await scheduler.ScanDueAsync(default)); // No N-catchup replay!

        await using (var checkDb = app.CreateDb())
        {
            var skipRuns = await checkDb.ScheduleRuns.AsNoTracking().Where(r => r.ScheduleId == skipSched.Id).ToListAsync();
            Assert.Single(skipRuns);
            Assert.Equal(ScheduleRunStatus.Skipped, skipRuns[0].Status);
            Assert.Equal("MISFIRE_SKIPPED", skipRuns[0].SkipReason);
            Assert.Null(skipRuns[0].JobId);

            var coalesceRuns = await checkDb.ScheduleRuns.AsNoTracking().Where(r => r.ScheduleId == coalesceSched.Id).ToListAsync();
            Assert.Single(coalesceRuns);
            Assert.Equal(ScheduleRunStatus.Pending, coalesceRuns[0].Status);
            Assert.NotNull(coalesceRuns[0].JobId);

            var expAnn = await checkDb.Set<Announcement>().AsNoTracking().SingleAsync(a => a.Id == expAnnDraft.Id);
            Assert.Null(expAnn.PublishedAtUtc);
            Assert.NotNull(expAnn.PublishFailedAtUtc);
            Assert.NotNull(expAnn.PublishFailedReason);
            Assert.Equal(0, await checkDb.Set<Recipient>().CountAsync(r => r.AnnouncementId == expAnnDraft.Id));
            var expSchedule = await checkDb.JobSchedules.AsNoTracking().SingleAsync(s => s.Id == expSchedAnn.ScheduleId!.Value);
            Assert.Equal(ScheduleStatus.Expired, expSchedule.Status);
        }
        output.WriteLine("V02 lifecycle (manual/overlap/retry/handover/misfire/result-auth) passed.");
    }

    [PostgresFact]
    public async Task V03_DstLosAngeles_SpringForward_GapSkippedAndMatchesPreview()
    {
        // 2026-03-07 09:00:00Z = 2026-03-07 01:00:00 PST (before Mar 8 02:00->03:00 spring-forward)
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 3, 7, 9, 0, 0, TimeSpan.Zero));
        await using var app = new PostgresApp { CustomTimeProvider = clock };
        using var admin = await app.LoginAsync("sysadmin");
        var scheduler = app.Services.GetRequiredService<ScheduleProcessor>();

        var preview = (await (await admin.PostAsJsonAsync(
            "/api/v1/schedules/preview",
            new SchedulePreviewRequest("Cron", "30 2 * * *", null, "America/Los_Angeles", 2)))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SchedulePreviewDto>())!;
        Assert.Equal(new DateTime(2026, 3, 7, 10, 30, 0, DateTimeKind.Utc), preview.Occurrences[0].ScheduledAtUtc);
        Assert.Equal(new DateTime(2026, 3, 9, 9, 30, 0, DateTimeKind.Utc), preview.Occurrences[1].ScheduledAtUtc);
        Assert.Single(preview.SkippedSlots);
        Assert.Equal(new DateTime(2026, 3, 8, 10, 0, 0, DateTimeKind.Utc), preview.SkippedSlots[0].ScheduledAtUtc);

        var sched = (await (await admin.PostAsJsonAsync(
            "/api/v1/schedules",
            new CreateScheduleRequest("V03 LA Spring Forward", FileCleanupJobHandler.JobType, 1, "{}", "Cron", "30 2 * * *", null, "America/Los_Angeles", null, "Skip", "Skip")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JobScheduleDto>())!;
        Assert.Equal(new DateTime(2026, 3, 7, 10, 30, 0, DateTimeKind.Utc), sched.NextRunAtUtc);

        // 1. Mar 7 02:30 PST (10:30Z) -> executes normally
        clock.SetUtcNow(new DateTimeOffset(2026, 3, 7, 10, 30, 0, TimeSpan.Zero));
        Assert.Equal(1, await scheduler.ScanDueAsync(default));
        Assert.Equal(1, await DrainJobsAsync(app));

        // 2. Mar 8 02:30 nonexistent gap -> anchored at transition 10:00Z -> Skipped DST_NONEXISTENT_TIME (0 jobs)
        clock.SetUtcNow(new DateTimeOffset(2026, 3, 8, 10, 0, 0, TimeSpan.Zero));
        Assert.Equal(1, await scheduler.ScanDueAsync(default));
        Assert.Equal(0, await DrainJobsAsync(app));

        // 3. Mar 9 02:30 PDT (09:30Z) -> executes normally
        clock.SetUtcNow(new DateTimeOffset(2026, 3, 9, 9, 30, 0, TimeSpan.Zero));
        Assert.Equal(1, await scheduler.ScanDueAsync(default));
        Assert.Equal(1, await DrainJobsAsync(app));

        await using var db = app.CreateDb();
        var runs = await db.ScheduleRuns.AsNoTracking()
            .Where(r => r.ScheduleId == sched.Id)
            .OrderBy(r => r.ScheduledAtUtc)
            .ToListAsync();
        Assert.Equal(3, runs.Count);
        Assert.Equal((new DateTime(2026, 3, 7, 10, 30, 0, DateTimeKind.Utc), ScheduleRunStatus.Succeeded), (runs[0].ScheduledAtUtc, runs[0].Status));
        Assert.Equal((new DateTime(2026, 3, 8, 10, 0, 0, DateTimeKind.Utc), ScheduleRunStatus.Skipped), (runs[1].ScheduledAtUtc, runs[1].Status));
        Assert.Equal("DST_NONEXISTENT_TIME", runs[1].SkipReason);
        Assert.Null(runs[1].JobId);
        Assert.Equal((new DateTime(2026, 3, 9, 9, 30, 0, DateTimeKind.Utc), ScheduleRunStatus.Succeeded), (runs[2].ScheduledAtUtc, runs[2].Status));
        output.WriteLine("V03 DST LA spring-forward passed.");
    }

    [PostgresFact]
    public async Task V03_DstLosAngeles_FallBack_FiresOnceAtPdtAndNeverDuplicatesAtPst()
    {
        // 2026-11-01 07:00:00Z = 2026-11-01 00:00:00 PDT (before fall-back 01:30 PDT=08:30Z & 01:30 PST=09:30Z)
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 1, 7, 0, 0, TimeSpan.Zero));
        await using var app = new PostgresApp { CustomTimeProvider = clock };
        using var admin = await app.LoginAsync("sysadmin");
        var scheduler = app.Services.GetRequiredService<ScheduleProcessor>();

        var preview = (await (await admin.PostAsJsonAsync(
            "/api/v1/schedules/preview",
            new SchedulePreviewRequest("Cron", "30 1 * * *", null, "America/Los_Angeles", 2)))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<SchedulePreviewDto>())!;
        Assert.Equal(new DateTime(2026, 11, 1, 8, 30, 0, DateTimeKind.Utc), preview.Occurrences[0].ScheduledAtUtc);
        Assert.Equal(new DateTime(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc), preview.Occurrences[1].ScheduledAtUtc);

        var sched = (await (await admin.PostAsJsonAsync(
            "/api/v1/schedules",
            new CreateScheduleRequest("V03 LA Fall Back", FileCleanupJobHandler.JobType, 1, "{}", "Cron", "30 1 * * *", null, "America/Los_Angeles", null, "Skip", "Skip")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JobScheduleDto>())!;
        Assert.Equal(new DateTime(2026, 11, 1, 8, 30, 0, DateTimeKind.Utc), sched.NextRunAtUtc);

        // First 01:30 (PDT = 08:30Z) -> fires ONCE
        clock.SetUtcNow(new DateTimeOffset(2026, 11, 1, 8, 30, 0, TimeSpan.Zero));
        Assert.Equal(1, await scheduler.ScanDueAsync(default));
        Assert.Equal(1, await DrainJobsAsync(app));

        // Second 01:30 (PST = 09:30Z) -> MUST NOT fire again!
        clock.SetUtcNow(new DateTimeOffset(2026, 11, 1, 9, 30, 0, TimeSpan.Zero));
        Assert.Equal(0, await scheduler.ScanDueAsync(default));

        await using var db = app.CreateDb();
        var runs = await db.ScheduleRuns.AsNoTracking().Where(r => r.ScheduleId == sched.Id).ToListAsync();
        var onlyRun = Assert.Single(runs);
        Assert.Equal(new DateTime(2026, 11, 1, 8, 30, 0, DateTimeKind.Utc), onlyRun.ScheduledAtUtc);
        Assert.Equal(ScheduleRunStatus.Succeeded, onlyRun.Status);
        var updatedSched = await db.JobSchedules.AsNoTracking().SingleAsync(s => s.Id == sched.Id);
        Assert.Equal(new DateTime(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc), updatedSched.NextRunAtUtc);
        output.WriteLine("V03 DST LA fall-back single PDT execution passed.");
    }

    [PostgresFact]
    public async Task V03_InvalidTimezonePayloadHandler_AndImmediateAnnouncementFallbackWhenSchedulesDisabled()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 8, 0, 0, TimeSpan.Zero));
        await using var app = new PostgresApp { CustomTimeProvider = clock };
        using var admin = await app.LoginAsync("sysadmin");
        using var empA = await app.LoginAsync("emp.a");
        await using var db = app.CreateDb();
        var scheduler = app.Services.GetRequiredService<ScheduleProcessor>();
        var adminUser = await db.Users.SingleAsync(u => u.UserName == "sysadmin");
        var deptA = await db.Departments.SingleAsync(d => d.Code == "DEPT-A");

        // 1. Invalid timezone rejected with 400 VALIDATION_ERROR
        var badTz = await admin.PostAsJsonAsync(
            "/api/v1/schedules",
            new CreateScheduleRequest("Bad TZ", FileCleanupJobHandler.JobType, 1, "{}", "Cron", "0 2 * * *", null, "Not/A_Zone", null, "Skip", "Skip"));
        Assert.Equal(HttpStatusCode.BadRequest, badTz.StatusCode);
        Assert.Equal("VALIDATION_ERROR", await ReadProblemCodeAsync(badTz));

        // 2. Unsupported PayloadVersion & Missing Handler -> terminal Failed without stalling sibling valid schedule
        var dueUtc = clock.GetUtcNow().UtcDateTime.AddMinutes(1);
        var badVersionId = Guid.CreateVersion7();
        var badHandlerId = Guid.CreateVersion7();
        var goodSiblingId = Guid.CreateVersion7();
        db.JobSchedules.AddRange(
            new JobSchedule
            {
                Id = badVersionId,
                Name = "V03 Bad Payload Version",
                JobType = FileCleanupJobHandler.JobType,
                PayloadVersion = 99,
                PayloadJson = "{}",
                ScheduleKind = ScheduleKind.OneShot,
                OneShotAtUtc = dueUtc,
                NextRunAtUtc = dueUtc,
                Timezone = "UTC",
                OwnerId = adminUser.Id,
                ExecutionIdentity = ScheduleExecutionIdentity.SystemMaintenance,
                Status = ScheduleStatus.Active,
                SourceModuleKey = "jobs",
                CreatedById = adminUser.Id,
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
                UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
            },
            new JobSchedule
            {
                Id = badHandlerId,
                Name = "V03 Missing Handler",
                JobType = "unregistered.missing_handler",
                PayloadVersion = 1,
                PayloadJson = "{}",
                ScheduleKind = ScheduleKind.OneShot,
                OneShotAtUtc = dueUtc,
                NextRunAtUtc = dueUtc,
                Timezone = "UTC",
                OwnerId = adminUser.Id,
                ExecutionIdentity = ScheduleExecutionIdentity.SystemMaintenance,
                Status = ScheduleStatus.Active,
                SourceModuleKey = "jobs",
                CreatedById = adminUser.Id,
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
                UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
            },
            new JobSchedule
            {
                Id = goodSiblingId,
                Name = "V03 Healthy Sibling",
                JobType = FileCleanupJobHandler.JobType,
                PayloadVersion = 1,
                PayloadJson = "{}",
                ScheduleKind = ScheduleKind.OneShot,
                OneShotAtUtc = dueUtc,
                NextRunAtUtc = dueUtc,
                Timezone = "UTC",
                OwnerId = adminUser.Id,
                ExecutionIdentity = ScheduleExecutionIdentity.SystemMaintenance,
                Status = ScheduleStatus.Active,
                SourceModuleKey = "jobs",
                CreatedById = adminUser.Id,
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
                UpdatedAtUtc = clock.GetUtcNow().UtcDateTime
            });
        await db.SaveChangesAsync();

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(3, await scheduler.ScanDueAsync(default));
        Assert.Equal(1, await DrainJobsAsync(app)); // Only the healthy sibling enqueued a job

        await using (var checkDb = app.CreateDb())
        {
            var verRun = await checkDb.ScheduleRuns.AsNoTracking().SingleAsync(r => r.ScheduleId == badVersionId);
            Assert.Equal(ScheduleRunStatus.Failed, verRun.Status);
            Assert.Equal("PAYLOAD_VERSION_UNSUPPORTED", verRun.SkipReason);
            Assert.Null(verRun.JobId);

            var handlerRun = await checkDb.ScheduleRuns.AsNoTracking().SingleAsync(r => r.ScheduleId == badHandlerId);
            Assert.Equal(ScheduleRunStatus.Failed, handlerRun.Status);
            Assert.Equal("HANDLER_NOT_FOUND", handlerRun.SkipReason);
            Assert.Null(handlerRun.JobId);

            var goodRun = await checkDb.ScheduleRuns.AsNoTracking().SingleAsync(r => r.ScheduleId == goodSiblingId);
            Assert.Equal(ScheduleRunStatus.Succeeded, goodRun.Status);
        }

        // 3. Disable `schedules` module -> scheduled announcement returns 409 SCHEDULER_DISABLED,
        //    while immediate publish + delivery + ack + withdraw succeeds 100%!
        var modPreview = (await (await admin.PostAsJsonAsync(
            "/api/v1/modules/schedules/preview",
            new PreviewModuleStateRequest("Disabled"))).EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStateChangePreviewDto>())!;
        Assert.True(modPreview.CanExecute);
        var disabledMod = (await (await admin.PutAsJsonAsync(
            "/api/v1/modules/schedules/state",
            new UpdateModuleStateRequest("Disabled", modPreview.RowVersion, "V03 fallback verification")))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ModuleStatusDto>())!;
        Assert.Equal("Disabled", disabledMod.Status);

        var draft = (await (await admin.PostAsJsonAsync(
            "/api/v1/announcements",
            new Draft("V03 立即发布降级测试", "调度停用时仍可立即发布", new Audience(false, [deptA.Id], [], []), true, [])))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AnnouncementDto>())!;
        var annPath = $"/api/v1/announcements/{draft.Id}";
        var audPreview = (await (await admin.PostAsync(annPath + "/preview", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AudiencePreview>())!;

        var schedAttempt = await admin.PostAsJsonAsync(
            annPath + "/schedule",
            new ScheduleAnnouncementInput(draft.Version, clock.GetUtcNow().UtcDateTime.AddMinutes(5), "UTC"));
        Assert.Equal(HttpStatusCode.Conflict, schedAttempt.StatusCode);
        Assert.Equal("SCHEDULER_DISABLED", await ReadProblemCodeAsync(schedAttempt));

        var immPublish = await admin.PostAsJsonAsync(annPath + "/publish", new PublishInput(draft.Version, audPreview.Digest));
        Assert.Equal(HttpStatusCode.Accepted, immPublish.StatusCode);
        Assert.Equal(1, await DrainJobsAsync(app));

        var opened = await empA.GetFromJsonAsync<PersonalAnnouncement>($"/api/v1/me/announcements/{draft.Id}");
        Assert.Equal("调度停用时仍可立即发布", opened!.Body);
        var ackedAt = await (await empA.PostAsync($"/api/v1/me/announcements/{draft.Id}/acknowledge?versionId={draft.Version}", null))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<DateTime>();
        Assert.NotEqual(default, ackedAt);
        (await admin.PostAsync($"{annPath}/withdraw?versionId={draft.Version}", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await empA.GetAsync($"/api/v1/me/announcements/{draft.Id}")).StatusCode);

        output.WriteLine("V03 invalid config/payload/handler + disabled-schedules immediate fallback passed.");
    }
}
