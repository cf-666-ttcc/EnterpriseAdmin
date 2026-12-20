using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Jobs;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EnterpriseAdmin.Api.Modules.Expenses.Controllers;

public sealed record EnqueueExpenseExportRequest(
    string? Status = null,
    bool? MineOnly = null,
    string? Keyword = null);

public sealed record EnqueueExpenseImportRequest(
    string? BatchKey = null,
    IReadOnlyList<ExpenseImportRowPayload>? Rows = null);

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/expenses")]
[Authorize]
[ModuleOwner("expenses")]
public sealed class ExpensesController : ControllerBase
{
    private readonly IExpenseService _expenseService;
    private readonly ExpenseQueries _queries;
    private readonly UserJobDispatcher _jobs;
    private readonly IAuthorizationScopeService _authScope;

    public ExpensesController(
        IExpenseService expenseService,
        ExpenseQueries queries,
        UserJobDispatcher jobs,
        IAuthorizationScopeService authScope)
    {
        _expenseService = expenseService;
        _queries = queries;
        _jobs = jobs;
        _authScope = authScope;
    }

    [HttpGet]
    [RequirePermission(ExpensesModule.Read, ExpensesModule.Approve)]
    public async Task<ActionResult<PagedResult<ExpenseRequestDto>>> List(
        [FromQuery] ExpenseListQuery query,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _queries.ListAsync(new ExpenseListCommand(userId, query), ct));
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(ExpensesModule.Read)]
    public async Task<ActionResult<ExpenseRequestDto>> GetById(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _queries.GetByIdAsync(new ExpenseLookupQuery(userId, id), ct));
    }

    [HttpGet("{id:guid}/timeline")]
    [RequirePermission(ExpensesModule.Read)]
    public async Task<ActionResult<IReadOnlyList<ExpenseActionDto>>> GetTimeline(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _queries.GetTimelineAsync(new ExpenseLookupQuery(userId, id), ct));
    }

    [HttpPost]
    [RequirePermission(ExpensesModule.Create)]
    public async Task<ActionResult<ExpenseRequestDto>> Create(
        [FromBody] CreateExpenseRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var created = await _expenseService.CreateAsync(
            new CreateExpenseCommand(userId, request, HttpContext.TraceIdentifier), ct);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPatch("{id:guid}")]
    [RequirePermission(ExpensesModule.Create)]
    public async Task<ActionResult<ExpenseRequestDto>> Update(
        Guid id,
        [FromBody] UpdateExpenseRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.UpdateAsync(
            new UpdateExpenseCommand(userId, id, request, HttpContext.TraceIdentifier), ct));
    }

    [HttpPost("{id:guid}/submit")]
    [RequirePermission(ExpensesModule.Create)]
    public async Task<ActionResult<ExpenseRequestDto>> Submit(
        Guid id,
        [FromBody] ExpenseActionRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.SubmitAsync(
            new ExpenseActionCommand(userId, id, request, HttpContext.TraceIdentifier), ct));
    }

    [HttpPost("{id:guid}/approve")]
    [RequirePermission(ExpensesModule.Approve)]
    public async Task<ActionResult<ExpenseRequestDto>> Approve(
        Guid id,
        [FromBody] ExpenseActionRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.ApproveAsync(
            new ExpenseActionCommand(userId, id, request, HttpContext.TraceIdentifier), ct));
    }

    [HttpPost("{id:guid}/reject")]
    [RequirePermission(ExpensesModule.Approve)]
    public async Task<ActionResult<ExpenseRequestDto>> Reject(
        Guid id,
        [FromBody] ExpenseActionRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.RejectAsync(
            new ExpenseActionCommand(userId, id, request, HttpContext.TraceIdentifier), ct));
    }

    [HttpPost("{id:guid}/withdraw")]
    [RequirePermission(ExpensesModule.Create)]
    public async Task<ActionResult<ExpenseRequestDto>> Withdraw(
        Guid id,
        [FromBody] ExpenseActionRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        return Ok(await _expenseService.WithdrawAsync(
            new ExpenseActionCommand(userId, id, request, HttpContext.TraceIdentifier), ct));
    }

    [HttpDelete("{id:guid}")]
    [RequirePermission(ExpensesModule.Create)]
    public async Task<IActionResult> Delete(
        Guid id,
        [FromQuery] string? rowVersion,
        CancellationToken ct)
    {
        await _expenseService.DeleteAsync(
            new DeleteExpenseCommand(User.GetRequiredUserId(), id, rowVersion, HttpContext.TraceIdentifier), ct);
        return NoContent();
    }

    [HttpPost("exports")]
    [RequirePermission(ExpensesModule.Export)]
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

        var id = await _jobs.EnqueueAsync<ExpenseExportJob>(
            userId,
            ExpenseExportJob.JobType,
            payload,
            null,
            (job, jobId, token) => job.RunAsync(jobId, token),
            ct,
            HttpContext.TraceIdentifier,
            queue: "heavy");
        return AcceptedJob(id);
    }

    [HttpPost("imports")]
    [RequirePermission(ExpensesModule.Create)]
    [EnableRateLimiting("import")]
    public async Task<ActionResult<EnqueuedJobResponse>> EnqueueImport(
        [FromBody] EnqueueExpenseImportRequest? request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(new PermissionScopeQuery(userId, ExpensesModule.Create), ct);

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
        if (dedupKey is { Length: > 128 })
        {
            throw ApiException.BadRequest("INVALID_BATCH_KEY", "批次去重键长度不能超过 128 个字符");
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

        var id = await _jobs.EnqueueAsync<ExpenseImportJob>(
            userId,
            ExpenseImportJob.JobType,
            rows,
            dedupKey,
            (job, jobId, token) => job.RunAsync(jobId, token),
            ct,
            HttpContext.TraceIdentifier,
            queue: "heavy");
        return AcceptedJob(id);
    }

    private AcceptedResult AcceptedJob(Guid id)
    {
        var response = EnqueuedJobResponse.For(id);
        return Accepted(response.StatusUrl, response);
    }
}
