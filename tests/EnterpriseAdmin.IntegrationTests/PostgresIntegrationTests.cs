using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.IntegrationTests;

/// <summary>
/// PostgreSQL integration tests gated by the TEST_POSTGRES_CONNECTION environment variable.
/// When running locally without PostgreSQL, tests return cleanly without failing the unit test suite.
/// In CI (with PostgreSQL 16 service container + EF migrations applied), all tests execute against PostgreSQL.
/// </summary>
public sealed class PostgresIntegrationTests
{
    private static string? GetConnectionString() =>
        Environment.GetEnvironmentVariable("TEST_POSTGRES_CONNECTION");

    [Fact]
    public async Task Database_CanConnectAndApplyModel_WhenPostgresConnectionProvided()
    {
        var conn = GetConnectionString();
        if (string.IsNullOrWhiteSpace(conn))
        {
            return;
        }

        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(conn).Options;
        await using var db = new AppDbContext(options);
        Assert.True(await db.Database.CanConnectAsync());
    }

    [Fact]
    public async Task BackgroundJob_LeaseExpiryRecovery_AtomicallyReclaimsStuckRunningJob()
    {
        var conn = GetConnectionString();
        if (string.IsNullOrWhiteSpace(conn))
        {
            return;
        }

        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(conn).Options;
        await using var db = new AppDbContext(options);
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

        try
        {
            var claimed = await JobWorkerService.TryClaimNextJobAsync(db, utcNow, CancellationToken.None);
            Assert.NotNull(claimed);
            Assert.Equal(stuckJob.Id, claimed!.Id);
            Assert.Equal(BackgroundJobStatus.Running, claimed.Status);
            Assert.Equal(2, claimed.Attempts);
            Assert.NotEqual(initialVersion, claimed.RowVersion);
            Assert.True(claimed.LeaseUntilUtc > utcNow);
        }
        finally
        {
            await db.Jobs.Where(j => j.Id == stuckJob.Id).ExecuteDeleteAsync();
        }
    }

    [Fact]
    public async Task BackgroundJob_PartialUniqueIndex_RejectsDuplicateActiveDeduplicationKey()
    {
        var conn = GetConnectionString();
        if (string.IsNullOrWhiteSpace(conn))
        {
            return;
        }

        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(conn).Options;
        await using var db = new AppDbContext(options);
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

        try
        {
            db.Jobs.Add(duplicate);
            await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        }
        finally
        {
            db.ChangeTracker.Clear();
            await db.Jobs.Where(j => j.OwnerId == ownerId).ExecuteDeleteAsync();
        }
    }
}
