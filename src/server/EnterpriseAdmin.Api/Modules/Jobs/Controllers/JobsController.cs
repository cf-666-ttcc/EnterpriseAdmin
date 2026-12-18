using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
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
    int Attempts,
    int MaxAttempts,
    Guid? ResultFileId,
    string? ErrorMessage,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    bool CanRetry = false,
    bool CanDownloadResult = false);

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/jobs")]
[Authorize]
[ModuleOwner("jobs")]
public sealed class JobsController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly IFileStorage? _fileStorage;
    private readonly IAuditWriter _auditWriter;
    private readonly IModuleStateProvider? _moduleStates;
    private readonly TimeProvider _timeProvider;

    public JobsController(
        AppDbContext dbContext,
        IAuditWriter auditWriter,
        IFileStorage? fileStorage = null,
        TimeProvider? timeProvider = null,
        IModuleStateProvider? moduleStates = null)
    {
        _dbContext = dbContext;
        _auditWriter = auditWriter;
        _fileStorage = fileStorage;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _moduleStates = moduleStates;
    }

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

        var query = _dbContext.Jobs.AsNoTracking().Where(j => j.OwnerId == userId);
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
        var query = _dbContext.Jobs.AsNoTracking().Where(j => j.Id == id && j.OwnerId == userId);
        var job = (await SelectJobsAsync(query, userId, ct)).SingleOrDefault();
        if (job is not null) return Ok(job);

        var receipt = await _dbContext.JobReceipts.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id && r.OwnerId == userId, ct)
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");
        return Ok(new BackgroundJobDto(receipt.Id, receipt.JobType, nameof(BackgroundJobStatus.Succeeded), 100,
            receipt.Attempts, receipt.MaxAttempts, null, null, receipt.CreatedAtUtc, receipt.UpdatedAtUtc, false, false));
    }

    [HttpPost("{id:guid}/retry")]
    public async Task<ActionResult<BackgroundJobDto>> Retry(Guid id, [FromServices] JobQueue queue, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var job = await _dbContext.Jobs.FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == userId, ct)
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");

        if (job.Status != BackgroundJobStatus.Failed)
        {
            throw ApiException.Conflict("JOB_NOT_FAILED", "仅失败状态的任务可以重试");
        }

        await EnsureJobModuleEnabledAsync(job.JobType, ct);

        var handler = HttpContext.RequestServices.GetKeyedService<IJobHandler>(job.JobType)
            ?? throw ApiException.Conflict("JOB_TYPE_UNSUPPORTED", "未注册的任务类型无法重试");
        await handler.AuthorizeRetryAsync(job, ct);

        if (job.DeduplicationKey is { } key && await queue.FindExistingAsync(userId, job.JobType, key, ct) is not null)
            throw ApiException.Conflict("JOB_BATCH_EXISTS", "该批次已提交或已完成，不能重复执行");

        job.Status = BackgroundJobStatus.Pending;
        job.Progress = 0;
        job.Attempts = 0;
        job.LeaseUntilUtc = null;
        job.ResultFileId = null;
        job.ErrorMessage = null;
        job.RowVersion = Guid.NewGuid();
        job.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        await _dbContext.SaveChangesAsync(ct);
        HttpContext.RequestServices.GetRequiredService<IJobWakeupSignal>().Notify(job.JobType);

        return Ok(new BackgroundJobDto(job.Id, job.JobType, job.Status.ToString(), job.Progress, job.Attempts,
            job.MaxAttempts, job.ResultFileId, job.ErrorMessage, job.CreatedAtUtc, job.UpdatedAtUtc));
    }

    [HttpGet("{id:guid}/result")]
    public async Task<IActionResult> DownloadResult(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var job = await _dbContext.Jobs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == userId, ct)
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");

        await EnsureJobModuleEnabledAsync(job.JobType, ct);

        if (HttpContext.RequestServices.GetKeyedService<IJobHandler>(job.JobType) is not IJobResultAccess access)
        {
            throw ApiException.NotFound("JOB_RESULT_NOT_READY", "该任务没有可下载结果");
        }
        var actorName = await access.AuthorizeDownloadAsync(job, ct);

        if (job.Status != BackgroundJobStatus.Succeeded || !job.ResultFileId.HasValue)
        {
            throw ApiException.NotFound("JOB_RESULT_NOT_READY", "任务尚未生成可下载结果");
        }

        var file = await _dbContext.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == job.ResultFileId.Value && f.OwnerId == userId, ct)
            ?? throw ApiException.NotFound("FILE_NOT_FOUND", "结果文件不存在");

        if (!string.Equals(file.Status, "Active", StringComparison.OrdinalIgnoreCase)
            || (file.ExpiresAtUtc.HasValue && file.ExpiresAtUtc.Value <= _timeProvider.GetUtcNow().UtcDateTime))
        {
            throw ApiException.NotFound("FILE_EXPIRED", "导出结果文件已过期，请重新发起导出");
        }

        if (_fileStorage is null)
        {
            throw ApiException.Conflict("FILE_STORAGE_DISABLED", "当前环境未启用文件服务，无法下载结果文件");
        }

        var stream = await _fileStorage.OpenReadAsync(file.StorageKey, ct)
            ?? throw ApiException.NotFound("FILE_CONTENT_MISSING", "结果文件已清理");

        try
        {
            _auditWriter.Stage(userId, actorName, "jobs.download_result", "BackgroundJob", job.Id.ToString(), "Success", HttpContext.TraceIdentifier,
                new Dictionary<string, object?> { ["fileId"] = file.Id, ["jobType"] = job.JobType });
            await _dbContext.SaveChangesAsync(ct);
        }
        catch
        {
            await stream.DisposeAsync();
            throw;
        }

        Response.Headers.CacheControl = "no-store, private";
        return File(stream, file.ContentType, file.OriginalFileName);
    }

    private async Task EnsureJobModuleEnabledAsync(string jobType, CancellationToken ct)
    {
        if (_moduleStates is null) return;
        if (ModuleCatalog.GetOwnerModuleKeyForJobType(jobType) is { } moduleKey && !await _moduleStates.IsEnabledAsync(moduleKey, ct))
        {
            throw ApiException.Forbidden("MODULE_DISABLED", $"所属模块 {moduleKey} 已停用，暂不可操作该任务");
        }
    }

    private async Task<List<BackgroundJobDto>> SelectJobsAsync(IQueryable<BackgroundJob> jobs, Guid ownerId, CancellationToken ct)
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        var rows = await jobs.Select(j => new
        {
            Job = new BackgroundJobDto(j.Id, j.JobType, j.Status.ToString(), j.Progress, j.Attempts, j.MaxAttempts,
                j.ResultFileId, j.ErrorMessage, j.CreatedAtUtc, j.UpdatedAtUtc, j.Status == BackgroundJobStatus.Failed, false),
            Result = j.Status == BackgroundJobStatus.Succeeded && j.ResultFileId.HasValue &&
                _dbContext.Files.Any(f => f.Id == j.ResultFileId && f.OwnerId == j.OwnerId &&
                    f.Status == "Active" && (f.ExpiresAtUtc == null || f.ExpiresAtUtc > now))
                    ? new JobResultRequest(j.Id, j.PayloadJson) : null
        }).ToListAsync(ct);

        var moduleStatuses = _moduleStates is not null
            ? await _moduleStates.GetAllStatusesAsync(ct)
            : null;

        var retryableTypes = new HashSet<string>();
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

            var handler = HttpContext.RequestServices.GetKeyedService<IJobHandler>(group.Key);
            if (handler is not null) retryableTypes.Add(group.Key);
            if (_fileStorage is null || handler is not IJobResultAccess access) continue;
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
                // A revoked permission denies this type's downloads, not access to the user's task history.
                continue;
            }
        }
        return rows.Select(row => row.Job with
        {
            CanRetry = row.Job.CanRetry && retryableTypes.Contains(row.Job.JobType),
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
