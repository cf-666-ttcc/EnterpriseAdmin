using System.Diagnostics;
using System.Globalization;
using System.Linq.Expressions;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Policies;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Hangfire;
using Hangfire.Dashboard;
using Hangfire.States;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using AppJob = EnterpriseAdmin.Api.Modules.Jobs.Entities.BackgroundJob;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public sealed record JobFile(Guid Id, string FileName, string ContentType, Stream Content);

public sealed record JobResultRequest(Guid Id, string? PayloadJson);

public sealed record JobResultDecision(string ActorName, ApiException? Denial = null);

public interface IJobResultAccess
{
    Task<IReadOnlyDictionary<Guid, JobResultDecision>> EvaluateDownloadsAsync(
        Guid ownerId, string jobType, IReadOnlyList<JobResultRequest> results, CancellationToken ct);

    async Task<string> AuthorizeDownloadAsync(AppJob job, CancellationToken ct)
    {
        var decisions = await EvaluateDownloadsAsync(job.OwnerId, job.JobType, [new(job.Id, job.PayloadJson)], ct);
        var decision = decisions[job.Id];
        if (decision.Denial is not null) throw decision.Denial;
        return decision.ActorName;
    }
}

public sealed class PermanentJobException(string message) : Exception(message);

public sealed record JobRetryDispatch(string ActorName, Func<Guid, string> DispatchToHangfire);

public interface IJobRetryDispatcher
{
    Task<JobRetryDispatch> AuthorizeRetryAsync(AppJob job, Guid actorId, CancellationToken ct);
}

public static class JobResultRegistration
{
    public static void AddJobResultAccess<T>(this IServiceCollection services, string jobType)
        where T : class, IJobResultAccess
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobType);
        if (services.Any(d => d.ServiceType == typeof(IJobResultAccess) && Equals(d.ServiceKey, jobType)))
        {
            throw new InvalidOperationException($"任务结果访问策略重复注册：{jobType}");
        }

        services.AddKeyedScoped<IJobResultAccess, T>(jobType);
    }

    public static void AddJobRetryDispatcher<T>(this IServiceCollection services, string jobType)
        where T : class, IJobRetryDispatcher
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobType);
        if (services.Any(d => d.ServiceType == typeof(IJobRetryDispatcher) && Equals(d.ServiceKey, jobType)))
        {
            throw new InvalidOperationException($"任务重试分派策略重复注册：{jobType}");
        }

        services.AddKeyedScoped<IJobRetryDispatcher, T>(jobType);
    }
}

public sealed class UserJobDispatcher(
    AppDbContext db,
    IBackgroundJobClient hangfire,
    TimeProvider timeProvider)
{
    public Task<Guid?> FindExistingAsync(ExistingJobQuery query, CancellationToken ct) =>
        db.Jobs.Where(j => j.OwnerId == query.OwnerId
                && j.JobType == query.JobType
                && j.DeduplicationKey == query.DeduplicationKey
                && j.Status != BackgroundJobStatus.Failed)
            .Select(j => (Guid?)j.Id)
            .SingleOrDefaultAsync(ct);

    public AppJob Stage<T>(StageJobCommand<T> command)
    {
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var resolvedCorrelationId = !string.IsNullOrWhiteSpace(command.CorrelationId)
            ? command.CorrelationId
            : Activity.Current?.TraceId.ToString();

        var job = new AppJob
        {
            Id = Guid.CreateVersion7(),
            JobType = command.JobType,
            OwnerId = command.OwnerId,
            DeduplicationKey = command.DeduplicationKey,
            PayloadJson = command.Payload is null ? null : JsonSerializer.Serialize(command.Payload),
            CorrelationId = resolvedCorrelationId is { Length: > 128 } ? resolvedCorrelationId[..128] : resolvedCorrelationId,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        db.Jobs.Add(job);
        return job;
    }

    public async Task<Guid> EnqueueAsync<TJob>(
        Guid ownerId,
        string jobType,
        object? payload,
        string? dedupKey,
        Expression<Func<TJob, Guid, CancellationToken, Task>> jobCall,
        CancellationToken ct,
        string? correlationId = null,
        string queue = "default")
    {
        if (dedupKey is not null && await FindExistingAsync(new ExistingJobQuery(ownerId, jobType, dedupKey), ct) is Guid priorId)
        {
            return priorId;
        }

        var job = Stage(new StageJobCommand<object?>(ownerId, jobType, payload, dedupKey, correlationId));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (dedupKey is not null
            && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(job).State = EntityState.Detached;
            if (await FindExistingAsync(new ExistingJobQuery(ownerId, jobType, dedupKey), ct) is Guid existingId)
            {
                return existingId;
            }
            throw;
        }

        var hangfireJobId = DispatchToHangfire(job.Id, jobCall, queue);
        job.HangfireJobId = hangfireJobId;
        await db.SaveChangesAsync(ct);
        return job.Id;
    }

    public string DispatchToHangfire<TJob>(
        Guid jobId,
        Expression<Func<TJob, Guid, CancellationToken, Task>> jobCall,
        string queue = "default")
    {
        var rewritten = RewriteWithJobId(jobCall, jobId);
        return string.Equals(queue, "default", StringComparison.OrdinalIgnoreCase)
            ? hangfire.Enqueue(rewritten)
            : hangfire.Create(rewritten, new EnqueuedState(queue));
    }

    private static Expression<Func<TJob, Task>> RewriteWithJobId<TJob>(
        Expression<Func<TJob, Guid, CancellationToken, Task>> template,
        Guid jobId)
    {
        var jobParam = template.Parameters[0];
        var body = new ParameterReplacer(
            template.Parameters[1], Expression.Constant(jobId),
            template.Parameters[2], Expression.Constant(CancellationToken.None)).Visit(template.Body);
        return Expression.Lambda<Func<TJob, Task>>(body, jobParam);
    }

    private sealed class ParameterReplacer(
        ParameterExpression p1, Expression r1,
        ParameterExpression p2, Expression r2) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
        {
            if (node == p1) return r1;
            if (node == p2) return r2;
            return base.VisitParameter(node);
        }
    }
}

