using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class JobResultTests
{
    [PostgresFact]
    public async Task RegistrationAndWriteFailuresNeverPublishOrCommitHandlerChanges()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var storage = new TestStorage(app.Services.GetRequiredService<IFileStorage>());
        await using var services = WorkerServices(app, storage);
        var processor = services.GetRequiredService<JobProcessor>();
        var owner = await db.Users.Select(u => u.Id).FirstAsync();
        var queue = new JobQueue(db, new JobWakeupSignal([]), TimeProvider.System);

        // A duplicate server key must fail registration without touching the existing object.
        var original = new StoredFile { Id = Guid.NewGuid(), StorageKey = storage.CreateKey(".csv"),
            OwnerId = owner, OriginalFileName = "original.csv", CreatedAtUtc = DateTime.UtcNow };
        db.Files.Add(original);
        await db.SaveChangesAsync();
        storage.FixedKey = original.StorageKey;
        var first = await queue.EnqueueAsync(owner, "TestResult", new { }, "registration", default);
        Assert.True(await processor.ProcessNextJobAsync(default));
        Assert.Equal(0, storage.Writes);
        var failure = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == first);
        Assert.Equal(BackgroundJobStatus.Pending, failure.Status);
        Assert.NotEmpty(failure.ErrorMessage!);
        Assert.Null(failure.ResultFileId);

        storage.FixedKey = null;
        storage.BeforeWrite = (_, _) => throw new IOException("write interrupted");
        var second = await queue.EnqueueAsync(owner, "TestResult", new { }, "write", default);
        Assert.True(await processor.ProcessNextJobAsync(default));
        var failed = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == second);
        Assert.Equal(BackgroundJobStatus.Pending, failed.Status);
        Assert.Equal("write interrupted", failed.ErrorMessage);
        Assert.Null(failed.ResultFileId);
        Assert.False(await db.Notifications.AnyAsync(n => n.EventKey == first.ToString() || n.EventKey == second.ToString()));
        var staged = await db.Files.AsNoTracking().SingleAsync(f => f.Status == "Staging");
        Assert.StartsWith(second.ToString(), staged.RelatedResourceId, StringComparison.Ordinal);
        Assert.Equal(1, await JobWorkerService.CleanupExpiredFilesAsync(db, storage, DateTime.UtcNow, default));
        Assert.Equal("Active", await db.Files.Where(f => f.Id == original.Id).Select(f => f.Status).SingleAsync());
    }

    [PostgresFact]
    public async Task LostLeaseDuringWriteCannotReplaceNewResultAndCleanupRetriesOnlyTheOldAttempt()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var storage = new TestStorage(app.Services.GetRequiredService<IFileStorage>());
        await using var services = WorkerServices(app, storage);
        var processor = services.GetRequiredService<JobProcessor>();
        var owner = await db.Users.Select(u => u.Id).FirstAsync();
        var queue = new JobQueue(db, new JobWakeupSignal([]), TimeProvider.System);
        var id = await queue.EnqueueAsync(owner, "TestResult", new { }, "overlap", default);
        var writing = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        storage.BeforeWrite = (key, ct) =>
        {
            writing.SetResult(key);
            return resume.Task.WaitAsync(TimeSpan.FromSeconds(20), ct);
        };
        var oldWorker = processor.ProcessNextJobAsync(default);
        var oldKey = await writing.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var old = await db.Files.AsNoTracking().SingleAsync(f => f.StorageKey == oldKey);
        try
        {
            Assert.Equal("Staging", old.Status);
            Assert.False(await db.Notifications.AnyAsync(n => n.EventKey == id.ToString()));
            Assert.Equal(0, await JobWorkerService.CleanupExpiredFilesAsync(db, storage, DateTime.UtcNow, default));
            await db.Jobs.Where(j => j.Id == id).ExecuteUpdateAsync(s => s.SetProperty(j => j.LeaseUntilUtc, DateTime.UtcNow.AddMinutes(-1)));
            storage.BeforeWrite = null;
            Assert.True(await processor.ProcessNextJobAsync(default));
        }
        finally
        {
            resume.SetResult();
            await oldWorker;
        }

        var job = await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == id);
        Assert.Equal((BackgroundJobStatus.Succeeded, 2), (job.Status, job.Attempts));
        var active = await db.Files.AsNoTracking().SingleAsync(f => f.Id == job.ResultFileId);
        Assert.Equal("Active", active.Status);
        Assert.NotEqual(old.Id, active.Id);
        Assert.NotEqual(oldKey, active.StorageKey);
        Assert.Equal(1, await db.Notifications.CountAsync(n => n.EventKey == id.ToString()));
        storage.LockedKey = oldKey;
        Assert.Equal(0, await JobWorkerService.CleanupExpiredFilesAsync(db, storage, DateTime.UtcNow, default));
        Assert.Equal("Staging", await db.Files.Where(f => f.Id == old.Id).Select(f => f.Status).SingleAsync());
        storage.LockedKey = null;
        Assert.Equal(1, await JobWorkerService.CleanupExpiredFilesAsync(db, storage, DateTime.UtcNow, default));
        Assert.Equal(0, await JobWorkerService.CleanupExpiredFilesAsync(db, storage, DateTime.UtcNow, default));
        Assert.Null(await storage.OpenReadAsync(oldKey, default));
        await using var result = await storage.OpenReadAsync(active.StorageKey, default);
        Assert.Equal(2, result!.ReadByte());
    }

    [PostgresFact]
    public async Task CleanupRemovesAbandonedTemporaryFileButPreservesLiveLinkedAndNonJobFiles()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var storage = Assert.IsType<LocalFileStorage>(app.Services.GetRequiredService<IFileStorage>());
        var now = DateTime.UtcNow;
        var job = new BackgroundJob { Id = Guid.NewGuid(), OwnerId = await db.Users.Select(u => u.Id).FirstAsync(),
            JobType = "TestResult", Status = BackgroundJobStatus.Running, LeaseUntilUtc = now.AddMinutes(1), CreatedAtUtc = now };
        StoredFile Attempt(Guid version) => new()
        {
            Id = Guid.NewGuid(), OwnerId = job.OwnerId, Status = "Staging", StorageKey = storage.CreateKey(".csv"),
            CreatedAtUtc = now, OriginalFileName = "result.csv", RelatedResourceType = "Job", RelatedResourceId = $"{job.Id}/{version}"
        };
        var current = Attempt(job.RowVersion);
        var old = Attempt(Guid.NewGuid());
        var linked = Attempt(Guid.NewGuid());
        var other = Attempt(Guid.NewGuid());
        other.RelatedResourceType = "Document";
        var published = Attempt(Guid.NewGuid());
        job.ResultFileId = published.Id;
        db.Add(job);
        db.Files.AddRange(current, old, linked, other, published);
        db.FileLinks.Add(new FileLink { Id = Guid.NewGuid(), FileId = linked.Id, ResourceType = "Document",
            ResourceId = Guid.NewGuid().ToString(), CreatedById = job.OwnerId, CreatedAtUtc = now, Purpose = "attachment" });
        await db.SaveChangesAsync();
        foreach (var file in new[] { current, linked, other, published })
            await storage.WriteAsync(file.StorageKey, new MemoryStream([1]), default);
        var temporary = storage.ResolveSafePath(old.StorageKey) + ".tmp";
        await File.WriteAllBytesAsync(temporary, [1]);
        Assert.Equal(1, await JobWorkerService.CleanupExpiredFilesAsync(db, storage, now, default));
        Assert.False(File.Exists(temporary));
        Assert.Equal(4, await db.Files.CountAsync(f => f.Status == "Staging"));
        foreach (var file in new[] { current, linked, other, published })
            Assert.True(File.Exists(storage.ResolveSafePath(file.StorageKey)));
        Assert.Equal(1, await JobWorkerService.CleanupExpiredFilesAsync(db, storage, now.AddMinutes(2), default));
        Assert.False(File.Exists(storage.ResolveSafePath(current.StorageKey)));
    }

    private static ServiceProvider WorkerServices(PostgresApp app, IFileStorage storage)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<AppMetrics>();
        services.AddScoped(_ => app.CreateDb());
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(app.Services.GetRequiredService<SystemSettingValidator>());
        services.AddSingleton(storage);
        services.AddSingleton<JobProcessor>();
        services.AddJobHandler<ResultHandler>("TestResult");
        return services.BuildServiceProvider(validateScopes: true);
    }

    private sealed class ResultHandler(AppDbContext db) : IJobHandler, IJobResultAccess
    {
        public Task<JobFile?> ExecuteAsync(BackgroundJob job, CancellationToken ct)
        {
            db.Notifications.Add(new Notification { RecipientId = job.OwnerId, EventKey = job.Id.ToString(),
                Title = "Test", CreatedAtUtc = DateTime.UtcNow });
            return Task.FromResult<JobFile?>(new JobFile(Guid.NewGuid(), "result.csv", "text/csv", new MemoryStream([(byte)job.Attempts])));
        }

        public Task AuthorizeRetryAsync(BackgroundJob job, CancellationToken ct) => throw new NotSupportedException();
        public Task<IReadOnlyDictionary<Guid, JobResultDecision>> EvaluateDownloadsAsync(
            Guid ownerId, string jobType, IReadOnlyList<JobResultRequest> results, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class TestStorage(IFileStorage storage) : IFileStorage
    {
        public string? FixedKey { get; set; }
        public string? LockedKey { get; set; }
        public int Writes { get; private set; }
        public Func<string, CancellationToken, Task>? BeforeWrite { get; set; }
        public long MaxUploadSizeBytes => storage.MaxUploadSizeBytes;
        public string CreateKey(string extension) => FixedKey ?? storage.CreateKey(extension);
        public async Task WriteAsync(string storageKey, Stream content, CancellationToken ct)
        {
            Writes++;
            if (BeforeWrite is not null) await BeforeWrite(storageKey, ct);
            await storage.WriteAsync(storageKey, content, ct);
        }
        public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct) => storage.OpenReadAsync(storageKey, ct);
        public Task DeleteAsync(string storageKey, CancellationToken ct) => storageKey == LockedKey
            ? throw new IOException("locked") : storage.DeleteAsync(storageKey, ct);
    }
}
