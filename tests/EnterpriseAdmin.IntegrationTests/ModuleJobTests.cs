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
    public async Task ImportBatch_DeduplicatesConcurrentRequestsAndIsolatesOwners()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("emp.a");
        using var peer = await app.LoginAsync("emp.b");
        await using var db = app.CreateDb();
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
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ExpenseImportJob>().RunAsync(original.JobId, default);
        }
        Assert.Equal(original, await ImportAsync(client));
        var status = await client.GetFromJsonAsync<BackgroundJobDto>(original.StatusUrl);
        Assert.Equal("Succeeded", status!.Status);
        Assert.Equal(1, await db.ExpenseRequests.CountAsync(e => e.Reason == row.Reason));
        Assert.Equal(status, await client.GetFromJsonAsync<BackgroundJobDto>(original.StatusUrl));
        Assert.Equal(HttpStatusCode.NotFound, (await peer.GetAsync(original.StatusUrl)).StatusCode);
        Assert.NotEqual(original.JobId, (await ImportAsync(peer)).JobId);
    }

    [PostgresFact]
    public async Task ImportBatch_FailedJobCanBeReplacedWithSameDeduplicationKey()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("emp.a");
        await using var db = app.CreateDb();
        var owner = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        var failed = new BackgroundJob
        {
            OwnerId = owner.Id, JobType = ExpenseImportJob.JobType, DeduplicationKey = "retry-batch",
            Status = BackgroundJobStatus.Failed, CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow
        };
        db.Jobs.Add(failed);
        await db.SaveChangesAsync();

        var rows = new[] { new ExpenseImportRowPayload(1, "10.00", "CNY", "Retry batch") };
        using var scope = app.Services.CreateScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<UserJobDispatcher>();
        var replacement = await dispatcher.EnqueueAsync<ExpenseImportJob>(
            owner.Id, failed.JobType, rows, failed.DeduplicationKey, (j, id, ct) => j.RunAsync(id, ct), default);
        Assert.NotEqual(failed.Id, replacement);
        await scope.ServiceProvider.GetRequiredService<ExpenseImportJob>().RunAsync(replacement, default);
        Assert.Equal(BackgroundJobStatus.Succeeded, (await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == replacement)).Status);
    }

    [PostgresFact]
    public async Task Retention_UsesSameEffectiveDaysForSettingsAndNewFiles()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");
        using var finance = await app.LoginAsync("finance");
        await using var db = app.CreateDb();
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
            using (var scope = app.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<ExpenseExportJob>().RunAsync(job.JobId, default);
            }
            var file = await db.Files.SingleAsync(f => f.RelatedResourceId == job.JobId.ToString());
            Assert.Equal(TimeSpan.FromDays(days), file.ExpiresAtUtc - file.CreatedAtUtc);
        }

        await VerifyDays(14);
        var patch = await admin.PatchAsJsonAsync("/api/v1/settings", new { settings = new Dictionary<string, string> { [key] = "3" } });
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        await VerifyDays(3);
        await PostgresApp.WaitUntilAsync(() =>
            db.AuditEvents.AnyAsync(a => a.Action == "settings.update" && a.Outcome == "Success"));
        Assert.Single(await db.AuditEvents.Where(a => a.Action == "settings.update" && a.Outcome == "Success").ToListAsync());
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
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ExpenseExportJob>().RunAsync(job.JobId, default);
        }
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
        Assert.Equal(1, await MaintenanceJobs.CleanupExpiredFilesAsync(db,
            app.Services.GetRequiredService<IFileStorage>(), DateTime.UtcNow, default));
        await VerifyAsync(false);
    }

    [PostgresFact]
    public async Task HistoricalExport_UsesCurrentScopeForExecutionAndDownload()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("finance");
        await using var db = app.CreateDb();
        var owner = await db.Users.SingleAsync(u => u.UserName == "finance");
        var job = new BackgroundJob
        {
            OwnerId = owner.Id, JobType = "ExpenseExport", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow,
            PayloadJson = """{"Status":null,"MineOnly":false,"Keyword":"[B1]","ScopeSnapshot":null}"""
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ExpenseExportJob>().RunAsync(job.Id, default);
        }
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
        await PostgresApp.WaitUntilAsync(() =>
            db.AuditEvents.AnyAsync(a => a.Action == "jobs.downloadresult" && a.Outcome == "Success"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(a => a.Action == "jobs.downloadresult" && a.Outcome == "Success"));
    }

    [PostgresFact]
    public async Task UnknownType_HasNoDownloadPolicy()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("emp.a");
        await using var db = app.CreateDb();
        var owner = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        var job = new BackgroundJob
        {
            OwnerId = owner.Id, JobType = "Missing", Status = BackgroundJobStatus.Failed,
            ErrorMessage = "Unknown type Missing", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        var dto = await client.GetFromJsonAsync<BackgroundJobDto>($"/api/v1/jobs/{job.Id}");
        Assert.False(dto!.CanDownloadResult);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/jobs/{job.Id}/result")).StatusCode);
    }

    [PostgresFact]
    public async Task HangfireDashboard_AllowsSystemAdminAndDeniesNonAdminOrAnonymous()
    {
        await using var app = new PostgresApp();
        using var anon = app.CreateClient();
        using var emp = await app.LoginAsync("emp.a");
        using var admin = await app.LoginAsync("sysadmin");

        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.GetAsync("/hangfire")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await emp.GetAsync("/hangfire")).StatusCode);
        var adminResp = await admin.GetAsync("/hangfire");
        Assert.Equal(HttpStatusCode.OK, adminResp.StatusCode);
        var html = await adminResp.Content.ReadAsStringAsync();
        Assert.Contains("Hangfire", html, StringComparison.OrdinalIgnoreCase);
    }

    [PostgresFact]
    public async Task RecurringTasks_CrudToggleTriggerBuiltInProtectionAndExecutor_WorkEndToEnd()
    {
        await using var app = new PostgresApp();
        using var emp = await app.LoginAsync("emp.a");
        using var admin = await app.LoginAsync("sysadmin");
        await using var db = app.CreateDb();

        // 1. Non-admin is denied access
        Assert.Equal(HttpStatusCode.Forbidden, (await emp.GetAsync("/api/v1/recurring-tasks")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await emp.GetAsync("/api/v1/recurring-tasks/templates")).StatusCode);

        // 2. Reconcile built-in recurring tasks and verify protection
        using (var scope = app.Services.CreateScope())
        {
            var registrar = scope.ServiceProvider.GetRequiredService<RecurringJobsRegistrar>();
            await registrar.ReconcileAsync(default);
        }

        var templates = await admin.GetFromJsonAsync<List<RecurringTaskTemplateDto>>("/api/v1/recurring-tasks/templates");
        Assert.Contains(templates!, t => t.TemplateKey == MaintenanceJobs.FileCleanupRecurringId && t.ModuleEnabled);
        Assert.Contains(templates!, t => t.TemplateKey == "positions.export" && t.ModuleEnabled);

        var initialList = await admin.GetFromJsonAsync<PagedResult<RecurringTaskDto>>("/api/v1/recurring-tasks");
        var builtIn = Assert.Single(initialList!.Items, x => x.TaskKey == MaintenanceJobs.FileCleanupRecurringId);
        Assert.True(builtIn.IsBuiltIn);
        Assert.NotNull(builtIn.NextExecutionUtc);

        var delBuiltIn = await admin.DeleteAsync($"/api/v1/recurring-tasks/{builtIn.Id}");
        Assert.Equal(HttpStatusCode.Conflict, delBuiltIn.StatusCode);
        Assert.Equal("BUILTIN_TASK_PROTECTED", (await delBuiltIn.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());

        // 3. Create custom recurring position export task, toggle, trigger, execute handler
        var createResp = await admin.PostAsJsonAsync("/api/v1/recurring-tasks", new CreateRecurringTaskRequest(
            TaskKey: "positions.daily-sync",
            Name: "每日岗位导出",
            Description: "集成测试定时导出",
            TemplateKey: "positions.export",
            CronExpression: "0 3 * * *",
            Timezone: "Asia/Shanghai",
            PayloadJson: """{"isActive":true}""",
            IsEnabled: true));
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        var created = (await createResp.Content.ReadFromJsonAsync<RecurringTaskDto>())!;
        Assert.Equal("positions.daily-sync", created.TaskKey);
        Assert.NotNull(created.NextExecutionUtc);

        // Toggle off -> Trigger blocked 409
        var toggledOff = await (await admin.PostAsJsonAsync($"/api/v1/recurring-tasks/{created.Id}/toggle", new ToggleRecurringTaskRequest(false)))
            .EnsureSuccessStatusCode().Content.ReadFromJsonAsync<RecurringTaskDto>();
        Assert.False(toggledOff!.IsEnabled);
        Assert.Null(toggledOff.NextExecutionUtc);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsync($"/api/v1/recurring-tasks/{created.Id}/trigger", null)).StatusCode);

        // Toggle on -> Trigger accepted & executor stages BackgroundJob
        (await admin.PostAsJsonAsync($"/api/v1/recurring-tasks/{created.Id}/toggle", new ToggleRecurringTaskRequest(true))).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Accepted, (await admin.PostAsync($"/api/v1/recurring-tasks/{created.Id}/trigger", null)).StatusCode);

        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<RecurringTaskExecutor>().ExecuteAsync(created.Id, default);
        }

        Assert.True(await db.Jobs.AnyAsync(j => j.JobType == "positions.export"));
        Assert.Equal(HttpStatusCode.NoContent, (await admin.DeleteAsync($"/api/v1/recurring-tasks/{created.Id}")).StatusCode);
    }
}
