using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public sealed partial class JobWorkerService(
    JobProcessor processor, IJobWakeupSignal signal, IServiceScopeFactory scopes, AppMetrics metrics,
    ILogger<JobWorkerService> logger, IOptions<WorkerOptions> options, IOptions<RetentionOptions> retention,
    TimeProvider clock) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var worker = options.Value;
        using var drain = new CancellationTokenSource();
        using var registration = stoppingToken.Register(() => drain.CancelAfter(TimeSpan.FromSeconds(worker.ShutdownDrainSeconds)));
        var lanes = Enumerable.Range(0, worker.FastLaneConcurrency + worker.HeavyLaneConcurrency)
            .Select(index => RunLaneAsync(index >= worker.FastLaneConcurrency, stoppingToken, drain.Token));
        await Task.WhenAll(lanes.Append(RunLaneAsync(null, stoppingToken, stoppingToken)));
    }

    private async Task RunLaneAsync(bool? heavy, CancellationToken stop, CancellationToken ct)
    {
        var failures = 0;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                if (heavy.HasValue)
                {
                    if (!await processor.ProcessNextJobAsync(ct, heavy)) await signal.WaitAsync(heavy.Value, stop);
                }
                else
                {
                    using var scope = scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var now = clock.GetUtcNow().UtcDateTime;
                    metrics.SetQueueBacklog(await db.Jobs.CountAsync(j => j.Status == BackgroundJobStatus.Pending, ct));
                    var fileStorage = scope.ServiceProvider.GetService<IFileStorage>();
                    if (fileStorage is not null)
                    {
                        var policies = scope.ServiceProvider.GetServices<FailedSourceRetention>();
                        var cleaned = await CleanupExpiredFilesAsync(db, fileStorage, now, ct, logger, policies);
                        if (cleaned > 0) LogExpiredFilesCleaned(logger, cleaned);
                    }
                    if (now.Hour == 2)
                    {
                        await ApplyRetentionAsync(db, retention.Value, now, ct);
                        var inbox = scope.ServiceProvider.GetRequiredService<IInbox>();
                        await inbox.DeleteExpiredAsync(now.AddDays(-retention.Value.ReadNotificationsKeepDays), ct);
                    }
                    await Task.Delay(TimeSpan.FromMinutes(10), clock, stop);
                }
                failures = 0;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                metrics.RecordJobPollError();
                var seconds = Math.Min(60, 5 << Math.Min(failures++, 4));
                LogWorkerPollFailed(logger, failures, seconds, ex);
                await Task.Delay(TimeSpan.FromSeconds(seconds), clock, stop);
            }
        }
    }

    internal static async Task ApplyRetentionAsync(AppDbContext db, RetentionOptions retention, DateTime now, CancellationToken ct)
    {
        var jobsBefore = now.AddDays(-retention.SucceededJobsKeepDays);
        // Move keys in the same statement as the delete, so a lookup always sees the job or its receipt.
        await db.Database.ExecuteSqlAsync($"""
            WITH expired AS (
                SELECT j."Id" FROM jobs j
                WHERE j."Status" = {(int)BackgroundJobStatus.Succeeded} AND j."UpdatedAtUtc" < {jobsBefore}
                  AND j."JobType" = ANY({retention.RegisteredJobTypes.ToArray()})
                  AND NOT EXISTS (SELECT 1 FROM files f WHERE f."Id" = j."ResultFileId" AND f."Status" = 'Active')
                ORDER BY j."UpdatedAtUtc", j."Id" LIMIT 5000 FOR UPDATE SKIP LOCKED
            ), removed AS (
                DELETE FROM jobs j USING expired e WHERE j."Id" = e."Id"
                RETURNING j."Id", j."OwnerId", j."JobType", j."DeduplicationKey",
                          j."Attempts", j."MaxAttempts", j."CreatedAtUtc", j."UpdatedAtUtc"
            )
            INSERT INTO job_receipts ("Id", "OwnerId", "JobType", "DeduplicationKey",
                                      "Attempts", "MaxAttempts", "CreatedAtUtc", "UpdatedAtUtc")
            SELECT * FROM removed WHERE "DeduplicationKey" IS NOT NULL
            """, ct);
        await db.OutboxMessages.Where(m => m.ProcessedAtUtc < jobsBefore)
            .OrderBy(m => m.ProcessedAtUtc).Take(5000).ExecuteDeleteAsync(ct);
    }

    /// <summary>
    /// Atomically transitions unlinked expired files to Expired before deleting physical bytes,
    /// preventing concurrent restore/link races and partial-batch DB desync.
    /// </summary>
    public static async Task<int> CleanupExpiredFilesAsync(
        AppDbContext db,
        IFileStorage fileStorage,
        DateTime utcNow,
        CancellationToken ct,
        ILogger? logger = null,
        IEnumerable<FailedSourceRetention>? policies = null)
    {
        const int batchSize = 50;
        const int maxBatchesPerSweep = 10;
        var totalCleaned = 0;
        var isRelational = db.Database.IsRelational();
        foreach (var policy in policies ?? [])
        {
            await db.FileLinks.Where(l => l.ResourceType == policy.ResourceType && l.Purpose == policy.Purpose &&
                    l.File!.ExpiresAtUtc <= utcNow && db.Jobs.Any(j => j.JobType == policy.JobType &&
                        j.DeduplicationKey == l.ResourceId && j.Status == BackgroundJobStatus.Failed))
                .ExecuteDeleteAsync(ct);
        }

        // Staging belongs to one job attempt. A replacement lease cannot keep an old copy alive.
        var reclaimable = db.Files.Where(f => !db.FileLinks.Any(l => l.FileId == f.Id) && (
            ((f.Status == "Active" || f.Status == "Deleted") && f.ExpiresAtUtc <= utcNow) ||
            (f.Status == "Staging" && f.RelatedResourceType == "Job" && f.RelatedResourceId != null
                && !db.Jobs.Any(j => j.ResultFileId == f.Id)
                && !db.Jobs.Any(j => j.Status == BackgroundJobStatus.Running && j.LeaseUntilUtc > utcNow
                    && j.Id.ToString() + "/" + j.RowVersion.ToString() == f.RelatedResourceId))));

        for (var batch = 0; batch < maxBatchesPerSweep; batch++)
        {
            if (isRelational)
            {
                var candidates = await reclaimable
                    .AsNoTracking()
                    .OrderBy(f => f.ExpiresAtUtc)
                    .Take(batchSize)
                    .Select(f => new { f.Id, f.StorageKey, f.RelatedResourceId })
                    .ToListAsync(ct);

                if (candidates.Count == 0)
                {
                    break;
                }

                var batchCleaned = 0;
                foreach (var candidate in candidates)
                {
                    // Short per-file transaction holds the row lock across physical deletion:
                    // concurrent restore/link blocks on the row lock, and IOException rolls back so the next sweep retries.
                    await using var tx = await db.Database.BeginTransactionAsync(ct);
                    var claimed = await reclaimable
                        .Where(f => f.Id == candidate.Id)
                        .ExecuteUpdateAsync(s => s
                            .SetProperty(f => f.Status, "Expired")
                            .SetProperty(f => f.ExpiresAtUtc, (DateTime?)null), ct);

                    if (claimed == 0)
                    {
                        await tx.RollbackAsync(ct);
                        continue;
                    }

                    try
                    {
                        await fileStorage.DeleteAsync(candidate.StorageKey, ct);
                        await tx.CommitAsync(ct);
                        batchCleaned++;
                    }
                    catch (IOException ex)
                    {
                        await tx.RollbackAsync(ct);
                        if (logger is not null)
                        {
                            LogSkippedLockedExpiredFile(logger, candidate.Id, candidate.RelatedResourceId, ex);
                        }
                    }
                }

                totalCleaned += batchCleaned;
                if (candidates.Count < batchSize || batchCleaned == 0)
                {
                    break;
                }
            }
            else
            {
                var expiredFiles = await reclaimable
                    .OrderBy(f => f.ExpiresAtUtc)
                    .Take(batchSize)
                    .ToListAsync(ct);

                if (expiredFiles.Count == 0)
                {
                    break;
                }

                var batchCleaned = 0;
                foreach (var file in expiredFiles)
                {
                    try
                    {
                        await fileStorage.DeleteAsync(file.StorageKey, ct);
                        file.Status = "Expired";
                        file.ExpiresAtUtc = null;
                        batchCleaned++;
                    }
                    catch (IOException ex)
                    {
                        if (logger is not null)
                        {
                            LogSkippedLockedExpiredFile(logger, file.Id, file.RelatedResourceId, ex);
                        }
                    }
                }

                if (batchCleaned > 0)
                {
                    await db.SaveChangesAsync(ct);
                    totalCleaned += batchCleaned;
                }

                if (expiredFiles.Count < batchSize || batchCleaned == 0)
                {
                    break;
                }
            }
        }

        return totalCleaned;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "JobWorker polling failed (consecutiveFailures={ConsecutiveFailures}, backoffSeconds={BackoffSeconds}).")]
    private static partial void LogWorkerPollFailed(ILogger logger, int consecutiveFailures, int backoffSeconds, Exception exception);

    [LoggerMessage(Level = LogLevel.Information, Message = "Cleaned up {Count} expired private files.")]
    private static partial void LogExpiredFilesCleaned(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped locked file {FileId} for resource {ResourceId}.")]
    private static partial void LogSkippedLockedExpiredFile(ILogger logger, Guid fileId, string? resourceId, Exception exception);

}
