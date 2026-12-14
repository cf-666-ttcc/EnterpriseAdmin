using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class PostgresIntegrationTests
{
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
    public async Task BackgroundJob_LeaseExpiryRecovery_AtomicallyReclaimsStuckRunningJob()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        using var metrics = new AppMetrics();
        var utcNow = DateTime.UtcNow;
        var initialVersion = Guid.NewGuid();

        var stuckJob = new BackgroundJob
        {
            Id = Guid.NewGuid(),
            JobType = "ExpenseExport",
            OwnerId = Guid.NewGuid(),
            Status = BackgroundJobStatus.Running,
            Attempts = 1,
            MaxAttempts = 3,
            LeaseUntilUtc = utcNow.AddMinutes(-10),
            RowVersion = initialVersion,
            CreatedAtUtc = utcNow.AddMinutes(-15),
            UpdatedAtUtc = utcNow.AddMinutes(-15)
        };

        db.Jobs.Add(stuckJob);
        await db.SaveChangesAsync();

        var claimed = await JobWorkerService.TryClaimNextJobAsync(db, utcNow, metrics, CancellationToken.None);
        Assert.NotNull(claimed);
        Assert.Equal(stuckJob.Id, claimed.Id);
        Assert.Equal(BackgroundJobStatus.Running, claimed.Status);
        Assert.Equal(2, claimed.Attempts);
        Assert.NotEqual(initialVersion, claimed.RowVersion);
        Assert.True(claimed.LeaseUntilUtc > utcNow);
    }

    [PostgresFact]
    public async Task PollAndDispose_LeaveOtherSchemaUntouched()
    {
        await using var app = new PostgresApp();
        await using var sentinelDb = app.CreateDb();
        var now = DateTime.UtcNow;
        var sentinel = new BackgroundJob
        {
            JobType = "ExpenseImport", OwnerId = Guid.NewGuid(), Status = BackgroundJobStatus.Running,
            Attempts = 3, LeaseUntilUtc = now.AddMinutes(-1), CreatedAtUtc = now, UpdatedAtUtc = now
        };
        sentinelDb.Jobs.Add(sentinel);
        await sentinelDb.SaveChangesAsync();
        var version = sentinel.RowVersion;
        await using (var isolated = new PostgresApp())
        {
            await using var db = isolated.CreateDb();
            using var metrics = new AppMetrics();
            Assert.Null(await JobWorkerService.TryClaimNextJobAsync(db, now, metrics, default));
            Assert.Empty(await db.Jobs.ToListAsync());
        }
        await sentinelDb.Entry(sentinel).ReloadAsync();
        Assert.Equal(BackgroundJobStatus.Running, sentinel.Status);
        Assert.Equal(version, sentinel.RowVersion);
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
}
