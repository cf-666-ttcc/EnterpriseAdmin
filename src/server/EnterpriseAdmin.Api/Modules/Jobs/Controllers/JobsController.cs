using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Controllers;

public sealed record BackgroundJobDto(
    Guid Id,
    string JobType,
    [property: OpenApiStringEnum(typeof(BackgroundJobStatus))] string Status,
    int Progress,
    Guid? ResultFileId,
    string? ErrorMessage,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    bool CanDownloadResult = false);

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/jobs")]
[Authorize]
[ModuleOwner("jobs")]
public sealed class JobsController(
    AppDbContext dbContext,
    IAuditWriter auditWriter,
    IFileStorage? fileStorage = null,
    TimeProvider? timeProvider = null,
    IModuleStateProvider? moduleStates = null,
    IStructuredLogWriter? structuredLogWriter = null) : ControllerBase
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    [HttpGet]
    public async Task<ActionResult<PagedResult<BackgroundJobDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken ct,
        [FromQuery] string? cursor = null,
        [FromQuery] string? jobType = null,
        [FromQuery] string? status = null,
        [FromQuery] DateTime? fromUtc = null,
        [FromQuery] DateTime? toUtc = null)
    {
        var userId = User.GetRequiredUserId();
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);

        var query = dbContext.Jobs.AsNoTracking().Where(j => j.OwnerId == userId);
        if (!string.IsNullOrWhiteSpace(jobType))
        {
            var jt = jobType.Trim();
            query = query.Where(j => j.JobType == jt);
        }
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<BackgroundJobStatus>(status.Trim(), ignoreCase: true, out var parsedStatus))
        {
            query = query.Where(j => j.Status == parsedStatus);
        }

        DateTime? normalizedFrom = fromUtc.HasValue ? NormalizeToUtc(fromUtc.Value) : null;
        DateTime? normalizedTo = toUtc.HasValue ? NormalizeToUtc(toUtc.Value) : null;
        if (normalizedFrom.HasValue && normalizedTo.HasValue && normalizedFrom.Value > normalizedTo.Value)
        {
            throw ApiException.BadRequest("INVALID_DATE_RANGE", "开始时间不能晚于结束时间");
        }
        if (normalizedFrom.HasValue)
        {
            query = query.Where(j => j.CreatedAtUtc >= normalizedFrom.Value);
        }
        if (normalizedTo.HasValue)
        {
            query = query.Where(j => j.CreatedAtUtc < normalizedTo.Value);
        }

        var window = await PaginationHelper.WindowAsync(query, p, ps, cursor, ct);
        var items = await SelectJobsAsync(window.Query, userId, ct);

        return Ok(window.Result(items, x => (x.CreatedAtUtc, x.Id)));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<BackgroundJobDto>> GetById(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var query = dbContext.Jobs.AsNoTracking().Where(j => j.Id == id && j.OwnerId == userId);
        var job = (await SelectJobsAsync(query, userId, ct)).SingleOrDefault()
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");
        return Ok(job);
    }

    [HttpGet("{id:guid}/result")]
    public async Task<IActionResult> DownloadResult(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var job = await dbContext.Jobs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == userId, ct)
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");

        await EnsureJobModuleEnabledAsync(job.JobType, ct);

        var access = HttpContext.RequestServices.GetKeyedService<IJobResultAccess>(job.JobType)
            ?? throw ApiException.NotFound("JOB_RESULT_NOT_READY", "该任务没有可下载结果");
        var actorName = await access.AuthorizeDownloadAsync(job, ct);

        if (job.Status != BackgroundJobStatus.Succeeded || !job.ResultFileId.HasValue)
        {
            throw ApiException.NotFound("JOB_RESULT_NOT_READY", "任务尚未生成可下载结果");
        }

        var file = await dbContext.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == job.ResultFileId.Value && f.OwnerId == userId, ct)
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
            auditWriter.Stage(userId, actorName, "jobs.download_result", "BackgroundJob", job.Id.ToString(), "Success", HttpContext.TraceIdentifier,
                new Dictionary<string, object?> { ["fileId"] = file.Id, ["jobType"] = job.JobType });
            await dbContext.SaveChangesAsync(ct);

            structuredLogWriter?.EnqueueFile(new FileLog
            {
                Id = Guid.CreateVersion7(),
                FileId = file.Id,
                OriginalFileName = file.OriginalFileName,
                StorageKey = file.StorageKey,
                ContentType = file.ContentType,
                SizeBytes = file.SizeBytes,
                Purpose = file.Purpose,
                Action = FileLogActions.JobResultDownload,
                Outcome = FileLogOutcomes.Success,
                ActorId = userId,
                ActorName = actorName,
                TraceId = HttpContext.TraceIdentifier,
                CreatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime
            });
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }

        Response.Headers.CacheControl = "no-store, private";
        return File(stream, file.ContentType, file.OriginalFileName);
    }

    [HttpPost("{id:guid}/retry")]
    [ProducesResponseType<EnqueuedJobResponse>(StatusCodes.Status202Accepted)]
    public async Task<ActionResult<EnqueuedJobResponse>> Retry(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var probe = await dbContext.Jobs.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == userId, ct)
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");

        await EnsureJobModuleEnabledAsync(probe.JobType, ct);

        var retryDispatcher = HttpContext.RequestServices.GetKeyedService<IJobRetryDispatcher>(probe.JobType)
            ?? throw ApiException.Conflict("JOB_RETRY_UNSUPPORTED", "该类型任务暂不支持手动重试");

        if (probe.Status != BackgroundJobStatus.Failed)
        {
            throw ApiException.Conflict("JOB_NOT_RETRYABLE", "仅失败状态的任务支持手动重试");
        }

        var dispatch = await retryDispatcher.AuthorizeRetryAsync(probe, userId, ct);

        BackgroundJob lockedJob;
        await using (var tx = dbContext.Database.IsRelational()
            ? await dbContext.Database.BeginTransactionAsync(ct)
            : null)
        {
            lockedJob = dbContext.Database.IsRelational()
                ? await dbContext.Jobs
                    .FromSqlInterpolated($"SELECT * FROM jobs WHERE \"Id\" = {id} AND \"OwnerId\" = {userId} FOR UPDATE")
                    .SingleOrDefaultAsync(ct)
                    ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问")
                : await dbContext.Jobs.SingleOrDefaultAsync(j => j.Id == id && j.OwnerId == userId, ct)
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
            lockedJob.LastRetryById = userId;
            lockedJob.UpdatedAtUtc = now;

            auditWriter.Stage(
                userId,
                dispatch.ActorName,
                "jobs.retry",
                "BackgroundJob",
                lockedJob.Id.ToString(),
                "Success",
                HttpContext.TraceIdentifier,
                new Dictionary<string, object?>
                {
                    ["jobId"] = lockedJob.Id,
                    ["jobType"] = lockedJob.JobType,
                    ["retryGeneration"] = lockedJob.RetryGeneration,
                    ["originalTraceId"] = lockedJob.CorrelationId
                });

            await dbContext.SaveChangesAsync(ct);
            if (tx is not null)
            {
                await tx.CommitAsync(ct);
            }
        }

        lockedJob.HangfireJobId = dispatch.DispatchToHangfire(lockedJob.Id);
        await dbContext.SaveChangesAsync(ct);

        var response = EnqueuedJobResponse.For(lockedJob.Id);
        return Accepted(response.StatusUrl, response);
    }

    private async Task EnsureJobModuleEnabledAsync(string jobType, CancellationToken ct)
    {
        if (moduleStates is null) return;
        if (ModuleCatalog.GetOwnerModuleKeyForJobType(jobType) is { } moduleKey && !await moduleStates.IsEnabledAsync(moduleKey, ct))
        {
            throw ApiException.Forbidden("MODULE_DISABLED", $"所属模块 {moduleKey} 已停用，暂不可操作该任务");
        }
    }

    private async Task<List<BackgroundJobDto>> SelectJobsAsync(IQueryable<BackgroundJob> jobs, Guid ownerId, CancellationToken ct)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var rows = await jobs.Select(j => new
        {
            Job = new BackgroundJobDto(j.Id, j.JobType, j.Status.ToString(), j.Progress,
                j.ResultFileId, j.ErrorMessage, j.CreatedAtUtc, j.UpdatedAtUtc, false),
            Result = j.Status == BackgroundJobStatus.Succeeded && j.ResultFileId.HasValue &&
                dbContext.Files.Any(f => f.Id == j.ResultFileId && f.OwnerId == j.OwnerId &&
                    f.Status == "Active" && (f.ExpiresAtUtc == null || f.ExpiresAtUtc > now))
                    ? new JobResultRequest(j.Id, j.PayloadJson) : null
        }).ToListAsync(ct);

        var moduleStatuses = moduleStates is not null
            ? await moduleStates.GetAllStatusesAsync(ct)
            : null;

        var downloadable = new HashSet<Guid>();
        foreach (var group in rows.GroupBy(row => row.Job.JobType))
        {
            if (moduleStatuses is not null
                && ModuleCatalog.GetOwnerModuleKeyForJobType(group.Key) is { } ownerModule
                && moduleStatuses.TryGetValue(ownerModule, out var modStatus)
                && modStatus != ModuleRuntimeStatus.Enabled)
            {
                continue;
            }

            if (fileStorage is null) continue;
            var access = HttpContext.RequestServices.GetKeyedService<IJobResultAccess>(group.Key);
            if (access is null) continue;

            var results = group.Select(row => row.Result).OfType<JobResultRequest>().ToArray();
            if (results.Length == 0) continue;

            try
            {
                var decisions = await access.EvaluateDownloadsAsync(ownerId, group.Key, results, ct);
                foreach (var result in results)
                    if (decisions[result.Id].Denial is null) downloadable.Add(result.Id);
            }
            catch (ApiException ex) when (ex.StatusCode == StatusCodes.Status403Forbidden)
            {
                continue;
            }
        }

        return rows.Select(row => row.Job with
        {
            ErrorMessage = SafeErrorSummary.SanitizeNullable(row.Job.ErrorMessage, SafeErrorSummary.GenericJobExecutionFailure),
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
