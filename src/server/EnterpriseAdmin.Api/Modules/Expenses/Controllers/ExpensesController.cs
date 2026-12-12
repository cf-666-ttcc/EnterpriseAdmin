using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Controllers;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Expenses.Controllers;

[ApiController]
[Route("api/v1/expenses")]
[Authorize]
public sealed class ExpensesController : ControllerBase
{
    private readonly ExpenseService _expenseService;
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;

    public ExpensesController(
        ExpenseService expenseService,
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
    public async Task<ActionResult<EnqueuedJobResponse>> EnqueueExport(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var ctx = await _authScope.GetCurrentUserContextAsync(userId, ct);
        var readScope = ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesRead, ctx.DepartmentId, ctx.Grants, ctx.AllDepartments);
        var exportScope = ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesExport, ctx.DepartmentId, ctx.Grants, ctx.AllDepartments);
        var effective = ScopeEvaluator.Intersect(readScope, exportScope, ctx.DepartmentId);

        if (!effective.HasPermission)
        {
            throw ApiException.Forbidden("PERMISSION_DENIED", "缺少费用导出或查看权限");
        }

        var utcNow = DateTime.UtcNow;
        var job = new BackgroundJob
        {
            Id = Guid.NewGuid(),
            JobType = "ExpenseExport",
            OwnerId = userId,
            Status = BackgroundJobStatus.Pending,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        _dbContext.Jobs.Add(job);
        await _dbContext.SaveChangesAsync(ct);

        var statusUrl = $"/api/v1/jobs/{job.Id}";
        return Accepted(statusUrl, new EnqueuedJobResponse(job.Id, statusUrl));
    }

    [HttpPost("imports")]
    public async Task<ActionResult<EnqueuedJobResponse>> EnqueueImport(
        [FromBody] IReadOnlyList<ExpenseImportRowPayload> rows,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, PermissionCatalog.ExpensesCreate, ct);

        if (rows is null || rows.Count == 0)
        {
            throw ApiException.BadRequest("IMPORT_EMPTY", "导入数据不能为空");
        }

        if (rows.Count > 500)
        {
            throw ApiException.BadRequest("IMPORT_TOO_MANY_ROWS", "单次导入最多支持 500 行");
        }

        foreach (var row in rows)
        {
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
            PayloadJson = JsonSerializer.Serialize(rows),
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        _dbContext.Jobs.Add(job);
        await _dbContext.SaveChangesAsync(ct);

        var statusUrl = $"/api/v1/jobs/{job.Id}";
        return Accepted(statusUrl, new EnqueuedJobResponse(job.Id, statusUrl));
    }
}