public sealed partial class JobExecutionHelper(
    AppDbContext db,
    AppMetrics metrics,
    TimeProvider timeProvider,
    ISystemSettingsReader settings,
    ILogger<JobExecutionHelper> logger,
    IFileStorage? storage = null,
    IModuleStateProvider? moduleStates = null,
    ILogPublisher? logPublisher = null)
{
    public async Task RunAsync(
        Guid jobId,
        Func<AppJob, CancellationToken, Task<JobFile?>> execute,
        CancellationToken ct)
    {
        var job = await db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job is null)
        {
            return;
        }

        if (moduleStates is not null && ModuleCatalog.GetOwnerModuleKeyForJobType(job.JobType) is { } ownerModule)
        {
            var modStatus = await moduleStates.GetStatusAsync(ownerModule, ct);
            if (modStatus == ModuleRuntimeStatus.Disabled)
            {
                var disabledNow = timeProvider.GetUtcNow().UtcDateTime;
                var disabledGen = Math.Max(1, job.RetryGeneration);
                var disabledAttempt = await db.JobExecutions
                    .CountAsync(e => e.JobId == job.Id && e.RetryGeneration == disabledGen, ct) + 1;
                var disabledExecId = Guid.CreateVersion7();
                var disabledSummary = SafeErrorSummary.Sanitize(
                    $"所属模块 {ownerModule} 已停用，已中止执行任务：{job.JobType}",
                    SafeErrorSummary.GenericJobExecutionFailure);
                db.JobExecutions.Add(new JobExecution
                {
                    Id = disabledExecId,
                    JobId = job.Id,
                    RetryGeneration = disabledGen,
                    AttemptNumber = disabledAttempt,
                    TriggerKind = ResolveTriggerKind(disabledGen, disabledAttempt),
                    TriggeredById = disabledGen > 1 ? job.LastRetryById ?? job.OwnerId : job.OwnerId,
                    HangfireJobId = job.HangfireJobId,
                    Status = "Failed",
                    TraceId = $"job-exec:{disabledExecId:N}",
                    ErrorCode = "MODULE_DISABLED",
                    ErrorSummary = disabledSummary,
                    StartedAtUtc = disabledNow,
                    FinishedAtUtc = disabledNow
                });
                await MarkFailedAsync(job, disabledSummary, ct);
                logPublisher?.Publish(new SystemEventLogEvent
                {
                    TraceId = !string.IsNullOrWhiteSpace(job.CorrelationId) ? job.CorrelationId : $"job-exec:{disabledExecId:N}",
                    EventCategory = SystemEventCategories.BackgroundJob,
                    EventName = job.JobType,
                    Direction = SystemEventDirections.Executed,
                    Status = SystemEventStatuses.Failed,
                    DurationMs = 0,
                    Target = $"job:{job.Id}",
                    Summary = disabledSummary,
                    ErrorCode = "MODULE_DISABLED",
                    ErrorMessage = disabledSummary,
                    ActorId = job.OwnerId,
                    ActorName = "Hangfire"
                });
                return;
            }
        }

        var executionId = Guid.CreateVersion7();
        using var activity = AppMetrics.ActivitySource.StartActivity($"job.execute {job.JobType}", ActivityKind.Consumer);
        var executionTraceId = activity is not null && activity.TraceId != default
            ? activity.TraceId.ToString()
            : $"job-exec:{executionId:N}";
        activity?.SetTag("job.type", job.JobType);
        activity?.SetTag("job.id", job.Id);
        activity?.SetTag("job.execution_id", executionId);
        if (!string.IsNullOrWhiteSpace(job.CorrelationId))
        {
            activity?.SetTag("correlation.id", job.CorrelationId);
        }

        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            ["JobId"] = job.Id,
            ["ExecutionId"] = executionId,
            ["JobType"] = job.JobType,
            ["TraceId"] = executionTraceId,
            ["OriginalTraceId"] = job.CorrelationId ?? job.Id.ToString()
        });

        var startedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        var retryGeneration = Math.Max(1, job.RetryGeneration);
        var attemptNumber = await db.JobExecutions
            .CountAsync(e => e.JobId == job.Id && e.RetryGeneration == retryGeneration, ct) + 1;
        var execution = new JobExecution
        {
            Id = executionId,
            JobId = job.Id,
            RetryGeneration = retryGeneration,
            AttemptNumber = attemptNumber,
            TriggerKind = ResolveTriggerKind(retryGeneration, attemptNumber),
            TriggeredById = retryGeneration > 1 ? job.LastRetryById ?? job.OwnerId : job.OwnerId,
            HangfireJobId = job.HangfireJobId,
            Status = "Running",
            TraceId = executionTraceId.Length > 128 ? executionTraceId[..128] : executionTraceId,
            StartedAtUtc = startedAtUtc
        };
        db.JobExecutions.Add(execution);
        job.RetryGeneration = retryGeneration;
        job.Status = BackgroundJobStatus.Running;
        job.UpdatedAtUtc = startedAtUtc;
        await db.SaveChangesAsync(ct);

        var sw = Stopwatch.StartNew();
        var correlationTraceId = !string.IsNullOrWhiteSpace(job.CorrelationId) ? job.CorrelationId : executionTraceId;
        try
        {
            var result = await execute(job, ct);
            await using var content = result?.Content;
            if (result is not null)
            {
                if (storage is null)
                {
                    throw new PermanentJobException("当前环境未启用文件服务，无法保存任务结果文件。");
                }

                var storageKey = storage.CreateKey(Path.GetExtension(result.FileName));
                await storage.WriteAsync(storageKey, result.Content, ct);
                var days = int.Parse(await settings.GetValueAsync(ExportsOptions.RetentionKey, ct), CultureInfo.InvariantCulture);
                var now = timeProvider.GetUtcNow().UtcDateTime;

                db.Files.Add(new StoredFile
                {
                    Id = result.Id,
                    StorageKey = storageKey,
                    OriginalFileName = result.FileName,
                    ContentType = result.ContentType,
                    SizeBytes = result.Content.Length,
                    OwnerId = job.OwnerId,
                    Status = "Active",
                    RelatedResourceType = "Job",
                    RelatedResourceId = job.Id.ToString(),
                    CreatedAtUtc = now,
                    ExpiresAtUtc = now.AddDays(days)
                });
                job.ResultFileId = result.Id;
            }

            var finishedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
            job.ErrorMessage = null;
            job.Status = BackgroundJobStatus.Succeeded;
            job.Progress = 100;
            job.UpdatedAtUtc = finishedAtUtc;
            execution.Status = "Succeeded";
            execution.ResultFileId = job.ResultFileId;
            execution.ErrorCode = null;
            execution.ErrorSummary = null;
            execution.FinishedAtUtc = finishedAtUtc;
            await db.SaveChangesAsync(ct);

            sw.Stop();
            metrics.RecordJobCompleted(job.JobType);
            activity?.SetStatus(ActivityStatusCode.Ok);
            logPublisher?.Publish(new SystemEventLogEvent
            {
                TraceId = correlationTraceId,
                EventCategory = SystemEventCategories.BackgroundJob,
                EventName = job.JobType,
                Direction = SystemEventDirections.Executed,
                Status = SystemEventStatuses.Succeeded,
                DurationMs = sw.ElapsedMilliseconds,
                Target = $"job:{job.Id}",
                Summary = $"execution={executionId}, attempt={attemptNumber}{(job.ResultFileId.HasValue ? $", resultFile={job.ResultFileId}" : string.Empty)}",
                ActorId = job.OwnerId,
                ActorName = "Hangfire"
            });
        }
        catch (PermanentJobException ex)
        {
            sw.Stop();
            var safeSummary = SafeErrorSummary.Sanitize(ex.Message, SafeErrorSummary.GenericJobExecutionFailure);
            activity?.SetStatus(ActivityStatusCode.Error, safeSummary);
            db.ChangeTracker.Clear();
            var fresh = await db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
            var freshExec = await db.JobExecutions.FirstOrDefaultAsync(e => e.Id == executionId, ct);
            if (fresh is not null)
            {
                await MarkFailedAsync(fresh, safeSummary, ct, freshExec, "PERMANENT_JOB_FAILURE");
            }
            ExceptionDeduplicator.MarkCaptured(ex);
            logPublisher?.Publish(new SystemEventLogEvent
            {
                TraceId = correlationTraceId,
                EventCategory = SystemEventCategories.BackgroundJob,
                EventName = job.JobType,
                Direction = SystemEventDirections.Executed,
                Status = SystemEventStatuses.Failed,
                DurationMs = sw.ElapsedMilliseconds,
                Target = $"job:{job.Id}",
                Summary = $"execution={executionId}, attempt={attemptNumber}",
                ErrorCode = "PERMANENT_JOB_FAILURE",
                ErrorMessage = safeSummary,
                ActorId = job.OwnerId,
                ActorName = "Hangfire"
            });
            logPublisher?.Publish(new ExceptionLogEvent
            {
                TraceId = correlationTraceId,
                Source = ExceptionSources.Hangfire,
                Severity = "Warning",
                RequestPath = $"job:{job.JobType}/{job.Id}",
                ErrorCode = "PERMANENT_JOB_FAILURE",
                ExceptionType = ex.GetType().FullName ?? ex.GetType().Name,
                Message = safeSummary,
                StackTrace = ex.ToString(),
                ActorId = job.OwnerId,
                ActorName = "Hangfire"
            });
            LogPermanentJobFailure(logger, jobId, executionId, job.JobType, safeSummary);
        }
        catch (Exception ex)
        {
            sw.Stop();
            var safeSummary = SafeErrorSummary.GenericJobExecutionFailure;
            activity?.SetStatus(ActivityStatusCode.Error, safeSummary);
            db.ChangeTracker.Clear();
            var fresh = await db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId, ct);
            var freshExec = await db.JobExecutions.FirstOrDefaultAsync(e => e.Id == executionId, ct);
            if (fresh is not null)
            {
                await MarkFailedAsync(fresh, safeSummary, ct, freshExec, "JOB_EXECUTION_ERROR");
            }
            ExceptionDeduplicator.MarkCaptured(ex);
            logPublisher?.Publish(new SystemEventLogEvent
            {
                TraceId = correlationTraceId,
                EventCategory = SystemEventCategories.BackgroundJob,
                EventName = job.JobType,
                Direction = SystemEventDirections.Executed,
                Status = SystemEventStatuses.Failed,
                DurationMs = sw.ElapsedMilliseconds,
                Target = $"job:{job.Id}",
                Summary = $"execution={executionId}, attempt={attemptNumber}",
                ErrorCode = "JOB_EXECUTION_ERROR",
                ErrorMessage = ex.Message,
                ActorId = job.OwnerId,
                ActorName = "Hangfire"
            });
            logPublisher?.Publish(new ExceptionLogEvent
            {
                TraceId = correlationTraceId,
                Source = ExceptionSources.Hangfire,
                Severity = "Error",
                RequestPath = $"job:{job.JobType}/{job.Id}",
                ErrorCode = "JOB_EXECUTION_ERROR",
                ExceptionType = ex.GetType().FullName ?? ex.GetType().Name,
                Message = ex.Message,
                StackTrace = ex.ToString(),
                ActorId = job.OwnerId,
                ActorName = "Hangfire"
            });
            LogUnexpectedJobFailure(logger, jobId, executionId, job.JobType, ex.GetType().Name);
            throw;
        }
    }

    private static string ResolveTriggerKind(int retryGeneration, int attemptNumber)
    {
        if (retryGeneration > 1 && attemptNumber == 1)
        {
            return "ManualRetry";
        }
        return attemptNumber > 1 ? "AutoRetry" : "Initial";
    }

    private async Task MarkFailedAsync(
        AppJob job,
        string safeSummary,
        CancellationToken ct,
        JobExecution? execution = null,
        string? errorCode = null)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var bounded = SafeErrorSummary.Sanitize(safeSummary, SafeErrorSummary.GenericJobExecutionFailure);
        job.Status = BackgroundJobStatus.Failed;
        job.ErrorMessage = bounded;
        job.UpdatedAtUtc = now;
        if (execution is not null)
        {
            execution.Status = "Failed";
            execution.ErrorCode = errorCode;
            execution.ErrorSummary = bounded;
            execution.FinishedAtUtc = now;
        }
        await db.SaveChangesAsync(ct);
        metrics.RecordJobFailed(job.JobType);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Background job {JobId} execution {ExecutionId} ({JobType}) failed permanently: {SafeSummary}")]
    private static partial void LogPermanentJobFailure(ILogger logger, Guid jobId, Guid executionId, string jobType, string safeSummary);

    [LoggerMessage(Level = LogLevel.Error, Message = "Background job {JobId} execution {ExecutionId} ({JobType}) failed with unexpected {ExceptionType}.")]
    private static partial void LogUnexpectedJobFailure(ILogger logger, Guid jobId, Guid executionId, string jobType, string exceptionType);
}

