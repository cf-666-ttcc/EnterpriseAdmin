using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

/// <summary>
/// Single-instance-first PostgreSQL background worker with atomic lease claiming, optimistic concurrency,
/// exponential retry backoff, and safe dirty-context rollback on failures.
/// </summary>
public sealed class JobWorkerService : BackgroundService
{
    private static readonly SemaphoreSlim ExecutionGate = new(1, 1);
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(10);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly AppMetrics _metrics;
    private readonly ILogger<JobWorkerService> _logger;
    private DateTime _lastCleanupUtc = DateTime.MinValue;

    public JobWorkerService(
        IServiceScopeFactory scopeFactory,
        AppMetrics metrics,
        ILogger<JobWorkerService> logger)
    {
        _scopeFactory = scopeFactory;
        _metrics = metrics;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var processedAny = false;
            try
            {
                // Drain queued jobs consecutively without artificial 5s delay between jobs
                while (!stoppingToken.IsCancellationRequested && await ProcessNextJobAsync(stoppingToken))
                {
                    processedAny = true;
                }

                if (DateTime.UtcNow - _lastCleanupUtc >= CleanupInterval)
                {
                    await RunExpiredFileCleanupAsync(stoppingToken);
                    _lastCleanupUtc = DateTime.UtcNow;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "JobWorker polling skipped (database may be unavailable).");
            }

            if (!processedAny)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task RunExpiredFileCleanupAsync(CancellationToken ct)
    {
        using var scope = _scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (!await db.Database.CanConnectAsync(ct))
        {
            return;
        }

        var fileStorage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
        var cleaned = await CleanupExpiredFilesAsync(db, fileStorage, DateTime.UtcNow, ct, _logger);
        if (cleaned > 0)
        {
            _logger.LogInformation("Cleaned up {Count} expired private files.", cleaned);
        }
    }

    /// <summary>
    /// Deletes physical files past ExpiresAtUtc and marks their metadata rows as Expired.
    /// Skips individually locked files instead of aborting the batch or leaving partial state.
    /// </summary>
    public static async Task<int> CleanupExpiredFilesAsync(
        AppDbContext db,
        IFileStorage fileStorage,
        DateTime utcNow,
        CancellationToken ct,
        ILogger? logger = null)
    {
        var expiredFiles = await db.Files
            .Where(f => f.Status == "Active" && f.ExpiresAtUtc != null && f.ExpiresAtUtc <= utcNow)
            .OrderBy(f => f.ExpiresAtUtc)
            .Take(50)
            .ToListAsync(ct);

        if (expiredFiles.Count == 0)
        {
            return 0;
        }

        var cleanedCount = 0;
        foreach (var file in expiredFiles)
        {
            try
            {
                await fileStorage.DeleteAsync(file.StorageKey, ct);
                file.Status = "Expired";
                cleanedCount++;
            }
            catch (IOException ex)
            {
                // File may currently be open for download (especially on Windows); retry on next sweep
                logger?.LogWarning(ex, "Skipped locked expired file {FileId} ({StorageKey}).", file.Id, file.StorageKey);
            }
        }

        if (cleanedCount > 0)
        {
            await db.SaveChangesAsync(ct);
        }
        return cleanedCount;
    }

    /// <summary>
    /// Atomically claims the next eligible job (respecting retry backoff and expired running leases).
    /// Uses conditional UPDATE with RowVersion rotation on relational databases so overlapping workers cannot double-claim.
    /// </summary>
    public static async Task<BackgroundJob?> TryClaimNextJobAsync(
        AppDbContext db, DateTime utcNow, AppMetrics metrics, CancellationToken ct)
    {
        // A worker may have stopped after claiming its final attempt. Invalidate its lease before retry.
        if (db.Database.IsRelational())
        {
            // RETURNING counts only transitions won by this poll, even with concurrent workers.
            var expiredTypes = await db.Database.SqlQuery<string>($"""
                UPDATE jobs SET "Status" = {(int)BackgroundJobStatus.Failed},
                    "ErrorMessage" = '最后一次执行已超时，请手动重试。',
                    "LeaseUntilUtc" = NULL, "RowVersion" = gen_random_uuid(), "UpdatedAtUtc" = {utcNow}
                WHERE "Status" = {(int)BackgroundJobStatus.Running}
                  AND "LeaseUntilUtc" <= {utcNow} AND "Attempts" >= "MaxAttempts"
                RETURNING "JobType" AS "Value"
                """).ToListAsync(ct);
            foreach (var jobType in expiredTypes)
            {
                metrics.RecordJobFailed(jobType);
            }
        }

        var candidate = await db.Jobs
            .AsNoTracking()
            .Where(j => ((j.Status == BackgroundJobStatus.Pending && (j.LeaseUntilUtc == null || j.LeaseUntilUtc <= utcNow))
                         || (j.Status == BackgroundJobStatus.Running && j.LeaseUntilUtc <= utcNow))
                        && j.Attempts < j.MaxAttempts)
            .OrderBy(j => j.CreatedAtUtc)
            .ThenBy(j => j.Id)
            .FirstOrDefaultAsync(ct);

        if (candidate is null)
        {
            return null;
        }

        var leaseUntil = utcNow.AddMinutes(5);
        var nextVersion = Guid.NewGuid();

        if (db.Database.IsRelational())
        {
            var claimed = await db.Jobs
                .Where(j => j.Id == candidate.Id
                            && j.Attempts == candidate.Attempts
                            && j.RowVersion == candidate.RowVersion
                            && ((j.Status == BackgroundJobStatus.Pending && (j.LeaseUntilUtc == null || j.LeaseUntilUtc <= utcNow))
                                || (j.Status == BackgroundJobStatus.Running && j.LeaseUntilUtc <= utcNow)))
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(j => j.Status, BackgroundJobStatus.Running)
                    .SetProperty(j => j.Attempts, j => j.Attempts + 1)
                    .SetProperty(j => j.LeaseUntilUtc, leaseUntil)
                    .SetProperty(j => j.RowVersion, nextVersion)
                    .SetProperty(j => j.UpdatedAtUtc, utcNow), ct);

            if (claimed == 0)
            {
                return null;
            }

            // Detach any previously tracked instance so EF Core identity resolution materializes
            // the fresh database row updated by ExecuteUpdateAsync (Attempts, LeaseUntilUtc, RowVersion).
            var localEntry = db.ChangeTracker.Entries<BackgroundJob>()
                .FirstOrDefault(e => e.Entity.Id == candidate.Id);
            if (localEntry is not null)
            {
                localEntry.State = EntityState.Detached;
            }

            return await db.Jobs.FirstOrDefaultAsync(j => j.Id == candidate.Id && j.RowVersion == nextVersion, ct);
        }

        var tracked = await db.Jobs.FirstOrDefaultAsync(j => j.Id == candidate.Id, ct);
        if (tracked is null)
        {
            return null;
        }

        tracked.Status = BackgroundJobStatus.Running;
        tracked.Attempts += 1;
        tracked.LeaseUntilUtc = leaseUntil;
        tracked.RowVersion = nextVersion;
        tracked.UpdatedAtUtc = utcNow;
        await db.SaveChangesAsync(ct);
        return tracked;
    }

