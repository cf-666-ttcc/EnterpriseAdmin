using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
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
    string Status,
    int Progress,
    int Attempts,
    int MaxAttempts,
    Guid? ResultFileId,
    string? ErrorMessage,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/jobs")]
[Authorize]
public sealed class JobsController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly IFileStorage _fileStorage;
    private readonly IAuditWriter _auditWriter;
    private readonly TimeProvider _timeProvider;

    public JobsController(
        AppDbContext dbContext,
        IFileStorage fileStorage,
        IAuditWriter auditWriter,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _fileStorage = fileStorage;
        _auditWriter = auditWriter;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<BackgroundJobDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken ct,
        [FromQuery] string? cursor = null)
    {
        var userId = User.GetRequiredUserId();
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);

        var query = _dbContext.Jobs.AsNoTracking().Where(j => j.OwnerId == userId);
        var window = await PaginationHelper.WindowAsync(query, p, ps, cursor, ct);
        var items = await window.Query
            .Select(j => new BackgroundJobDto(
                j.Id, j.JobType, j.Status.ToString(), j.Progress, j.Attempts, j.MaxAttempts,
                j.ResultFileId, j.ErrorMessage, j.CreatedAtUtc, j.UpdatedAtUtc))
            .ToListAsync(ct);

        return Ok(window.Result(items, x => (x.CreatedAtUtc, x.Id)));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<BackgroundJobDto>> GetById(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var j = await _dbContext.Jobs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == userId, ct);
        if (j is not null) return Ok(MapJob(j));

        var receipt = await _dbContext.JobReceipts.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id && r.OwnerId == userId, ct)
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");
        return Ok(new BackgroundJobDto(receipt.Id, receipt.JobType, nameof(BackgroundJobStatus.Succeeded), 100,
            receipt.Attempts, receipt.MaxAttempts, null, null, receipt.CreatedAtUtc, receipt.UpdatedAtUtc));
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

        return Ok(MapJob(job));
    }

    [HttpGet("{id:guid}/result")]
    public async Task<IActionResult> DownloadResult(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var job = await _dbContext.Jobs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == userId, ct)
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");

        if (HttpContext.RequestServices.GetKeyedService<IJobHandler>(job.JobType) is not IJobResultAccess access)
        {
            throw ApiException.NotFound("JOB_RESULT_NOT_READY", "该任务没有可下载结果");
        }
        var actorName = await access.AuthorizeDownloadAsync(job, ct);

        if (!job.ResultFileId.HasValue)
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

        var stream = await _fileStorage.OpenReadAsync(file.StorageKey, ct)
            ?? throw ApiException.NotFound("FILE_CONTENT_MISSING", "结果文件已清理");

        _auditWriter.Stage(userId, actorName, "jobs.download_result", "BackgroundJob", job.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["fileId"] = file.Id, ["jobType"] = job.JobType });
        await _dbContext.SaveChangesAsync(ct);

        Response.Headers.CacheControl = "no-store, private";
        return File(stream, file.ContentType, file.OriginalFileName);
    }

    private static BackgroundJobDto MapJob(BackgroundJob j) => new(
        j.Id, j.JobType, j.Status.ToString(), j.Progress, j.Attempts, j.MaxAttempts,
        j.ResultFileId, j.ErrorMessage, j.CreatedAtUtc, j.UpdatedAtUtc);
}
