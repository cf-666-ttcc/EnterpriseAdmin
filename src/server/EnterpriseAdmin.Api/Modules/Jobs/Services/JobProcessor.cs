using System.Diagnostics;
using Microsoft.Extensions.Options;
using System.Globalization;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public sealed partial class JobProcessor(
    IServiceScopeFactory scopeFactory, AppMetrics metrics, ILogger<JobProcessor> logger,
    IOptions<WorkerOptions> options, TimeProvider timeProvider, IEnumerable<HeavyJobType> heavyTypes,
    IEnumerable<SchedulableJobSpec>? schedulableSpecs = null,
    IModuleStateProvider? moduleStates = null)
{
    private readonly string[] _heavyTypes = heavyTypes.Select(t => t.Name).ToArray();
    private readonly WorkerOptions _options = options.Value;
    private readonly Dictionary<string, SchedulableJobSpec> _schedulableSpecs = (schedulableSpecs ?? [])
        .ToDictionary(s => s.JobType, StringComparer.Ordinal);

    public static async Task<BackgroundJob?> TryClaimNextJobAsync(
        AppDbContext db, DateTime utcNow, AppMetrics metrics, CancellationToken ct,
        bool? heavy = null, string[]? heavyTypes = null, int leaseSeconds = 120,
        string[]? excludedJobTypes = null)
    {
        var leaseUntil = utcNow.AddSeconds(leaseSeconds);
        var nextVersion = Guid.NewGuid();
        heavyTypes ??= [];
        excludedJobTypes ??= [];
        var hasExcluded = excludedJobTypes.Length > 0;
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
            var rows = await db.Jobs.FromSqlInterpolated($"""
                WITH candidate AS (
                    SELECT "Id" FROM jobs
                    WHERE (("Status" = 0 AND ("LeaseUntilUtc" IS NULL OR "LeaseUntilUtc" <= {utcNow}))
                        OR ("Status" = 1 AND "LeaseUntilUtc" <= {utcNow}))
                      AND "Attempts" < "MaxAttempts"
                      AND ({!heavy.HasValue} OR ("JobType" = ANY({heavyTypes})) = {heavy.GetValueOrDefault()})
                      AND ({!hasExcluded} OR NOT ("JobType" = ANY({excludedJobTypes})))
                    ORDER BY "CreatedAtUtc", "Id" LIMIT 1 FOR UPDATE SKIP LOCKED
                )
                UPDATE jobs j SET "Status" = 1, "Attempts" = "Attempts" + 1,
                    "LeaseUntilUtc" = {leaseUntil}, "RowVersion" = {nextVersion}, "UpdatedAtUtc" = {utcNow}
                FROM candidate c WHERE j."Id" = c."Id" RETURNING j.*
                """).AsNoTracking().ToListAsync(ct);
            if (rows.Count == 0) return null;
            var job = rows.Single();
            var previous = db.Jobs.Local.FindEntry(job.Id);
            if (previous is not null) previous.State = EntityState.Detached;
            db.Attach(job);
            return job;
        }

        var candidate = await db.Jobs
            .Where(j => !heavy.HasValue || heavyTypes.Contains(j.JobType) == heavy.GetValueOrDefault())
            .Where(j => !hasExcluded || !excludedJobTypes.Contains(j.JobType))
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

        candidate.Status = BackgroundJobStatus.Running;
        candidate.Attempts += 1;
        candidate.LeaseUntilUtc = leaseUntil;
        candidate.RowVersion = nextVersion;
        candidate.UpdatedAtUtc = utcNow;
        await db.SaveChangesAsync(ct);
        return candidate;
    }

    internal async Task<bool> ProcessNextJobAsync(CancellationToken ct, bool? heavy = null)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var scheduleLifecycle = scope.ServiceProvider.GetService<IScheduleRunLifecycle>();
        var stateProvider = moduleStates ?? scope.ServiceProvider.GetService<IModuleStateProvider>();
        string[]? excludedJobTypes = null;
        if (stateProvider is not null)
        {
            var statuses = await stateProvider.GetAllStatusesAsync(ct);
            var disabledModules = statuses
                .Where(kv => kv.Value == ModuleRuntimeStatus.Disabled)
                .Select(kv => kv.Key)
                .ToArray();
            if (disabledModules.Length > 0)
            {
                excludedJobTypes = ModuleCatalog.GetJobTypesForModules(disabledModules).ToArray();
            }
        }

        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var job = await TryClaimNextJobAsync(db, utcNow, metrics, ct, heavy, _heavyTypes, _options.LeaseDurationSeconds, excludedJobTypes);
        if (job is null)
        {
            return false;
        }

        var jobId = job.Id;
        var jobType = job.JobType;
        var claimedRowVersion = job.RowVersion;
        if (job.ScheduleRunId.HasValue && scheduleLifecycle is not null)
        {
            await scheduleLifecycle.OnJobClaimedAsync(db, job, utcNow, ct);
        }

        using var execution = CancellationTokenSource.CreateLinkedTokenSource(ct);
        ct = execution.Token;
        var heartbeat = RenewLeaseAsync(jobId, claimedRowVersion, execution);

        using var activity = StartJobActivity(job);
        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            ["JobId"] = jobId,
            ["JobType"] = jobType,
            ["TraceId"] = job.CorrelationId ?? jobId.ToString()
        });

        var terminalFinished = false;
        try
        {
            if (stateProvider is not null && ModuleCatalog.GetOwnerModuleKeyForJobType(jobType) is { } ownerModule)
            {
                var status = await stateProvider.GetStatusAsync(ownerModule, ct);
                if (status == ModuleRuntimeStatus.Disabled)
                {
                    throw new PermanentJobException($"所属模块 {ownerModule} 已停用，已中止执行任务：{jobType}");
                }
            }

            if (job.PayloadVersion.HasValue
                && _schedulableSpecs.TryGetValue(jobType, out var spec)
                && !spec.SupportedPayloadVersions.Contains(job.PayloadVersion.Value))
            {
                throw new PermanentJobException($"不支持的任务参数版本：{jobType} v{job.PayloadVersion.Value}");
            }

            var handler = scope.ServiceProvider.GetKeyedService<IJobHandler>(jobType)
                ?? throw new PermanentJobException($"不支持的后台任务类型（所属模块未装入）：{jobType}");
            var result = await handler.ExecuteAsync(job, ct);
            await using var content = result?.Content;
            IFileStorage? storage = null;
            string? attempt = null;
            if (result is not null)
            {
                if (handler is not IJobResultAccess)
                {
                    throw new PermanentJobException($"任务类型 {jobType} 缺少结果访问策略。");
                }

                // Persist ownership before writing bytes, without committing the handler's pending changes.
                storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
                attempt = $"{jobId}/{claimedRowVersion}";
                using var registration = scopeFactory.CreateScope();
                var registry = registration.ServiceProvider.GetRequiredService<AppDbContext>();
                registry.Files.Add(new StoredFile
                {
                    Id = result.Id,
                    StorageKey = storage.CreateKey(Path.GetExtension(result.FileName)),
                    OriginalFileName = result.FileName,
                    ContentType = result.ContentType,
                    SizeBytes = result.Content.Length,
                    OwnerId = job.OwnerId,
                    Status = "Staging",
                    RelatedResourceType = "Job",
                    RelatedResourceId = attempt,
                    CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime
                });
                await registry.SaveChangesAsync(ct);
            }

            await using var publication = result is not null && db.Database.IsRelational()
                ? await db.Database.BeginTransactionAsync(ct) : null;
            if (result is not null)
            {
                // Hold the same row that cleanup must claim, through both the write and publication.
                var files = publication is null ? db.Files : db.Files.FromSqlInterpolated(
                    $"""SELECT * FROM files WHERE "Id" = {result.Id} FOR UPDATE""");
                var file = await files.SingleAsync(f => f.Id == result.Id && f.Status == "Staging"
                    && f.RelatedResourceType == "Job" && f.RelatedResourceId == attempt, ct);
                var settings = scope.ServiceProvider.GetRequiredService<SystemSettingValidator>();
                var days = int.Parse(await settings.GetValueAsync(db, ExportsOptions.RetentionKey, ct), CultureInfo.InvariantCulture);
                await storage!.WriteAsync(file.StorageKey, result.Content, ct);

                var now = timeProvider.GetUtcNow().UtcDateTime;
                if (!await db.Jobs.AnyAsync(j => j.Id == jobId && j.RowVersion == claimedRowVersion
                        && j.Status == BackgroundJobStatus.Running && j.LeaseUntilUtc > now, ct))
                    throw new DbUpdateConcurrencyException("任务结果发布时执行租约已失效。");

                file.Status = "Active";
                file.RelatedResourceId = jobId.ToString();
                file.CreatedAtUtc = now;
                file.ExpiresAtUtc = now.AddDays(days);
                job.ResultFileId = file.Id;
            }

            var completedAt = timeProvider.GetUtcNow().UtcDateTime;
            job.ErrorMessage = null;
            job.Status = BackgroundJobStatus.Succeeded;
            job.Progress = 100;
            job.LeaseUntilUtc = null;
            job.RowVersion = Guid.NewGuid();
            job.UpdatedAtUtc = completedAt;
            if (job.ScheduleRunId.HasValue && scheduleLifecycle is not null)
            {
                await scheduleLifecycle.OnJobFinishedAsync(db, job, succeeded: true, errorMessage: null, completedAt, ct);
            }
            await db.SaveChangesAsync(ct);
            if (publication is not null) await publication.CommitAsync(ct);
            terminalFinished = true;
            metrics.RecordJobCompleted(jobType);
            activity?.SetStatus(ActivityStatusCode.Ok);
        }
        catch (Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);

            // A commit can succeed even if its acknowledgement is lost. Only reclaim persisted staging rows.
            // Discard all staged handler changes before persisting failure or retry.
            db.ChangeTracker.Clear();

            var freshJob = await db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId && j.RowVersion == claimedRowVersion, ct);
            if (freshJob is null)
            {
                LogJobLeaseTakenOver(logger, jobId);
                return true;
            }

            var failedAt = timeProvider.GetUtcNow().UtcDateTime;
            freshJob.ErrorMessage = ex.Message.Length > 950 ? ex.Message[..950] : ex.Message;
            if (ex is PermanentJobException || freshJob.Attempts >= freshJob.MaxAttempts)
            {
                freshJob.Status = BackgroundJobStatus.Failed;
                freshJob.LeaseUntilUtc = null;
                terminalFinished = true;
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
            if (freshJob.ScheduleRunId.HasValue && scheduleLifecycle is not null)
            {
                await scheduleLifecycle.OnJobFinishedAsync(
                    db,
                    freshJob,
                    succeeded: false,
                    errorMessage: freshJob.ErrorMessage,
                    failedAt,
                    ct);
            }
            await db.SaveChangesAsync(ct);
            if (freshJob.Status == BackgroundJobStatus.Failed)
            {
                metrics.RecordJobFailed(jobType);
            }
        }
        finally
        {
            await execution.CancelAsync();
            await heartbeat;
            if (terminalFinished && stateProvider is not null)
            {
                await stateProvider.OnModuleJobFinishedAsync(jobType, CancellationToken.None);
            }
        }
        return true;
    }

    private async Task RenewLeaseAsync(Guid id, Guid version, CancellationTokenSource execution)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(_options.HeartbeatIntervalSeconds), timeProvider);
        try
        {
            while (await timer.WaitForNextTickAsync(execution.Token))
            {
                using var scope = scopeFactory.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var now = timeProvider.GetUtcNow().UtcDateTime;
                var renewed = await db.Jobs.Where(j => j.Id == id && j.RowVersion == version
                        && j.Status == BackgroundJobStatus.Running && j.LeaseUntilUtc > now)
                    .ExecuteUpdateAsync(update => update.SetProperty(j => j.LeaseUntilUtc,
                        now.AddSeconds(_options.LeaseDurationSeconds)), execution.Token);
                if (renewed == 0) await execution.CancelAsync();
            }
        }
        catch (OperationCanceledException) when (execution.IsCancellationRequested)
        {
            // The handler has finished or the host's drain period expired.
        }
        catch
        {
            await execution.CancelAsync();
            throw;
        }
    }

    private static Activity? StartJobActivity(BackgroundJob job)
    {
        Activity? activity;
        if (!string.IsNullOrWhiteSpace(job.TraceParent)
            && ActivityContext.TryParse(job.TraceParent, null, out var parentContext))
        {
            activity = AppMetrics.ActivitySource.StartActivity($"job.execute {job.JobType}", ActivityKind.Consumer, parentContext);
        }
        else
        {
            activity = AppMetrics.ActivitySource.StartActivity($"job.execute {job.JobType}", ActivityKind.Consumer);
        }

        if (activity is not null)
        {
            activity.SetTag("job.type", job.JobType);
            activity.SetTag("job.attempt", job.Attempts);
            if (!string.IsNullOrWhiteSpace(job.CorrelationId))
            {
                activity.SetTag("correlation.id", job.CorrelationId);
            }
        }

        return activity;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Job {JobId} lease was taken over by another worker; skipping error state write.")]
    private static partial void LogJobLeaseTakenOver(ILogger logger, Guid jobId);
}