public sealed partial class HangfireDashboardAuthFilter : IDashboardAuthorizationFilter
{
    public bool Authorize(DashboardContext context)
    {
        var user = context.GetHttpContext().User;
        return user.Identity?.IsAuthenticated == true
            && (user.IsInRole("SystemAdmin") || user.IsInRole("SYSTEMADMIN"));
    }
}

public sealed partial class MaintenanceJobs(
    AppDbContext db,
    IInbox inbox,
    IOptions<RetentionOptions> retention,
    TimeProvider clock,
    IEnumerable<FailedSourceRetention> policies,
    ILogger<MaintenanceJobs> logger,
    IFileStorage? fileStorage = null)
{
    public const string FileCleanupRecurringId = "maintenance.expired-file-cleanup";
    public const string DataRetentionRecurringId = "maintenance.data-retention";

    public async Task CleanupExpiredFilesJobAsync(CancellationToken ct)
    {
        if (fileStorage is null)
        {
            return;
        }

        var cleaned = await CleanupExpiredFilesAsync(db, fileStorage, clock.GetUtcNow().UtcDateTime, ct, logger, policies);
        if (cleaned > 0)
        {
            LogExpiredFilesCleaned(logger, cleaned);
        }
    }

    public async Task ApplyRetentionJobAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var jobsBefore = now.AddDays(-retention.Value.SucceededJobsKeepDays);
        if (db.Database.IsRelational())
        {
            await db.Database.ExecuteSqlAsync($"""
                DELETE FROM jobs j
                WHERE j."Status" = {(int)BackgroundJobStatus.Succeeded}
                  AND j."UpdatedAtUtc" < {jobsBefore}
                  AND NOT EXISTS (SELECT 1 FROM files f WHERE f."Id" = j."ResultFileId" AND f."Status" = 'Active')
                """, ct);
        }
        else
        {
            var activeIds = await db.Files.Where(f => f.Status == "Active").Select(f => f.Id).ToListAsync(ct);
            var expired = await db.Jobs
                .Where(j => j.Status == BackgroundJobStatus.Succeeded
                    && j.UpdatedAtUtc < jobsBefore
                    && (!j.ResultFileId.HasValue || !activeIds.Contains(j.ResultFileId.Value)))
                .ToListAsync(ct);
            db.Jobs.RemoveRange(expired);
            await db.SaveChangesAsync(ct);
        }

        await inbox.DeleteExpiredAsync(now.AddDays(-retention.Value.ReadNotificationsKeepDays), ct);
    }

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

        var reclaimable = db.Files.Where(f => !db.FileLinks.Any(l => l.FileId == f.Id) &&
            (f.Status == "Active" || f.Status == "Deleted" || f.Status == "Staging") &&
            f.ExpiresAtUtc <= utcNow);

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

    [LoggerMessage(Level = LogLevel.Information, Message = "Cleaned up {Count} expired private files.")]
    private static partial void LogExpiredFilesCleaned(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped locked file {FileId} for resource {ResourceId}.")]
    private static partial void LogSkippedLockedExpiredFile(ILogger logger, Guid fileId, string? resourceId, Exception exception);
}
