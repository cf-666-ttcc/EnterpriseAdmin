using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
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

public sealed record EnqueuedJobResponse(Guid JobId, string StatusUrl);

[ApiController]
[Route("api/v1/jobs")]
[Authorize]
public sealed class JobsController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IFileStorage _fileStorage;
    private readonly IAuditWriter _auditWriter;

    public JobsController(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IFileStorage fileStorage,
        IAuditWriter auditWriter)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _fileStorage = fileStorage;
        _auditWriter = auditWriter;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<BackgroundJobDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);

        var query = _dbContext.Jobs.AsNoTracking().Where(j => j.OwnerId == userId);
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(j => j.CreatedAtUtc)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(j => new BackgroundJobDto(
                j.Id, j.JobType, j.Status.ToString(), j.Progress, j.Attempts, j.MaxAttempts,
                j.ResultFileId, j.ErrorMessage, j.CreatedAtUtc, j.UpdatedAtUtc))
            .ToListAsync(ct);

        return Ok(new PagedResult<BackgroundJobDto>(items, p, ps, total));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<BackgroundJobDto>> GetById(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var j = await _dbContext.Jobs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == userId, ct)
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");

        return Ok(new BackgroundJobDto(
            j.Id, j.JobType, j.Status.ToString(), j.Progress, j.Attempts, j.MaxAttempts,
            j.ResultFileId, j.ErrorMessage, j.CreatedAtUtc, j.UpdatedAtUtc));
    }

    [HttpPost("{id:guid}/retry")]
    public async Task<ActionResult<BackgroundJobDto>> Retry(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var job = await _dbContext.Jobs.FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == userId, ct)
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");

        if (job.Status != BackgroundJobStatus.Failed)
        {
            throw ApiException.Conflict("JOB_NOT_FAILED", "仅失败状态的任务可以重试");
        }

        job.Status = BackgroundJobStatus.Pending;
        job.Attempts = 0;
        job.ErrorMessage = null;
        job.UpdatedAtUtc = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(ct);

        return Ok(new BackgroundJobDto(
            job.Id, job.JobType, job.Status.ToString(), job.Progress, job.Attempts, job.MaxAttempts,
            job.ResultFileId, job.ErrorMessage, job.CreatedAtUtc, job.UpdatedAtUtc));
    }

    [HttpGet("{id:guid}/result")]
    public async Task<IActionResult> DownloadResult(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var job = await _dbContext.Jobs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == userId, ct)
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");

        if (job.JobType == "ExpenseExport")
        {
            // Re-check current export & read permission on download; deny if revoked
            var ctx = await _authScope.GetCurrentUserContextAsync(userId, ct);
            var readScope = ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesRead, ctx.DepartmentId, ctx.Grants, ctx.AllDepartments);
            var exportScope = ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesExport, ctx.DepartmentId, ctx.Grants, ctx.AllDepartments);
            var effective = ScopeEvaluator.Intersect(readScope, exportScope, ctx.DepartmentId);
            if (!effective.HasPermission)
            {
                throw ApiException.Forbidden("EXPORT_PERMISSION_REVOKED", "导出权限已变更或撤销，无法下载历史导出文件");
            }
        }

        if (!job.ResultFileId.HasValue)
        {
            throw ApiException.NotFound("JOB_RESULT_NOT_READY", "任务尚未生成可下载结果");
        }

        var file = await _dbContext.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == job.ResultFileId.Value, ct)
            ?? throw ApiException.NotFound("FILE_NOT_FOUND", "结果文件不存在");

        var stream = await _fileStorage.OpenReadAsync(file.StorageKey, ct)
            ?? throw ApiException.NotFound("FILE_CONTENT_MISSING", "结果文件已清理");

        _auditWriter.Stage(userId, User.Identity?.Name ?? string.Empty, "jobs.download_result", "BackgroundJob", job.Id.ToString(), "Success", HttpContext.TraceIdentifier);
        await _dbContext.SaveChangesAsync(ct);

        Response.Headers.CacheControl = "no-store, private";
        return File(stream, file.ContentType, file.OriginalFileName);
    }
}
