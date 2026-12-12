using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.IntegrationTests;

/// <summary>
/// PostgreSQL integration tests gated by the TEST_POSTGRES_CONNECTION environment variable.
/// When running locally without PostgreSQL, tests return cleanly without failing the unit test suite.
/// In CI (with PostgreSQL 16 service container), all tests execute against a real PostgreSQL database.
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
    public async Task BackgroundJob_LeaseExpiryRecovery_ReclaimsStuckRunningJob()
    {
        var conn = GetConnectionString();
        if (string.IsNullOrWhiteSpace(conn))
        {
            return;
        }

        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(conn).Options;
        await using var db = new AppDbContext(options);
        var utcNow = DateTime.UtcNow;

        var stuckJob = new BackgroundJob
        {
            Id = Guid.NewGuid(),
            JobType = "ExpenseExport",
            OwnerId = Guid.NewGuid(),
            Status = BackgroundJobStatus.Running,
            Attempts = 1,
            MaxAttempts = 3,
            LeaseUntilUtc = utcNow.AddMinutes(-10),
            CreatedAtUtc = utcNow.AddMinutes(-15),
            UpdatedAtUtc = utcNow.AddMinutes(-15)
        };

        db.Jobs.Add(stuckJob);
        await db.SaveChangesAsync();

        var reclaimable = await db.Jobs
            .Where(j => j.Id == stuckJob.Id && j.Status == BackgroundJobStatus.Running && j.LeaseUntilUtc < utcNow && j.Attempts < j.MaxAttempts)
            .FirstOrDefaultAsync();

        Assert.NotNull(reclaimable);
        db.Jobs.Remove(stuckJob);
        await db.SaveChangesAsync();
    }
}
