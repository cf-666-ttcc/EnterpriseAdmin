using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public sealed class JobsApplicationService(
    AppDbContext db,
    IAuditWriter auditWriter,
    IServiceProvider services,
    IFileStorage? fileStorage = null,
    TimeProvider? timeProvider = null,
    IModuleStateProvider? moduleStates = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<PagedResult<BackgroundJobDto>> ListAsync(
        Guid ownerId,
        JobListFilters filters,
        CancellationToken ct)
    {
        var (page, pageSize) = PaginationHelper.Normalize(filters.Page, filters.PageSize);
        var query = db.Jobs.AsNoTracking().Where(job => job.OwnerId == ownerId);
        if (!string.IsNullOrWhiteSpace(filters.JobType))
        {
            var jobType = filters.JobType.Trim();
            query = query.Where(job => job.JobType == jobType);
        }
        if (!string.IsNullOrWhiteSpace(filters.Status)
            && Enum.TryParse<BackgroundJobStatus>(filters.Status.Trim(), ignoreCase: true, out var status))
        {
            query = query.Where(job => job.Status == status);
        }

        DateTime? fromUtc = filters.FromUtc.HasValue ? NormalizeToUtc(filters.FromUtc.Value) : null;
        DateTime? toUtc = filters.ToUtc.HasValue ? NormalizeToUtc(filters.ToUtc.Value) : null;
        if (fromUtc.HasValue && toUtc.HasValue && fromUtc.Value > toUtc.Value)
        {
            throw ApiException.BadRequest("INVALID_DATE_RANGE", "开始时间不能晚于结束时间");
        }
        if (fromUtc.HasValue)
        {
            query = query.Where(job => job.CreatedAtUtc >= fromUtc.Value);
        }
        if (toUtc.HasValue)
        {
            query = query.Where(job => job.CreatedAtUtc < toUtc.Value);
        }

        var window = await PaginationHelper.WindowAsync(query, page, pageSize, filters.Cursor, ct);
        var items = await SelectJobsAsync(window.Query, ownerId, ct);
        return window.Result(items, item => (item.CreatedAtUtc, item.Id));
    }

    public async Task<BackgroundJobDto> GetByIdAsync(Guid ownerId, Guid jobId, CancellationToken ct)
    {
        var query = db.Jobs.AsNoTracking().Where(job => job.Id == jobId && job.OwnerId == ownerId);
        return (await SelectJobsAsync(query, ownerId, ct)).SingleOrDefault()
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");
    }

    public async Task<JobDownloadResult> OpenResultAsync(
        Guid ownerId,
        Guid jobId,
        string traceId,
        CancellationToken ct)
    {
        var job = await db.Jobs.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == jobId && item.OwnerId == ownerId, ct)
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");

        await EnsureJobModuleEnabledAsync(job.JobType, ct);

        var access = services.GetKeyedService<IJobResultAccess>(job.JobType)
            ?? throw ApiException.NotFound("JOB_RESULT_NOT_READY", "该任务没有可下载结果");
        var actorName = await access.AuthorizeDownloadAsync(job, ct);

        if (job.Status != BackgroundJobStatus.Succeeded || !job.ResultFileId.HasValue)
        {
            throw ApiException.NotFound("JOB_RESULT_NOT_READY", "任务尚未生成可下载结果");
        }

        var file = await db.Files.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == job.ResultFileId.Value && item.OwnerId == ownerId, ct)
            ?? throw ApiException.NotFound("FILE_NOT_FOUND", "结果文件不存在");
        if (!string.Equals(file.Status, "Active", StringComparison.OrdinalIgnoreCase)
            || (file.ExpiresAtUtc.HasValue && file.ExpiresAtUtc.Value <= _timeProvider.GetUtcNow().UtcDateTime))
        {
            throw ApiException.NotFound("FILE_EXPIRED", "导出结果文件已过期，请重新发起导出");
        }
        if (fileStorage is null)
        {
            throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法下载结果文件");
        }

        var stream = await fileStorage.OpenReadAsync(file.StorageKey, ct)
            ?? throw ApiException.NotFound("FILE_CONTENT_MISSING", "结果文件已清理");
        try
        {
            auditWriter.Stage(new AuditEventCommand(
                ownerId,
                actorName,
                "jobs.download_result",
                "BackgroundJob",
                job.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?> { ["fileId"] = file.Id, ["jobType"] = job.JobType }));
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }

        return new JobDownloadResult(stream, file.ContentType, file.OriginalFileName);
    }

    public async Task<Guid> RetryAsync(Guid ownerId, Guid jobId, string traceId, CancellationToken ct)
    {
        var probe = await db.Jobs.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == jobId && item.OwnerId == ownerId, ct)
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");

        await EnsureJobModuleEnabledAsync(probe.JobType, ct);
        var retryDispatcher = services.GetKeyedService<IJobRetryDispatcher>(probe.JobType)
            ?? throw ApiException.Conflict("JOB_RETRY_UNSUPPORTED", "该类型任务暂不支持手动重试");
        if (probe.Status != BackgroundJobStatus.Failed)
        {
            throw ApiException.Conflict("JOB_NOT_RETRYABLE", "仅失败状态的任务支持手动重试");
        }

        var dispatch = await retryDispatcher.AuthorizeRetryAsync(probe, ownerId, ct);
        BackgroundJob lockedJob;
        await using (var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null)
        {
            lockedJob = db.Database.IsRelational()
                ? await db.Jobs
                    .FromSqlInterpolated($"SELECT * FROM jobs WHERE \"Id\" = {jobId} AND \"OwnerId\" = {ownerId} FOR UPDATE")
                    .SingleOrDefaultAsync(ct)
                    ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问")
                : await db.Jobs.SingleOrDefaultAsync(item => item.Id == jobId && item.OwnerId == ownerId, ct)
                    ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");

            if (lockedJob.Status != BackgroundJobStatus.Failed)
            {
                throw ApiException.Conflict("JOB_NOT_RETRYABLE", "任务状态已变化，无法重复重试");
            }

            var now = _timeProvider.GetUtcNow().UtcDateTime;
            lockedJob.RetryGeneration = Math.Max(1, lockedJob.RetryGeneration) + 1;
            lockedJob.Status = BackgroundJobStatus.Pending;
            lockedJob.Progress = 0;
            lockedJob.ErrorMessage = null;
            lockedJob.LastRetryById = ownerId;
            lockedJob.UpdatedAtUtc = now;

            auditWriter.Stage(new AuditEventCommand(
                ownerId,
                dispatch.ActorName,
                "jobs.retry",
                "BackgroundJob",
                lockedJob.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["jobId"] = lockedJob.Id,
                    ["jobType"] = lockedJob.JobType,
                    ["retryGeneration"] = lockedJob.RetryGeneration,
                    ["originalTraceId"] = lockedJob.CorrelationId
                }));

            await db.SaveChangesAsync(ct);
            if (transaction is not null)
            {
                await transaction.CommitAsync(ct);
            }
        }

        lockedJob.HangfireJobId = dispatch.DispatchToHangfire(lockedJob.Id);
        await db.SaveChangesAsync(ct);
        return lockedJob.Id;
    }

    private async Task EnsureJobModuleEnabledAsync(string jobType, CancellationToken ct)
    {
        if (moduleStates is null) return;
        if (ModuleCatalog.GetOwnerModuleKeyForJobType(jobType) is { } moduleKey
            && !await moduleStates.IsEnabledAsync(moduleKey, ct))
        {
            throw ApiException.Forbidden("MODULE_DISABLED", $"所属模块 {moduleKey} 已停用，暂不可操作该任务");
        }
    }

    private async Task<List<BackgroundJobDto>> SelectJobsAsync(
        IQueryable<BackgroundJob> jobs,
        Guid ownerId,
        CancellationToken ct)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var rows = await jobs.Select(job => new
        {
            Job = new BackgroundJobDto(
                job.Id, job.JobType, job.Status.ToString(), job.Progress, job.ResultFileId,
                job.ErrorMessage, job.CreatedAtUtc, job.UpdatedAtUtc, false),
            Result = job.Status == BackgroundJobStatus.Succeeded && job.ResultFileId.HasValue
                && db.Files.Any(file => file.Id == job.ResultFileId && file.OwnerId == job.OwnerId
                    && file.Status == "Active" && (file.ExpiresAtUtc == null || file.ExpiresAtUtc > now))
                    ? new JobResultRequest(job.Id, job.PayloadJson)
                    : null
        }).ToListAsync(ct);

        var moduleStatuses = moduleStates is not null
            ? await moduleStates.GetAllStatusesAsync(ct)
            : null;
        var downloadable = new HashSet<Guid>();
        foreach (var group in rows.GroupBy(row => row.Job.JobType))
        {
            if (moduleStatuses is not null
                && ModuleCatalog.GetOwnerModuleKeyForJobType(group.Key) is { } ownerModule
                && moduleStatuses.TryGetValue(ownerModule, out var status)
                && status != ModuleRuntimeStatus.Enabled)
            {
                continue;
            }

            if (fileStorage is null) continue;
            var access = services.GetKeyedService<IJobResultAccess>(group.Key);
            if (access is null) continue;

            var results = group.Select(row => row.Result).OfType<JobResultRequest>().ToArray();
            if (results.Length == 0) continue;

            try
            {
                var decisions = await access.EvaluateDownloadsAsync(ownerId, group.Key, results, ct);
                foreach (var result in results)
                {
                    if (decisions[result.Id].Denial is null) downloadable.Add(result.Id);
                }
            }
            catch (ApiException exception) when (exception.StatusCode == 403)
            {
                continue;
            }
        }

        return rows.Select(row => row.Job with
        {
            ErrorMessage = SafeErrorSummary.SanitizeNullable(
                row.Job.ErrorMessage,
                SafeErrorSummary.GenericJobExecutionFailure),
            CanDownloadResult = downloadable.Contains(row.Job.Id)
        }).ToList();
    }

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
