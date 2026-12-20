using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class JobResultTests
{
    [PostgresFact]
    public async Task WriteFailureNeverCommitsResultOrHandlerChanges_AndRecordsFailure()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        using var scope = app.Services.CreateScope();
        var storage = new TestStorage(app.Services.GetRequiredService<IFileStorage>());
        var owner = await db.Users.Select(u => u.Id).FirstAsync();

        var job = new BackgroundJob
        {
            Id = Guid.CreateVersion7(),
            OwnerId = owner,
            JobType = "TestResult",
            Status = BackgroundJobStatus.Pending,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();

        var runner = new JobExecutionHelper(
            db,
            app.Services.GetRequiredService<AppMetrics>(),
            TimeProvider.System,
            scope.ServiceProvider.GetRequiredService<ISystemSettingsReader>(),
            NullLogger<JobExecutionHelper>.Instance,
            storage);

        storage.BeforeWrite = (_, _) => throw new IOException("write interrupted");
        await Assert.ThrowsAsync<IOException>(() => runner.RunAsync(job.Id, (j, _) =>
        {
            db.Notifications.Add(new Notification
            {
                RecipientId = j.OwnerId,
                EventKey = j.Id.ToString(),
                Title = "Test",
                CreatedAtUtc = DateTime.UtcNow
            });
            return Task.FromResult<JobFile?>(new JobFile(Guid.NewGuid(), "result.csv", "text/csv", new MemoryStream([1])));
        }, default));

        var failed = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == job.Id);
        Assert.Equal(BackgroundJobStatus.Failed, failed.Status);
        Assert.Equal(SafeErrorSummary.GenericJobExecutionFailure, failed.ErrorMessage);
        Assert.DoesNotContain("write interrupted", failed.ErrorMessage, StringComparison.Ordinal);
        Assert.Null(failed.ResultFileId);
        Assert.False(await db.Notifications.AnyAsync(n => n.EventKey == job.Id.ToString()));
    }

    [PostgresFact]
    public async Task CleanupRemovesExpiredUnlinkedTempAndStaleStagingFiles_WhilePreservingLinkedFiles()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var storage = Assert.IsType<LocalFileStorage>(app.Services.GetRequiredService<IFileStorage>());
        var now = DateTime.UtcNow;
        var job = new BackgroundJob
        {
            Id = Guid.NewGuid(),
            OwnerId = await db.Users.Select(u => u.Id).FirstAsync(),
            JobType = "TestResult",
            Status = BackgroundJobStatus.Running,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        StoredFile CreateFile(string status, DateTime? expiresAt) => new()
        {
            Id = Guid.NewGuid(),
            OwnerId = job.OwnerId,
            Status = status,
            StorageKey = storage.CreateKey(".csv"),
            CreatedAtUtc = now,
            ExpiresAtUtc = expiresAt,
            OriginalFileName = "result.csv",
            RelatedResourceType = "Job",
            RelatedResourceId = job.Id.ToString()
        };
        var expiredUnlinked = CreateFile("Active", now.AddMinutes(-1));
        var futureActive = CreateFile("Active", now.AddMinutes(10));
        var linked = CreateFile("Active", now.AddMinutes(-1));
        db.Add(job);
        db.Files.AddRange(expiredUnlinked, futureActive, linked);
        db.FileLinks.Add(new FileLink
        {
            Id = Guid.NewGuid(),
            FileId = linked.Id,
            ResourceType = "Document",
            ResourceId = Guid.NewGuid().ToString(),
            CreatedById = job.OwnerId,
            CreatedAtUtc = now,
            Purpose = "attachment"
        });
        await db.SaveChangesAsync();

        foreach (var file in new[] { expiredUnlinked, futureActive, linked })
        {
            await storage.WriteAsync(file.StorageKey, new MemoryStream([1]), default);
        }

        Assert.Equal(1, await MaintenanceJobs.CleanupExpiredFilesAsync(db, storage, now, default));
        Assert.Equal("Expired", (await db.Files.AsNoTracking().SingleAsync(f => f.Id == expiredUnlinked.Id)).Status);
        Assert.Equal("Active", (await db.Files.AsNoTracking().SingleAsync(f => f.Id == futureActive.Id)).Status);
        Assert.Equal("Active", (await db.Files.AsNoTracking().SingleAsync(f => f.Id == linked.Id)).Status);
        Assert.False(File.Exists(storage.ResolveSafePath(expiredUnlinked.StorageKey)));
        Assert.True(File.Exists(storage.ResolveSafePath(futureActive.StorageKey)));
        Assert.True(File.Exists(storage.ResolveSafePath(linked.StorageKey)));
    }

    private sealed class TestStorage(IFileStorage storage) : IFileStorage
    {
        public Func<string, CancellationToken, Task>? BeforeWrite { get; set; }
        public long MaxUploadSizeBytes => storage.MaxUploadSizeBytes;
        public string CreateKey(string extension) => storage.CreateKey(extension);
        public async Task WriteAsync(string storageKey, Stream content, CancellationToken ct)
        {
            if (BeforeWrite is not null) await BeforeWrite(storageKey, ct);
            await storage.WriteAsync(storageKey, content, ct);
        }
        public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct) => storage.OpenReadAsync(storageKey, ct);
        public Task DeleteAsync(string storageKey, CancellationToken ct) => storage.DeleteAsync(storageKey, ct);
    }
}
