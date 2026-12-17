using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Jobs;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class ImportMigrationTests
{
    private const string Baseline = "20261213142229_AddMenusAndRoleMenus";
    private const string Migration = "20261214021123_AddExpenseImportSource";
    private static readonly DateTime Created = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static BackgroundJob Import(ApplicationUser owner, params ExpenseImportRowPayload[] rows) => new()
    {
        Id = Guid.NewGuid(), OwnerId = owner.Id, JobType = "ExpenseImport",
        Status = BackgroundJobStatus.Succeeded, PayloadJson = JsonSerializer.Serialize(rows),
        CreatedAtUtc = Created, UpdatedAtUtc = Created
    };

    private static ExpenseRequest Draft(ApplicationUser owner, Guid jobId, int number, string reason) => new()
    {
        Id = Guid.NewGuid(), ApplicantId = owner.Id, DepartmentIdSnapshot = owner.DepartmentId!.Value,
        Amount = 12, Currency = "CNY", Reason = $"[IMP:{jobId:N}:{number}] {reason}",
        CreatedAtUtc = Created, UpdatedAtUtc = Created,
        Actions = [new ExpenseAction
        {
            Action = "Created", ActorId = owner.Id, ActorName = owner.DisplayName,
            Reason = "批量导入创建草稿", CreatedAtUtc = Created
        }]
    };

    private sealed record RestoredJobRow(int Status, string? DeduplicationKey, string? PayloadJson);

    [PostgresFact]
    public async Task JobReceipts_ArchivesExistingKeysOnlyAndRestoresThemOnDowngrade()
    {
        const string beforeReceipts = "20261215050658_AddConcurrencyAndOutbox";
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var owner = await db.Users.AsNoTracking().SingleAsync(u => u.UserName == "emp.a");
        db.ChangeTracker.Clear();
        await db.Database.MigrateAsync(beforeReceipts);
        var keyed = Import(owner, new ExpenseImportRowPayload(1, "12", "CNY", "Old batch"));
        keyed.DeduplicationKey = "before-upgrade";
        var unkeyed = Import(owner);
        var fileId = Guid.NewGuid();
        var active = new BackgroundJob
        {
            Id = Guid.NewGuid(), JobType = "ExpenseExport", OwnerId = owner.Id, Status = BackgroundJobStatus.Succeeded,
            ResultFileId = fileId, CreatedAtUtc = Created, UpdatedAtUtc = Created
        };
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO files ("Id", "StorageKey", "OriginalFileName", "ContentType", "SizeBytes", "OwnerId", "Status", "CreatedAtUtc")
            VALUES ({fileId}, 'active', '', 'application/octet-stream', 0, {owner.Id}, 'Active', {Created})
            """);
        foreach (var row in new[] { keyed, unkeyed, active })
        {
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO jobs ("Id", "JobType", "OwnerId", "Status", "Progress", "Attempts", "MaxAttempts", "DeduplicationKey", "PayloadJson", "ResultFileId", "RowVersion", "CreatedAtUtc", "UpdatedAtUtc")
                VALUES ({row.Id}, {row.JobType}, {row.OwnerId}, {(int)row.Status}, {row.Progress}, {row.Attempts}, {row.MaxAttempts}, {row.DeduplicationKey}, {row.PayloadJson}, {row.ResultFileId}, {row.RowVersion}, {row.CreatedAtUtc}, {row.UpdatedAtUtc})
                """);
        }
        db.ChangeTracker.Clear();
        await db.Database.MigrateAsync();

        var now = Created.AddDays(31);
        var retention = app.Services.GetRequiredService<IOptions<RetentionOptions>>().Value;
        await JobWorkerService.ApplyRetentionAsync(db, retention, now, default);
        await JobWorkerService.ApplyRetentionAsync(db, retention, now, default);
        Assert.Equal(active.Id, await db.Jobs.Select(j => j.Id).SingleAsync());
        var receipt = await db.JobReceipts.AsNoTracking().SingleAsync();
        Assert.Equal(keyed.Id, receipt.Id);
        Assert.Equal(keyed.DeduplicationKey, receipt.DeduplicationKey);

        await db.Database.MigrateAsync(beforeReceipts);
        var restored = await db.Database.SqlQuery<RestoredJobRow>($"""
            SELECT "Status", "DeduplicationKey", "PayloadJson" FROM jobs WHERE "Id" = {keyed.Id}
            """).SingleAsync();
        Assert.Equal((int)BackgroundJobStatus.Succeeded, restored.Status);
        Assert.Equal(keyed.DeduplicationKey, restored.DeduplicationKey);
        Assert.Null(restored.PayloadJson);
    }

    [PostgresFact]
    public async Task Upgrade_OnlyBackfillsVerifiedRowsAndInvalidatesOldEditors()
    {
        await using var app = new PostgresApp();
        using var client = await app.LoginAsync("emp.a");
        await using var db = app.CreateDb();
        var owner = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        var valid = Import(owner, new ExpenseImportRowPayload(1, "\u300012.00\u3000", "\tCNY ", " \u3000Trip\t"));
        var invalid = Import(owner, new ExpenseImportRowPayload(2, "12e0", "CNY", "Trip"));
        var broken = Import(owner);
        broken.PayloadJson = "{";
        var duplicate = Import(owner, new ExpenseImportRowPayload(4, "12", "CNY", "Trip"));
        var repeatedRow = new ExpenseImportRowPayload(5, "12", "CNY", "Trip");
        var ambiguous = Import(owner, repeatedRow, repeatedRow);
        var manualSource = Import(owner, new ExpenseImportRowPayload(6, "12", "CNY", "User text"));
        var manual = Draft(owner, manualSource.Id, 6, "User text");
        manual.Actions.Clear();
        var orphan = Draft(owner, Guid.NewGuid(), 7, "Orphan");
        var verified = Draft(owner, valid.Id, 1, "Trip");
        var originalVersion = verified.RowVersion;
        var preserved = new[]
        {
            Draft(owner, invalid.Id, 2, "Trip"), Draft(owner, broken.Id, 3, "Trip"),
            Draft(owner, duplicate.Id, 4, "Trip"), Draft(owner, duplicate.Id, 4, "Trip"),
            Draft(owner, ambiguous.Id, 5, "Trip"), manual, orphan
        };
        db.Jobs.AddRange(valid, invalid, broken, duplicate, ambiguous, manualSource);
        db.ExpenseRequests.Add(verified);
        db.ExpenseRequests.AddRange(preserved);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        // Source columns are null, so downgrading the fixture leaves the original markers intact.
        await db.Database.MigrateAsync(Baseline);
        await db.Database.MigrateAsync();
        var migrated = await db.ExpenseRequests.AsNoTracking().SingleAsync(e => e.Id == verified.Id);
        Assert.Equal(valid.Id, migrated.ImportJobId);
        Assert.Equal(1, migrated.ImportRowNumber);
        Assert.Equal("Trip", migrated.Reason);
        Assert.NotEqual(originalVersion, migrated.RowVersion);
        Assert.True(migrated.UpdatedAtUtc > Created);
        foreach (var original in preserved)
        {
            var row = await db.ExpenseRequests.AsNoTracking().SingleAsync(e => e.Id == original.Id);
            Assert.Null(row.ImportJobId);
            Assert.Null(row.ImportRowNumber);
            Assert.Equal(original.Reason, row.Reason);
            Assert.Equal(original.RowVersion, row.RowVersion);
            Assert.Equal(Created, row.UpdatedAtUtc);
        }

        var url = $"/api/v1/expenses/{verified.Id}";
        var edit = new { amount = "12", currency = "CNY", reason = "New value", rowVersion = originalVersion };
        var stale = await client.PatchAsJsonAsync(url, edit);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal("EXPENSE_VERSION_CONFLICT", (await stale.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        var fresh = await client.PatchAsJsonAsync(url, edit with { rowVersion = migrated.RowVersion });
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
        Assert.Equal("New value", await db.ExpenseRequests.Where(e => e.Id == verified.Id).Select(e => e.Reason).SingleAsync());
    }

    [PostgresFact]
    public async Task Upgrade_RejectsLostMarkersAndWrongOwnersBeforeReplaying()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var owner = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        var other = await db.Users.SingleAsync(u => u.UserName == "emp.b");
        var job = Import(owner, new ExpenseImportRowPayload(1, "12", "CNY", "Trip"));
        job.Status = BackgroundJobStatus.Failed;
        var expense = Draft(owner, job.Id, 1, "Trip");
        expense.Reason = "Edited without marker";
        db.AddRange(job, expense);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        await db.Database.MigrateAsync(Baseline);

        async Task AssertBlocked(string issue)
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync());
            Assert.Contains(issue, error.MessageText);
            Assert.Contains(expense.Id.ToString(), error.MessageText);
            Assert.DoesNotContain(Migration, await db.Database.GetAppliedMigrationsAsync());
            Assert.Equal(0, await db.Database.SqlQueryRaw<int>("""
                SELECT count(*)::int AS "Value" FROM information_schema.columns
                WHERE table_schema = current_schema() AND table_name = 'expense_requests'
                    AND column_name IN ('ImportJobId', 'ImportRowNumber')
                """).SingleAsync());
        }

        await AssertBlocked("missing or invalid marker");
        var orphan = $"[IMP:{Guid.NewGuid():N}:1] Trip";
        await db.Database.ExecuteSqlAsync($"""
            UPDATE expense_requests SET "Reason" = {orphan} WHERE "Id" = {expense.Id}
            """);
        await AssertBlocked("missing job");
        var marker = $"[IMP:{job.Id:N}:1] Trip";
        await db.Database.ExecuteSqlAsync($"""
            UPDATE expense_requests SET "Reason" = {marker}, "ApplicantId" = {other.Id} WHERE "Id" = {expense.Id}
            """);
        await AssertBlocked("owner or creation mismatch");
        await db.Database.ExecuteSqlAsync($"""
            UPDATE expense_requests SET "ApplicantId" = {owner.Id} WHERE "Id" = {expense.Id}
            """);
        await db.Database.MigrateAsync();
        Assert.Equal(job.Id, (await db.ExpenseRequests.SingleAsync(e => e.Id == expense.Id)).ImportJobId);
    }

    private sealed record StoredExpenseRow(string Reason, Guid RowVersion);

    [PostgresFact]
    public async Task Downgrade_ChecksFullPrefixLengthBeforeChangingAnyRows()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var owner = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        var job = Import(owner);
        var first = Draft(owner, job.Id, 1, "");
        var second = Draft(owner, job.Id, 12345, "");
        var shortPrefix = first.Reason;
        var longPrefix = second.Reason;
        first.ImportJobId = second.ImportJobId = job.Id;
        first.ImportRowNumber = 1;
        second.ImportRowNumber = 12345;
        first.Reason = new string('a', 1000 - shortPrefix.Length);
        second.Reason = new string('b', 1001 - longPrefix.Length);
        db.AddRange(job, first, second);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        // Downgrade to AddExpenseImportSource first; subsequent checks run against the pre-soft-delete schema.
        await db.Database.MigrateAsync(Migration);
        foreach (var length in new[] { second.Reason.Length, 1000 })
        {
            second.Reason = new string('b', length);
            await db.Database.ExecuteSqlAsync($"""
                UPDATE expense_requests SET "Reason" = {second.Reason} WHERE "Id" = {second.Id}
                """);
            var error = await Assert.ThrowsAsync<PostgresException>(() => db.Database.MigrateAsync(Baseline));
            Assert.Contains("1 reasons exceed 1000", error.MessageText);
            Assert.Contains(second.Id.ToString(), error.MessageText);
            Assert.Contains(Migration, await db.Database.GetAppliedMigrationsAsync());
            var stored = await db.Database.SqlQuery<StoredExpenseRow>($"""
                SELECT "Reason", "RowVersion" FROM expense_requests
                WHERE "ImportJobId" = {job.Id}
                ORDER BY "ImportRowNumber"
                """).ToListAsync();
            Assert.Equal(new[] { first.Reason, second.Reason }, stored.Select(e => e.Reason));
            Assert.Equal(new[] { first.RowVersion, second.RowVersion }, stored.Select(e => e.RowVersion));
            Assert.True(await db.Database.SqlQueryRaw<bool>("""
                SELECT to_regclass('"IX_expense_requests_ImportJobId_ImportRowNumber"') IS NOT NULL AS "Value"
                """).SingleAsync());
        }
        second.Reason = new string('b', 1000 - longPrefix.Length);
        await db.Database.ExecuteSqlAsync($"""
            UPDATE expense_requests SET "Reason" = {second.Reason} WHERE "Id" = {second.Id}
            """);
        await db.Database.MigrateAsync(Baseline);
        var restored = await db.Database.SqlQuery<string>($"""
            SELECT "Reason" AS "Value" FROM expense_requests
            WHERE "Id" = {first.Id} OR "Id" = {second.Id}
            """).ToListAsync();
        Assert.Contains(shortPrefix + first.Reason, restored);
        Assert.Contains(longPrefix + second.Reason, restored);
    }
}
