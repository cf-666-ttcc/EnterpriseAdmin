using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Controllers;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EnterpriseAdmin.Api.Modules.Expenses.Controllers;

public sealed record EnqueueExpenseExportRequest(
    string? Status = null,
    bool? MineOnly = null,
    string? Keyword = null);

public sealed record EnqueueExpenseImportRequest(
    string? BatchKey = null,
    IReadOnlyList<ExpenseImportRowPayload>? Rows = null);

[ApiController]
[Route("api/v1/expenses")]
[Authorize]
public sealed class ExpensesController : ControllerBase
{
    private readonly IExpenseService _expenseService;
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;

    public ExpensesController(
        IExpenseService expenseService,
        AppDbContext dbContext,
        IAuthorizationScopeService authScope)
    {
        _expenseService = expenseService;
        _dbContext = dbContext;
        _authScope = authScope;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<ExpenseRequestDto>>> List(
        [FromQuery] ExpenseListQuery query,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.ListAsync(userId, query, ct));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ExpenseRequestDto>> GetById(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.GetByIdAsync(userId, id, ct));
    }

    [HttpGet("{id:guid}/timeline")]
    public async Task<ActionResult<IReadOnlyList<ExpenseActionDto>>> GetTimeline(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.GetTimelineAsync(userId, id, ct));
    }

    [HttpPost]
    public async Task<ActionResult<ExpenseRequestDto>> Create(
        [FromBody] CreateExpenseRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var created = await _expenseService.CreateAsync(userId, request, HttpContext.TraceIdentifier, ct);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<ExpenseRequestDto>> Update(
        Guid id,
        [FromBody] UpdateExpenseRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.UpdateAsync(userId, id, request, HttpContext.TraceIdentifier, ct));
    }

    [HttpPost("{id:guid}/submit")]
    public async Task<ActionResult<ExpenseRequestDto>> Submit(
        Guid id,
        [FromBody] ExpenseActionRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.SubmitAsync(userId, id, request, HttpContext.TraceIdentifier, ct));
    }

    [HttpPost("{id:guid}/approve")]
    public async Task<ActionResult<ExpenseRequestDto>> Approve(
        Guid id,
        [FromBody] ExpenseActionRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.ApproveAsync(userId, id, request, HttpContext.TraceIdentifier, ct));
    }

    [HttpPost("{id:guid}/reject")]
    public async Task<ActionResult<ExpenseRequestDto>> Reject(
        Guid id,
        [FromBody] ExpenseActionRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.RejectAsync(userId, id, request, HttpContext.TraceIdentifier, ct));
    }

    [HttpPost("{id:guid}/withdraw")]
    public async Task<ActionResult<ExpenseRequestDto>> Withdraw(
        Guid id,
        [FromBody] ExpenseActionRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.WithdrawAsync(userId, id, request, HttpContext.TraceIdentifier, ct));
    }

    [HttpPost("exports")]
    [EnableRateLimiting("export")]
    public async Task<ActionResult<EnqueuedJobResponse>> EnqueueExport(
        [FromBody] EnqueueExpenseExportRequest? request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (_, effective) = await _authScope.EvaluateExpenseExportScopeAsync(userId, ct);

        if (!effective.HasPermission)
        {
            throw ApiException.Forbidden("PERMISSION_DENIED", "缺少费用导出或查看权限");
        }

        if (!string.IsNullOrWhiteSpace(request?.Status)
            && (!Enum.TryParse<ExpenseStatus>(request.Status.Trim(), ignoreCase: true, out var parsedStatus)
                || !Enum.IsDefined(parsedStatus)))
        {
            throw ApiException.BadRequest("INVALID_EXPENSE_STATUS", $"无效的费用申请状态：{request.Status}");
        }

        var payload = new ExpenseExportJobPayload(
            request?.Status,
            request?.MineOnly,
            request?.Keyword,
            effective.ToSnapshot());

        var utcNow = DateTime.UtcNow;
        var job = new BackgroundJob
        {
            Id = Guid.NewGuid(),
            JobType = "ExpenseExport",
            OwnerId = userId,
            Status = BackgroundJobStatus.Pending,
            PayloadJson = JsonSerializer.Serialize(payload),
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        _dbContext.Jobs.Add(job);
        await _dbContext.SaveChangesAsync(ct);

        var statusUrl = $"/api/v1/jobs/{job.Id}";
        return Accepted(statusUrl, new EnqueuedJobResponse(job.Id, statusUrl));
    }

    [HttpPost("imports")]
    [EnableRateLimiting("import")]
    public async Task<ActionResult<EnqueuedJobResponse>> EnqueueImport(
        [FromBody] EnqueueExpenseImportRequest? request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, PermissionCatalog.ExpensesCreate, ct);

        var rows = request?.Rows;
        if (rows is null || rows.Count == 0)
        {
            throw ApiException.BadRequest("IMPORT_EMPTY", "导入数据不能为空");
        }

        if (rows.Count > 500)
        {
            throw ApiException.BadRequest("IMPORT_TOO_MANY_ROWS", "单次导入最多支持 500 行");
        }

        var dedupKey = string.IsNullOrWhiteSpace(request?.BatchKey) ? null : request.BatchKey.Trim();
        if (dedupKey is not null)
        {
            if (dedupKey.Length > 128)
            {
                throw ApiException.BadRequest("INVALID_BATCH_KEY", "批次去重键长度不能超过 128 个字符");
            }

            var existingJob = await _dbContext.Jobs
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    j => j.OwnerId == userId
                         && j.JobType == "ExpenseImport"
                         && j.DeduplicationKey == dedupKey
                         && j.Status != BackgroundJobStatus.Failed,
                    ct);

            if (existingJob is not null)
            {
                var existingStatusUrl = $"/api/v1/jobs/{existingJob.Id}";
                return Accepted(existingStatusUrl, new EnqueuedJobResponse(existingJob.Id, existingStatusUrl));
            }
        }

        var rowNumbers = new HashSet<int>();
        foreach (var row in rows)
        {
            if (!rowNumbers.Add(row.RowNumber))
            {
                throw ApiException.BadRequest("INVALID_IMPORT_ROW", $"导入行号重复：{row.RowNumber}");
            }

            if (row.RowNumber <= 0)
            {
                throw ApiException.BadRequest("INVALID_IMPORT_ROW", "导入行号必须大于 0");
            }

            if (string.IsNullOrWhiteSpace(row.Reason))
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", $"第 {row.RowNumber} 行费用事由不能为空", new Dictionary<string, string[]>
                {
                    [$"row[{row.RowNumber}].reason"] = ["费用事由不能为空"]
                });
            }

            if (row.Reason.Trim().Length > 900)
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", $"第 {row.RowNumber} 行费用事由不能超过 900 个字符", new Dictionary<string, string[]>
                {
                    [$"row[{row.RowNumber}].reason"] = ["费用事由不能超过 900 个字符"]
                });
            }

            MoneyValidator.ParseAndValidateAmount(row.Amount, $"row[{row.RowNumber}].amount");
            MoneyValidator.ValidateCurrency(row.Currency, $"row[{row.RowNumber}].currency");
        }

        var utcNow = DateTime.UtcNow;
        var job = new BackgroundJob
        {
            Id = Guid.NewGuid(),
            JobType = "ExpenseImport",
            OwnerId = userId,
            Status = BackgroundJobStatus.Pending,
            DeduplicationKey = dedupKey,
            PayloadJson = JsonSerializer.Serialize(rows),
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        _dbContext.Jobs.Add(job);
        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (dedupKey is not null
                                           && ex.InnerException is PostgresException pgEx
                                           && pgEx.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            _dbContext.Entry(job).State = EntityState.Detached;
            var racedJob = await _dbContext.Jobs
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    j => j.OwnerId == userId
                         && j.JobType == "ExpenseImport"
                         && j.DeduplicationKey == dedupKey
                         && j.Status != BackgroundJobStatus.Failed,
                    ct);
            if (racedJob is not null)
            {
                var racedUrl = $"/api/v1/jobs/{racedJob.Id}";
                return Accepted(racedUrl, new EnqueuedJobResponse(racedJob.Id, racedUrl));
            }
            throw;
        }

        var statusUrl = $"/api/v1/jobs/{job.Id}";
        return Accepted(statusUrl, new EnqueuedJobResponse(job.Id, statusUrl));
    }
}
