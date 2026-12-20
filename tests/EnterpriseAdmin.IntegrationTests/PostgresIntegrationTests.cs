using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Assets.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.System.Controllers;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class PostgresIntegrationTests
{
    [PostgresFact]
    public async Task PermissionDenied_WritesOneImmediateAuditWithActorAndTrace()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("emp.a");
        await using var db = app.CreateDb();
        var employee = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        var response = await client.GetAsync("/api/v1/audit-events");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("PERMISSION_DENIED", problem.GetProperty("code").GetString());
        var trace = problem.GetProperty("traceId").GetString();
        var audit = Assert.Single(await db.AuditEvents.Where(a => a.TraceId == trace).ToListAsync());
        Assert.Equal(employee.Id, audit.ActorId);
        Assert.Equal(employee.DisplayName, audit.ActorName);
        Assert.Equal("Denied", audit.Outcome);
        Assert.Equal("security.permission_denied", audit.Action);
        Assert.Equal("/api/v1/audit-events", audit.ResourceId);
        var metadata = JsonSerializer.Deserialize<JsonElement>(audit.MetadataJson!);
        Assert.Equal("PERMISSION_DENIED", metadata.GetProperty("failureCode").GetString());
    }

    [PostgresFact]
    public async Task SelfApprovalDenied_KeepsSingleBusinessAudit()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("mgr.a");
        await using var db = app.CreateDb();
        var manager = await db.Users.SingleAsync(u => u.UserName == "mgr.a");
        var expense = new ExpenseRequest
        {
            ApplicantId = manager.Id, DepartmentIdSnapshot = manager.DepartmentId!.Value,
            Status = ExpenseStatus.PendingApproval, Amount = 10, Reason = "Self approval",
            CreatedAtUtc = DateTime.UtcNow, UpdatedAtUtc = DateTime.UtcNow
        };
        db.ExpenseRequests.Add(expense);
        await db.SaveChangesAsync();
        var response = await client.PostAsJsonAsync($"/api/v1/expenses/{expense.Id}/approve", new { expense.RowVersion });
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("EXPENSE_SELF_APPROVAL_FORBIDDEN", problem.GetProperty("code").GetString());
        var trace = problem.GetProperty("traceId").GetString();
        var audit = Assert.Single(await db.AuditEvents.Where(a => a.TraceId == trace).ToListAsync());
        Assert.Equal("security.permission_denied", audit.Action);
        Assert.Equal($"/api/v1/expenses/{expense.Id}/approve", audit.ResourceId);
        Assert.Equal("Denied", audit.Outcome);
        var metadata = JsonSerializer.Deserialize<JsonElement>(audit.MetadataJson!);
        Assert.Equal("EXPENSE_SELF_APPROVAL_FORBIDDEN", metadata.GetProperty("failureCode").GetString());
    }

    [PostgresFact]
    public async Task NotificationCursor_ReturnsEveryIdOnceWhenTimestampsTie()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("emp.a");
        await using var db = app.CreateDb();
        var userId = await db.Users.Where(u => u.UserName == "emp.a").Select(u => u.Id).SingleAsync();
        var now = DateTime.UtcNow;
        var rows = Enumerable.Range(0, 5).Select(i => new Notification
        {
            Id = Guid.NewGuid(), Title = "Tied", RecipientId = userId, EventKey = $"tied-{i}", CreatedAtUtc = now
        }).ToList();
        db.Notifications.AddRange(rows);
        await db.SaveChangesAsync();
        const string url = "/api/v1/notifications?pageSize=2";
        var first = (await client.GetFromJsonAsync<PagedResult<NotificationDto>>(url))!;
        Assert.Equal(2, first.Items.Count);
        Assert.NotNull(first.NextCursor);
        var second = (await client.GetFromJsonAsync<PagedResult<NotificationDto>>($"{url}&cursor={first.NextCursor}"))!;
        Assert.Equal(2, second.Items.Count);
        Assert.NotNull(second.NextCursor);
        var last = (await client.GetFromJsonAsync<PagedResult<NotificationDto>>($"{url}&cursor={second.NextCursor}"))!;
        Assert.Single(last.Items);
        Assert.Null(last.NextCursor);
        var actual = first.Items.Concat(second.Items).Concat(last.Items).Select(n => n.Id);
        Assert.Equal(rows.Select(n => n.Id).OrderDescending(), actual);
    }

    [PostgresFact]
    public async Task Database_CanConnectAndHasNoPendingMigrations()
    {
        // Check the CI migration step itself, not the fixture's automatically migrated schema.
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(PostgresApp.TestConnection).Options);
        Assert.True(await db.Database.CanConnectAsync());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [PostgresFact]
    public async Task BackgroundJob_PartialUniqueIndex_RejectsDuplicateActiveDeduplicationKey()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var ownerId = Guid.NewGuid();
        var dedupKey = $"batch-{Guid.NewGuid():N}";
        var utcNow = DateTime.UtcNow;

        var first = new BackgroundJob
        {
            Id = Guid.NewGuid(),
            JobType = "ExpenseImport",
            OwnerId = ownerId,
            Status = BackgroundJobStatus.Pending,
            DeduplicationKey = dedupKey,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        var duplicate = new BackgroundJob
        {
            Id = Guid.NewGuid(),
            JobType = "ExpenseImport",
            OwnerId = ownerId,
            Status = BackgroundJobStatus.Pending,
            DeduplicationKey = dedupKey,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };

        db.Jobs.Add(first);
        await db.SaveChangesAsync();

        db.Jobs.Add(duplicate);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(Npgsql.PostgresErrorCodes.UniqueViolation, Assert.IsType<Npgsql.PostgresException>(error.InnerException).SqlState);
    }

    [PostgresFact]
    public async Task SoftDelete_HidesExpensesAndAssets_AndAllowsAssetCodeReuse()
    {
        await using var app = new PostgresApp();
        using var empClient = await app.LoginAsync("emp.a");
        using var adminClient = await app.LoginAsync("sysadmin");
        await using var db = app.CreateDb();

        // 1. Soft-delete draft expense via DELETE API
        var createResp = await empClient.PostAsJsonAsync("/api/v1/expenses", new CreateExpenseRequest("150.00", "CNY", "Postgres SoftDelete Draft"));
        createResp.EnsureSuccessStatusCode();
        var createdExpense = (await createResp.Content.ReadFromJsonAsync<ExpenseRequestDto>())!;

        var delExpResp = await empClient.DeleteAsync($"/api/v1/expenses/{createdExpense.Id}?rowVersion={Uri.EscapeDataString(createdExpense.RowVersion)}");
        Assert.Equal(HttpStatusCode.NoContent, delExpResp.StatusCode);

        var getExpAfter = await empClient.GetAsync($"/api/v1/expenses/{createdExpense.Id}");
        Assert.Equal(HttpStatusCode.NotFound, getExpAfter.StatusCode);
        Assert.Null(await db.ExpenseRequests.FirstOrDefaultAsync(e => e.Id == createdExpense.Id));
        Assert.True((await db.ExpenseRequests.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).SingleAsync(e => e.Id == createdExpense.Id)).IsDeleted);

        // 2. Soft-delete asset via DELETE API & verify partial unique index allows reusing AssetCode
        var deptAId = await db.Departments.Where(d => d.Code == "DEPT-A").Select(d => d.Id).SingleAsync();
        var roleId = await db.Roles.Where(r => r.Name == "SystemAdmin").Select(r => r.Id).SingleAsync();
        if (!await db.RolePermissionGrants.AnyAsync(g => g.RoleId == roleId && g.PermissionCode == "assets.manage"))
        {
            db.RolePermissionGrants.Add(new EnterpriseAdmin.Api.Modules.Permissions.Entities.RolePermissionGrant
            {
                Id = Guid.NewGuid(),
                RoleId = roleId,
                PermissionCode = "assets.manage",
                ScopeType = EnterpriseAdmin.Api.Modules.Permissions.Entities.DataScopeType.Company
            });
            await db.SaveChangesAsync();
        }

        var assetCode = $"REUSE-{Guid.NewGuid():N}"[..16];
        var createAsset1 = await adminClient.PostAsJsonAsync("/api/v1/assets", new CreateAssetRequest(assetCode, "旧资产", "IT", deptAId, null));
        createAsset1.EnsureSuccessStatusCode();
        var asset1 = (await createAsset1.Content.ReadFromJsonAsync<AssetDetailDto>())!;

        var delAssetResp = await adminClient.DeleteAsync($"/api/v1/assets/{asset1.Id}?rowVersion={Uri.EscapeDataString(asset1.RowVersion)}");
        Assert.Equal(HttpStatusCode.NoContent, delAssetResp.StatusCode);
        Assert.Null(await db.Assets.FirstOrDefaultAsync(a => a.Id == asset1.Id));

        var createAsset2 = await adminClient.PostAsJsonAsync("/api/v1/assets", new CreateAssetRequest(assetCode, "复用编码新资产", "IT", deptAId, null));
        createAsset2.EnsureSuccessStatusCode();
        var asset2 = (await createAsset2.Content.ReadFromJsonAsync<AssetDetailDto>())!;
        Assert.NotEqual(asset1.Id, asset2.Id);
        Assert.Equal(assetCode, asset2.AssetCode);
    }
}
