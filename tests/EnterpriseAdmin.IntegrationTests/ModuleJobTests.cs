using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Expenses;
using EnterpriseAdmin.Api.Modules.Expenses.Jobs;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Controllers;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Controllers;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class ModuleJobTests
{
    [PostgresFact]
    public async Task ImportBatch_SurvivesRetentionWithoutRecreatingDraftsOrLeakingAcrossOwners()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("emp.a");
        using var peer = await app.LoginAsync("emp.b");
        await using var db = app.CreateDb();
        var worker = app.Services.GetRequiredService<JobProcessor>();
        var row = new ExpenseImportRowPayload(1, "10.00", "CNY", "Retained batch");
        var request = new { batchKey = "retained-batch", rows = new[] { row } };

        async Task<EnqueuedJobResponse> ImportAsync(HttpClient user)
        {
            var response = await user.PostAsJsonAsync("/api/v1/expenses/imports", request);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<EnqueuedJobResponse>())!;
        }

        var submissions = await Task.WhenAll(ImportAsync(client), ImportAsync(client));
        var original = submissions[0];
        Assert.Equal(original, submissions[1]);
        Assert.True(await worker.ProcessNextJobAsync(default));
        Assert.Equal(original, await ImportAsync(client));
        var status = await client.GetFromJsonAsync<BackgroundJobDto>(original.StatusUrl);
        Assert.Equal("Succeeded", status!.Status);
        var retention = app.Services.GetRequiredService<IOptions<RetentionOptions>>().Value;
        var now = DateTime.UtcNow.AddDays(retention.SucceededJobsKeepDays + 1);
        await JobWorkerService.ApplyRetentionAsync(db, retention, now, default);
        Assert.False(await db.Jobs.AnyAsync(j => j.Id == original.JobId));
        Assert.Equal(original, await ImportAsync(client));
        Assert.False(await worker.ProcessNextJobAsync(default));
        Assert.Equal(1, await db.ExpenseRequests.CountAsync(e => e.Reason == row.Reason));
        Assert.Equal(status, await client.GetFromJsonAsync<BackgroundJobDto>(original.StatusUrl));
        Assert.Equal(HttpStatusCode.NotFound, (await peer.GetAsync(original.StatusUrl)).StatusCode);
        Assert.NotEqual(original.JobId, (await ImportAsync(peer)).JobId);
    }

    [PostgresFact]
    public async Task ImportBatch_FailedJobCanBeReplacedButCannotReplayAfterReplacementIsArchived()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("emp.a");
        await using var db = app.CreateDb();
        var owner = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        var failed = new BackgroundJob
        {
            OwnerId = owner.Id, JobType = ExpenseImportHandler.JobType, DeduplicationKey = "retry-batch",
            Status = BackgroundJobStatus.Failed, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow
        };
        db.Jobs.Add(failed);
        await db.SaveChangesAsync();

        var queue = new JobQueue(db, new JobWakeupSignal([]), TimeProvider.System);
        var rows = new[] { new ExpenseImportRowPayload(1, "10.00", "CNY", "Retry batch") };
        var replacement = await queue.EnqueueAsync(owner.Id, failed.JobType, rows, failed.DeduplicationKey, default);
        Assert.NotEqual(failed.Id, replacement);
        Assert.True(await app.Services.GetRequiredService<JobProcessor>().ProcessNextJobAsync(default));
        var retention = app.Services.GetRequiredService<IOptions<RetentionOptions>>().Value;
        await JobWorkerService.ApplyRetentionAsync(db, retention, DateTime.UtcNow.AddDays(31), default);
        Assert.Equal(replacement, await queue.EnqueueAsync(owner.Id, failed.JobType, rows, failed.DeduplicationKey, default));
        var retry = await client.PostAsync($"/api/v1/jobs/{failed.Id}/retry", null);
        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        Assert.Equal("JOB_BATCH_EXISTS", (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        Assert.Equal(BackgroundJobStatus.Failed, (await db.Jobs.AsNoTracking().SingleAsync()).Status);
    }

    [PostgresFact]
    public async Task Retention_UsesSameEffectiveDaysForSettingsAndNewFiles()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");
        using var finance = await app.LoginAsync("finance");
        await using var db = app.CreateDb();
        var worker = app.Services.GetRequiredService<JobProcessor>();
        const string key = ExportsOptions.RetentionKey;
        Assert.False(await db.SystemSettings.AnyAsync(s => s.Key == key));

        async Task VerifyDays(int days)
        {
            var settings = await admin.GetFromJsonAsync<SystemSettingDto[]>("/api/v1/settings");
            Assert.Equal(days.ToString(System.Globalization.CultureInfo.InvariantCulture), settings!.Single(s => s.Key == key).Value);
            var response = await finance.PostAsJsonAsync("/api/v1/expenses/exports", new { });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            var job = (await response.Content.ReadFromJsonAsync<EnqueuedJobResponse>())!;
            Assert.Equal($"/api/v1/jobs/{job.JobId}", job.StatusUrl);
            Assert.True(await worker.ProcessNextJobAsync(default));
            var file = await db.Files.SingleAsync(f => f.RelatedResourceId == job.JobId.ToString());
            Assert.Equal(TimeSpan.FromDays(days), file.ExpiresAtUtc - file.CreatedAtUtc);
        }

        await VerifyDays(14);
        var patch = await admin.PatchAsJsonAsync("/api/v1/settings", new { settings = new Dictionary<string, string> { [key] = "3" } });
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        await VerifyDays(3);
        Assert.Single(await db.AuditEvents.Where(a => a.Action == "settings.update").ToListAsync());
    }

    [PostgresFact]
    public async Task Export_CapabilitiesMatchResultLifetimeInBothViews()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("finance");
        await using var db = app.CreateDb();
        var response = await client.PostAsJsonAsync("/api/v1/expenses/exports", new { });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var job = (await response.Content.ReadFromJsonAsync<EnqueuedJobResponse>())!;
        Assert.True(await app.Services.GetRequiredService<JobProcessor>().ProcessNextJobAsync(default));
        var file = await db.Files.SingleAsync(f => f.RelatedResourceId == job.JobId.ToString());

        async Task VerifyAsync(bool available)
        {
            var detail = await client.GetFromJsonAsync<BackgroundJobDto>(job.StatusUrl);
            var list = await client.GetFromJsonAsync<PagedResult<BackgroundJobDto>>("/api/v1/jobs?page=1&pageSize=20");
            Assert.Equal(available, detail!.CanDownloadResult);
            Assert.Equal(available, list!.Items.Single(j => j.Id == job.JobId).CanDownloadResult);
            using var result = await client.GetAsync($"{job.StatusUrl}/result");
            Assert.Equal(available ? HttpStatusCode.OK : HttpStatusCode.NotFound, result.StatusCode);
            if (available) Assert.NotEmpty(await result.Content.ReadAsByteArrayAsync());
        }

        await VerifyAsync(true);
        file.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        await VerifyAsync(false);
        Assert.Equal(1, await JobWorkerService.CleanupExpiredFilesAsync(db,
            app.Services.GetRequiredService<IFileStorage>(), DateTime.UtcNow, default));
        await VerifyAsync(false);
    }

    [PostgresFact]
    public async Task HistoricalExport_UsesCurrentScopeForExecutionDownloadAndRetry()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("finance");
        await using var db = app.CreateDb();
        var owner = await db.Users.SingleAsync(u => u.UserName == "finance");
        var worker = app.Services.GetRequiredService<JobProcessor>();
        var job = new BackgroundJob
        {
            OwnerId = owner.Id, JobType = "ExpenseExport", CreatedAtUtc = DateTime.UtcNow,
            PayloadJson = """{"Status":null,"MineOnly":false,"Keyword":"[B1]","ScopeSnapshot":null}"""
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        Assert.True(await worker.ProcessNextJobAsync(default));
        var path = $"/api/v1/jobs/{job.Id}";
        async Task CheckAvailabilityAsync(bool expected)
        {
            var detail = await client.GetFromJsonAsync<BackgroundJobDto>(path);
            var page = await client.GetFromJsonAsync<PagedResult<BackgroundJobDto>>("/api/v1/jobs");
            Assert.Equal(expected, detail!.CanDownloadResult);
            Assert.Equal(expected, page!.Items.Single(j => j.Id == job.Id).CanDownloadResult);
        }
        await CheckAvailabilityAsync(true);
        var csv = await client.GetStringAsync($"{path}/result");
        Assert.Contains("[B1]", csv);
        Assert.DoesNotContain("[A1]", csv);
        await db.Entry(job).ReloadAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/files/{job.ResultFileId}/download")).StatusCode);

        var read = await db.RolePermissionGrants.SingleAsync(g => g.Role.Name == "Finance" && g.PermissionCode == ExpensesModule.Read);
        read.ScopeType = DataScopeType.Self;
        await db.SaveChangesAsync();
        await CheckAvailabilityAsync(false);
        var denied = await client.GetAsync($"{path}/result");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal("EXPORT_SCOPE_NARROWED", (await denied.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        db.RolePermissionGrants.Remove(read);
        await db.SaveChangesAsync();
        await CheckAvailabilityAsync(false);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"{path}/result")).StatusCode);
        job.Status = BackgroundJobStatus.Failed;
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"{path}/retry", null)).StatusCode);
        Assert.Equal(1, await db.AuditEvents.CountAsync(a => a.Action == "jobs.download_result"));
    }

    [PostgresFact]
    public async Task UnknownType_IsTerminalAndHasNoRetryOrDownloadPolicy()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("emp.a");
        await using var db = app.CreateDb();
        var owner = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        var job = new BackgroundJob { OwnerId = owner.Id, JobType = "Missing", CreatedAtUtc = DateTime.UtcNow };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        Assert.True(await app.Services.GetRequiredService<JobProcessor>().ProcessNextJobAsync(default));
        await db.Entry(job).ReloadAsync();
        Assert.Equal(BackgroundJobStatus.Failed, job.Status);
        Assert.Equal(1, job.Attempts);
        Assert.Contains("Missing", job.ErrorMessage);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync($"/api/v1/jobs/{job.Id}/retry", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/jobs/{job.Id}/result")).StatusCode);
    }

    [PostgresFact]
    public async Task RegisteredHandler_SharesWorkerTransaction_AndCannotPublishWithoutResultPolicy()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<AppMetrics>();
        services.AddScoped(_ => app.CreateDb());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<JobProcessor>();
        services.AddJobHandler<TestHandler>("TestJob");
        await using var provider = services.BuildServiceProvider(validateScopes: true);
        var worker = provider.GetRequiredService<JobProcessor>();
        var queue = new JobQueue(db, new JobWakeupSignal([]), TimeProvider.System);
        var owner = await db.Users.Select(u => u.Id).FirstAsync();
        var first = await queue.EnqueueAsync(owner, "TestJob", new { }, "batch", default);
        var replay = await queue.EnqueueAsync(owner, "TestJob", new { }, "batch", default);
        Assert.Equal(first, replay);
        Assert.True(await worker.ProcessNextJobAsync(default));
        Assert.Equal(BackgroundJobStatus.Succeeded, (await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == first)).Status);
        Assert.True(await db.Notifications.AnyAsync(n => n.EventKey == first.ToString()));

        var second = await queue.EnqueueAsync(owner, "TestJob", new { }, "file", default);
        Assert.True(await worker.ProcessNextJobAsync(default));
        var failed = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == second);
        Assert.Equal(BackgroundJobStatus.Failed, failed.Status);
        Assert.Contains("缺少结果访问策略", failed.ErrorMessage);
        Assert.False(await db.Notifications.AnyAsync(n => n.EventKey == second.ToString()));
        Assert.Null(failed.ResultFileId);
    }

    private sealed class TestHandler(AppDbContext db) : IJobHandler
    {
        public Task AuthorizeRetryAsync(BackgroundJob job, CancellationToken ct) => throw new NotSupportedException();

        public Task<JobFile?> ExecuteAsync(BackgroundJob job, CancellationToken ct)
        {
            db.Notifications.Add(new Notification
            {
                RecipientId = job.OwnerId, EventKey = job.Id.ToString(), Title = "Test", CreatedAtUtc = DateTime.UtcNow
            });
            return Task.FromResult<JobFile?>(job.DeduplicationKey == "file"
                ? new JobFile(Guid.NewGuid(), "result.txt", "text/plain", new MemoryStream([1]))
                : null);
        }
    }
}
