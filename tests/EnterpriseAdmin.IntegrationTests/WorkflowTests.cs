using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Jobs;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class WorkflowTests(PostgresApp app) : IClassFixture<PostgresApp>
{
    [PostgresFact]
    public Task ConcurrentApprovals_OnlyOneCommitsWithItsAuditAndNotification() =>
        AssertConcurrentApprovalAsync(app, "mgr.a");

    [PostgresFact]
    public async Task TwoDepartmentManagers_OnlyOneApprovalCommits()
    {
        await using var isolated = new PostgresApp();
        await using var db = isolated.CreateDb();
        var second = await db.Users.SingleAsync(u => u.UserName == "mgr.b");
        second.DepartmentId = await db.Users.Where(u => u.UserName == "mgr.a").Select(u => u.DepartmentId).SingleAsync();
        await db.SaveChangesAsync();
        await AssertConcurrentApprovalAsync(isolated, "mgr.b");
    }

    private static async Task AssertConcurrentApprovalAsync(PostgresApp host, string secondManager)
    {
        using var first = await host.LoginAsync("mgr.a");
        using var second = await host.LoginAsync(secondManager);
        await using var db = host.CreateDb();
        var applicant = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        var expense = new ExpenseRequest
        {
            ApplicantId = applicant.Id, DepartmentIdSnapshot = applicant.DepartmentId!.Value,
            Status = ExpenseStatus.PendingApproval, Amount = 12, Reason = "Concurrent approval",
            CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow
        };
        db.ExpenseRequests.Add(expense);
        await db.SaveChangesAsync();
        var url = $"/api/v1/expenses/{expense.Id}/approve";
        var request = new { expense.RowVersion };
        var responses = await Task.WhenAll(first.PostAsJsonAsync(url, request), second.PostAsJsonAsync(url, request));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        var conflict = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("EXPENSE_VERSION_CONFLICT", (await conflict.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        await db.Entry(expense).ReloadAsync();
        Assert.Equal(ExpenseStatus.Approved, expense.Status);
        Assert.NotEqual(request.RowVersion, expense.RowVersion);
        Assert.Equal(1, await db.ExpenseActions.CountAsync(a => a.ExpenseRequestId == expense.Id && a.Action == "Approved"));
        await PostgresApp.WaitUntilAsync(() =>
            db.AuditEvents.AnyAsync(a => a.ResourceId == expense.Id.ToString() && a.Action == "expenses.approve" && a.Outcome == "Success"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(a => a.ResourceId == expense.Id.ToString()
            && a.Action == "expenses.approve" && a.Outcome == "Success"));
        Assert.Equal(1, await db.Notifications.CountAsync(n => n.RecipientId == applicant.Id && n.LinkUrl == $"/expenses/{expense.Id}"));
    }

    [PostgresFact]
    public async Task Import_ReExecutionPreservesEditsAndRejectsDuplicateNumbers()
    {
        using var client = await app.LoginAsync("emp.a");
        await using var db = app.CreateDb();
        var row = new ExpenseImportRowPayload(1, "12.00", "CNY", "Same reason");
        const string url = "/api/v1/expenses/imports";
        var invalid = await client.PostAsJsonAsync(url, new { rows = new[] { row, row } });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("INVALID_IMPORT_ROW", (await invalid.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var response = await client.PostAsJsonAsync(url, new { rows = new[] { row, row with { RowNumber = 2 } } });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var jobId = (await response.Content.ReadFromJsonAsync<EnqueuedJobResponse>())!.JobId;
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ExpenseImportJob>().RunAsync(jobId, default);
        }
        var imported = db.ExpenseRequests.Where(e => e.ImportJobId == jobId).OrderBy(e => e.ImportRowNumber);
        var drafts = await imported.ToListAsync();
        Assert.Equal(new int?[] { 1, 2 }, drafts.Select(e => e.ImportRowNumber));
        Assert.All(drafts, d => Assert.Equal(row.Reason, d.Reason));
        drafts[0].Reason = "Edited";
        var job = await db.Jobs.SingleAsync(j => j.Id == jobId);
        Assert.Equal(BackgroundJobStatus.Succeeded, job.Status);
        await db.SaveChangesAsync();
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<ExpenseImportJob>().RunAsync(jobId, default);
        }
        await db.Entry(job).ReloadAsync();
        Assert.Equal(BackgroundJobStatus.Succeeded, job.Status);
        Assert.Equal(new[] { "Edited", row.Reason }, await imported.Select(e => e.Reason).ToArrayAsync());
        await PostgresApp.WaitUntilAsync(() =>
            db.AuditEvents.AnyAsync(a => a.ResourceId == jobId.ToString() && a.Action == "expenses.enqueueimport" && a.Outcome == "Success"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(a => a.ResourceId == jobId.ToString() && a.Action == "expenses.enqueueimport" && a.Outcome == "Success"));
        var dto = await client.GetFromJsonAsync<JsonElement>($"/api/v1/expenses/{drafts[0].Id}");
        Assert.False(dto.TryGetProperty("importJobId", out _));
        Assert.False(dto.TryGetProperty("importRowNumber", out _));
    }

    [PostgresFact]
    public async Task ConcurrentImportWrites_OnlyOneCommitsPerSourceRow()
    {
        await using var db = app.CreateDb();
        await using var other = app.CreateDb();
        var applicant = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        var source = Guid.NewGuid();
        foreach (var context in new[] { db, other })
        {
            context.ExpenseRequests.Add(new ExpenseRequest
            {
                ApplicantId = applicant.Id, DepartmentIdSnapshot = applicant.DepartmentId!.Value,
                Amount = 1, Reason = "Concurrent import", ImportJobId = source, ImportRowNumber = 1,
                CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow
            });
        }
        var writes = new[] { db.SaveChangesAsync(), other.SaveChangesAsync() };
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => Task.WhenAll(writes));
        Assert.Equal("IX_expense_requests_ImportJobId_ImportRowNumber", Assert.IsType<PostgresException>(error.InnerException).ConstraintName);
        Assert.Equal(1, await Assert.Single(writes, t => t.IsCompletedSuccessfully));
        Assert.Equal(1, await db.ExpenseRequests.CountAsync(e => e.ImportJobId == source));
    }

    [PostgresFact]
    public async Task UserWritesAndRoleGrants_PersistChangesAndAuditOnlySuccessfulOperations()
    {
        using var client = await app.LoginAsync("sysadmin");
        await using var db = app.CreateDb();
        var name = $"test{Guid.NewGuid():N}";
        var roleResponse = await client.PostAsJsonAsync("/api/v1/roles", new { name });
        Assert.Equal(HttpStatusCode.Created, roleResponse.StatusCode);
        var role = (await roleResponse.Content.ReadFromJsonAsync<RoleSummaryDto>())!;
        var menuId = await db.MenuItems.Select(m => m.Id).FirstAsync();
        var grants = new
        {
            role.RowVersion, menuIds = new[] { menuId },
            grants = new[] { new { permissionCode = "expenses.read", scopeType = "Self" } }
        };
        var url = $"/api/v1/roles/{role.Id}/grants";
        var updated = await client.PutAsJsonAsync(url, grants);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var saved = (await updated.Content.ReadFromJsonAsync<RoleSummaryDto>())!;
        Assert.NotEqual(role.RowVersion, saved.RowVersion);
        Assert.Equal("Self", Assert.Single(saved.Grants).ScopeType);
        Assert.Equal(menuId, Assert.Single(saved.MenuIds));
        var stale = await client.PutAsJsonAsync(url, grants);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("ROLE_VERSION_CONFLICT", (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        await PostgresApp.WaitUntilAsync(() =>
            db.AuditEvents.AnyAsync(a => a.ResourceId == role.Id.ToString() && a.Action == "permissions.updaterolegrants" && a.Outcome == "Success"));
        Assert.Equal(1, await db.AuditEvents.CountAsync(a => a.ResourceId == role.Id.ToString() && a.Action == "permissions.updaterolegrants" && a.Outcome == "Success"));

        var created = await client.PostAsJsonAsync("/api/v1/users", new
        {
            userName = name, displayName = name, email = $"{name}@example.org", initialPassword = $"Init1!{Guid.NewGuid():N}",
            departmentId = await db.Departments.Select(d => d.Id).FirstAsync()
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var user = (await created.Content.ReadFromJsonAsync<UserSummaryDto>())!;
        var path = $"/api/v1/users/{user.Id}";
        Assert.Equal(path, created.Headers.Location!.ToString());
        Assert.Equal(HttpStatusCode.OK, (await client.PatchAsJsonAsync(path, new { displayName = "Edited" })).StatusCode);
        var assigned = await client.PutAsJsonAsync($"{path}/roles", new { roleIds = new[] { role.Id } });
        Assert.Equal(HttpStatusCode.OK, assigned.StatusCode);
        Assert.Equal(name, Assert.Single((await assigned.Content.ReadFromJsonAsync<UserSummaryDto>())!.Roles));
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"{path}/disable", null)).StatusCode);
        Assert.False(await db.Users.AnyAsync(u => u.Id == user.Id && u.IsActive));
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"{path}/enable", null)).StatusCode);
        Assert.True(await db.Users.AnyAsync(u => u.Id == user.Id && u.IsActive && u.DisplayName == "Edited"));
        await PostgresApp.WaitUntilAsync(async () =>
            await db.AuditEvents.CountAsync(a => a.ResourceId == user.Id.ToString() && a.Outcome == "Success") == 5);
        var actions = await db.AuditEvents.Where(a => a.ResourceId == user.Id.ToString() && a.Outcome == "Success")
            .Select(a => a.Action).ToListAsync();
        Assert.Equal(["users.assignroles", "users.create", "users.disable", "users.enable", "users.update"], actions.Order());
    }

    [PostgresFact]
    public async Task Export_OnlyPublishesCompleteResultsWithinLimit()
    {
        using var client = await app.LoginAsync("finance");
        await using var db = app.CreateDb();
        var applicant = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        foreach (var count in new[] { 0, 99, 100, 101 })
        {
            var keyword = Guid.NewGuid().ToString("N");
            db.ExpenseRequests.AddRange(Enumerable.Range(0, count).Select(i => new ExpenseRequest
            {
                ApplicantId = applicant.Id, DepartmentIdSnapshot = applicant.DepartmentId!.Value,
                Amount = 10, Reason = $"{keyword}-{i}", CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow
            }));
            await db.SaveChangesAsync();
            var response = await client.PostAsJsonAsync("/api/v1/expenses/exports", new { keyword });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            var id = (await response.Content.ReadFromJsonAsync<EnqueuedJobResponse>())!.JobId;
            using (var scope = app.Services.CreateScope())
            {
                await scope.ServiceProvider.GetRequiredService<ExpenseExportJob>().RunAsync(id, default);
            }
            var job = await db.Jobs.SingleAsync(j => j.Id == id);
            if (count > 100)
            {
                Assert.Equal(BackgroundJobStatus.Failed, job.Status);
                Assert.Contains("100", job.ErrorMessage);
                Assert.Contains("缩小筛选范围", job.ErrorMessage);
                Assert.Null(job.ResultFileId);
                Assert.False(await db.Files.AnyAsync(f => f.RelatedResourceId == id.ToString()));
            }
            else
            {
                Assert.Equal(BackgroundJobStatus.Succeeded, job.Status);
                var csv = await client.GetStringAsync($"/api/v1/jobs/{id}/result");
                Assert.Equal(count + 1, csv.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
                await PostgresApp.WaitUntilAsync(() =>
                    db.AuditEvents.AnyAsync(a => a.ResourceId == id.ToString() && a.Action == "jobs.downloadresult" && a.Outcome == "Success"));
                Assert.Equal(1, await db.AuditEvents.CountAsync(a => a.ResourceId == id.ToString() && a.Action == "jobs.downloadresult" && a.Outcome == "Success"));
            }
        }
    }
}