    internal async Task<bool> ProcessNextJobAsync(CancellationToken ct)
    {
        await ExecutionGate.WaitAsync(ct);
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!await db.Database.CanConnectAsync(ct))
            {
                return false;
            }

            var utcNow = DateTime.UtcNow;
            var pendingCount = await db.Jobs
                .AsNoTracking()
                .CountAsync(j => j.Status == BackgroundJobStatus.Pending && j.Attempts < j.MaxAttempts, ct);
            _metrics.SetQueueBacklog(pendingCount);

            var job = await TryClaimNextJobAsync(db, utcNow, _metrics, ct);
            if (job is null)
            {
                return false;
            }

            var jobId = job.Id;
            var jobType = job.JobType;
            var claimedRowVersion = job.RowVersion;
            string? createdStorageKey = null;

            try
            {
                var handler = scope.ServiceProvider.GetKeyedService<IJobHandler>(jobType)
                    ?? throw new PermanentJobException($"不支持的后台任务类型：{jobType}");
                var result = await handler.ExecuteAsync(job, ct);
                if (result is not null)
                {
                    await using var content = result.Content;
                    if (handler is not IJobResultAccess)
                    {
                        throw new PermanentJobException($"任务类型 {jobType} 缺少结果访问策略。");
                    }

                    var settings = scope.ServiceProvider.GetRequiredService<SystemSettingValidator>();
                    var days = int.Parse(await settings.GetValueAsync(db, ExportsOptions.RetentionKey, ct));
                    var storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
                    createdStorageKey = await storage.SaveAsync(content, Path.GetExtension(result.FileName), ct);
                    var createdAt = DateTime.UtcNow;
                    db.Files.Add(new StoredFile
                    {
                        Id = result.Id,
                        StorageKey = createdStorageKey,
                        OriginalFileName = result.FileName,
                        ContentType = result.ContentType,
                        SizeBytes = content.Length,
                        OwnerId = job.OwnerId,
                        RelatedResourceType = "Job",
                        RelatedResourceId = job.Id.ToString(),
                        CreatedAtUtc = createdAt,
                        ExpiresAtUtc = createdAt.AddDays(days)
                    });
                    job.ResultFileId = result.Id;
                }

                job.ErrorMessage = null;
                job.Status = BackgroundJobStatus.Succeeded;
                job.Progress = 100;
                job.LeaseUntilUtc = null;
                job.RowVersion = Guid.NewGuid();
                job.UpdatedAtUtc = DateTime.UtcNow;
                await db.SaveChangesAsync(ct);
                _metrics.RecordJobCompleted(jobType);
            }
            catch (Exception ex)
            {
                // Clean up any physical file written before a failed DB commit
                if (!string.IsNullOrWhiteSpace(createdStorageKey))
                {
                    try
                    {
                        var fileStorage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
                        await fileStorage.DeleteAsync(createdStorageKey, CancellationToken.None);
                    }
                    catch (Exception cleanupEx)
                    {
                        _logger.LogWarning(cleanupEx, "Failed to clean up orphan export file {StorageKey}.", createdStorageKey);
                    }
                }

                // Discard all staged handler changes before persisting failure or retry.
                db.ChangeTracker.Clear();

                var freshJob = await db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId && j.RowVersion == claimedRowVersion, ct);
                if (freshJob is null)
                {
                    _logger.LogWarning("Job {JobId} lease was taken over by another worker; skipping error state write.", jobId);
                    return true;
                }

                var failedAt = DateTime.UtcNow;
                freshJob.ErrorMessage = ex.Message.Length > 950 ? ex.Message[..950] : ex.Message;
                if (ex is PermanentJobException || freshJob.Attempts >= freshJob.MaxAttempts)
                {
                    freshJob.Status = BackgroundJobStatus.Failed;
                    freshJob.LeaseUntilUtc = null;
                }
                else
                {
                    freshJob.Status = BackgroundJobStatus.Pending;
                    // Exponential backoff (20s, 40s, 80s... capped at 5m) stored in LeaseUntilUtc as next-eligible time
                    var backoffSeconds = Math.Min(300, 10 * (1 << Math.Min(freshJob.Attempts, 5)));
                    freshJob.LeaseUntilUtc = failedAt.AddSeconds(backoffSeconds);
                }

                freshJob.RowVersion = Guid.NewGuid();
                freshJob.UpdatedAtUtc = failedAt;
                await db.SaveChangesAsync(ct);
                if (freshJob.Status == BackgroundJobStatus.Failed)
                {
                    _metrics.RecordJobFailed(jobType);
                }
            }

            return true;
        }
        finally
        {
            ExecutionGate.Release();
        }
    }
}
