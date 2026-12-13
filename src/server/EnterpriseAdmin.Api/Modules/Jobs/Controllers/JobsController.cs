using System.Text.Json;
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
            .ThenByDescending(j => j.Id)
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

        return Ok(MapJob(j));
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

        // Re-verify caller still holds required permission before re-queuing
        if (job.JobType == "ExpenseExport")
        {
            var (_, effective) = await _authScope.EvaluateExpenseExportScopeAsync(userId, ct);
            if (!effective.HasPermission)
            {
                throw ApiException.Forbidden("EXPORT_PERMISSION_REVOKED", "导出权限已变更或撤销，无法重试导出任务");
            }
        }
        else if (job.JobType == "ExpenseImport")
        {
            await _authScope.RequirePermissionAndScopeAsync(userId, PermissionCatalog.ExpensesCreate, ct);
        }

        job.Status = BackgroundJobStatus.Pending;
        job.Progress = 0;
        job.Attempts = 0;
        job.LeaseUntilUtc = null;
        job.ResultFileId = null;
        job.ErrorMessage = null;
        job.RowVersion = Guid.NewGuid();
        job.UpdatedAtUtc = DateTime.UtcNow;
        await _dbContext.SaveChangesAsync(ct);

        return Ok(MapJob(job));
    }

    [HttpGet("{id:guid}/result")]
    public async Task<IActionResult> DownloadResult(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var job = await _dbContext.Jobs.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == userId, ct)
            ?? throw ApiException.NotFound("JOB_NOT_FOUND", "任务不存在或无权访问");

        var actorName = User.Identity?.Name ?? string.Empty;

        if (job.JobType == "ExpenseExport")
        {
            // Re-check current export & read permission and verify scope has not narrowed since export
            var (ctx, effective) = await _authScope.EvaluateExpenseExportScopeAsync(userId, ct);
            actorName = ctx.DisplayName;
            if (!effective.HasPermission)
            {
                throw ApiException.Forbidden("EXPORT_PERMISSION_REVOKED", "导出权限已变更或撤销，无法下载历史导出文件");
            }

            var exportPayload = JobPayloadSerializer.TryParseExportPayload(job.PayloadJson);
            if (exportPayload?.ScopeSnapshot is not null && !effective.Covers(exportPayload.ScopeSnapshot, ctx.DepartmentId))
            {
                throw ApiException.Forbidden("EXPORT_SCOPE_NARROWED", "导出数据范围已缩小，无法下载历史更宽范围的导出文件");
            }
        }

        if (!job.ResultFileId.HasValue)
        {
            throw ApiException.NotFound("JOB_RESULT_NOT_READY", "任务尚未生成可下载结果");
        }

        var file = await _dbContext.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == job.ResultFileId.Value, ct)
            ?? throw ApiException.NotFound("FILE_NOT_FOUND", "结果文件不存在");

        if (!string.Equals(file.Status, "Active", StringComparison.OrdinalIgnoreCase)
            || (file.ExpiresAtUtc.HasValue && file.ExpiresAtUtc.Value <= DateTime.UtcNow))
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
