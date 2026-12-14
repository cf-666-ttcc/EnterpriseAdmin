using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses.Domain;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Expenses.Services;

public interface IExpenseService
{
    Task<ExpenseRequestDto> CreateAsync(Guid currentUserId, CreateExpenseRequest request, string traceId, CancellationToken ct);
    Task<ExpenseRequestDto> UpdateAsync(Guid currentUserId, Guid expenseId, UpdateExpenseRequest request, string traceId, CancellationToken ct);
    Task<ExpenseRequestDto> SubmitAsync(Guid currentUserId, Guid expenseId, ExpenseActionRequest request, string traceId, CancellationToken ct);
    Task<ExpenseRequestDto> ApproveAsync(Guid currentUserId, Guid expenseId, ExpenseActionRequest request, string traceId, CancellationToken ct);
    Task<ExpenseRequestDto> RejectAsync(Guid currentUserId, Guid expenseId, ExpenseActionRequest request, string traceId, CancellationToken ct);
    Task<ExpenseRequestDto> WithdrawAsync(Guid currentUserId, Guid expenseId, ExpenseActionRequest request, string traceId, CancellationToken ct);
}

public sealed class ExpenseService : IExpenseService
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly NotificationWriter _notifications;

    public ExpenseService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        NotificationWriter notifications)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _notifications = notifications;
    }

    public async Task<ExpenseRequestDto> CreateAsync(
        Guid currentUserId,
        CreateExpenseRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (userContext, _) = await _authScope.RequirePermissionWithContextAsync(currentUserId, ExpensesModule.Create, ct);

        if (!userContext.DepartmentId.HasValue)
        {
            throw ApiException.BadRequest("USER_DEPARTMENT_REQUIRED", "当前账号未归属主部门，无法创建费用申请");
        }

        var amount = MoneyValidator.ParseAndValidateAmount(request.Amount);
        var currency = MoneyValidator.ValidateCurrency(request.Currency);
        var reason = request.Reason.Trim();
        var utcNow = DateTime.UtcNow;

        var entity = new ExpenseRequest
        {
            Id = Guid.NewGuid(),
            ApplicantId = currentUserId,
            DepartmentIdSnapshot = userContext.DepartmentId.Value,
            Amount = amount,
            Currency = currency,
            Reason = reason,
            Status = ExpenseStatus.Draft,
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };

        _dbContext.ExpenseRequests.Add(entity);
        _dbContext.ExpenseActions.Add(new ExpenseAction
        {
            Id = Guid.NewGuid(),
            ExpenseRequestId = entity.Id,
            Action = "Created",
            ActorId = currentUserId,
            ActorName = userContext.DisplayName,
            CreatedAtUtc = utcNow
        });

        _auditWriter.Stage(
            currentUserId,
            userContext.DisplayName,
            "expenses.create",
            "ExpenseRequest",
            entity.Id.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
                ["amount"] = MoneyValidator.FormatAmount(amount),
                ["currency"] = currency,
                ["departmentId"] = entity.DepartmentIdSnapshot
            });

        await _dbContext.SaveChangesAsync(ct);

        // Map directly from saved entity + actor context (eliminates redundant DB round-trip and post-commit 403/404)
        return MapToDto(entity, userContext.DisplayName, userContext.DepartmentName ?? string.Empty);
    }

    public async Task<ExpenseRequestDto> UpdateAsync(
        Guid currentUserId,
        Guid expenseId,
        UpdateExpenseRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (userContext, _) = await _authScope.RequirePermissionWithContextAsync(currentUserId, ExpensesModule.Create, ct);

        var expense = await _dbContext.ExpenseRequests
            .Include(e => e.Applicant)
            .Include(e => e.DepartmentSnapshot)
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        // Return 404 when not found OR not owned by current user to prevent ID enumeration
        if (expense is null || expense.ApplicantId != currentUserId)
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        ExpenseStateMachine.EnsureCanEdit(expense, currentUserId, request.RowVersion);

        expense.Amount = MoneyValidator.ParseAndValidateAmount(request.Amount);
        expense.Currency = MoneyValidator.ValidateCurrency(request.Currency);
        expense.Reason = request.Reason.Trim();
        expense.UpdatedAtUtc = DateTime.UtcNow;
        expense.RowVersion = Guid.NewGuid();

        _auditWriter.Stage(
            currentUserId,
            userContext.DisplayName,
            "expenses.update",
            "ExpenseRequest",
            expense.Id.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
                ["amount"] = MoneyValidator.FormatAmount(expense.Amount),
                ["currency"] = expense.Currency,
                ["departmentId"] = expense.DepartmentIdSnapshot
            });

        await _dbContext.SaveChangesAsync(ct);
        return MapToDto(expense);
    }

    public async Task<ExpenseRequestDto> SubmitAsync(
        Guid currentUserId,
        Guid expenseId,
        ExpenseActionRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (userContext, _) = await _authScope.RequirePermissionWithContextAsync(currentUserId, ExpensesModule.Create, ct);

        if (!userContext.DepartmentId.HasValue)
        {
            throw ApiException.BadRequest("USER_DEPARTMENT_REQUIRED", "当前账号未归属主部门，无法提交费用申请");
        }

        var expense = await _dbContext.ExpenseRequests
            .Include(e => e.Applicant)
            .Include(e => e.DepartmentSnapshot)
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        if (expense is null || expense.ApplicantId != currentUserId)
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        var fromStatus = expense.Status.ToString();
        var utcNow = DateTime.UtcNow;
        ExpenseStateMachine.Submit(expense, currentUserId, userContext.DepartmentId.Value, request.RowVersion, utcNow);

        _dbContext.ExpenseActions.Add(new ExpenseAction
        {
            Id = Guid.NewGuid(),
            ExpenseRequestId = expense.Id,
            Action = "Submitted",
            ActorId = currentUserId,
            ActorName = userContext.DisplayName,
            CreatedAtUtc = utcNow
        });

        _auditWriter.Stage(
            currentUserId,
            userContext.DisplayName,
            "expenses.submit",
            "ExpenseRequest",
            expense.Id.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
                ["fromStatus"] = fromStatus,
                ["toStatus"] = expense.Status.ToString(),
                ["departmentId"] = expense.DepartmentIdSnapshot
            });

        await StageApproverNotificationsAsync(expense, userContext, utcNow, ct);

        await _dbContext.SaveChangesAsync(ct);
        return MapToDto(expense, userContext.DisplayName, userContext.DepartmentName ?? expense.DepartmentSnapshot?.Name ?? string.Empty);
    }

    private async Task StageApproverNotificationsAsync(
        ExpenseRequest expense,
        UserAuthContext submitter,
        DateTime utcNow,
        CancellationToken ct)
    {
        var recipients = await _authScope.FindAuthorizedUsersAsync(
            ExpensesModule.Approve, expense.ApplicantId, expense.DepartmentIdSnapshot, submitter.AllDepartments, ct);
        var amount = MoneyValidator.FormatAmount(expense.Amount);
        var title = $"{submitter.DisplayName} 提交了 {amount} {expense.Currency} 的费用申请待您审批";
        var eventKey = $"expense-submitted-{expense.Id}-{expense.RowVersion:N}";
        foreach (var approverId in recipients.Where(id => id != expense.ApplicantId))
        {
            _notifications.Stage(approverId, title, $"/expenses/{expense.Id}", eventKey, utcNow);
        }
    }

    public async Task<ExpenseRequestDto> ApproveAsync(
        Guid currentUserId,
        Guid expenseId,
        ExpenseActionRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (userContext, approveScope) = await _authScope.RequirePermissionWithContextAsync(currentUserId, ExpensesModule.Approve, ct);

        var expense = await _dbContext.ExpenseRequests
            .Include(e => e.Applicant)
            .Include(e => e.DepartmentSnapshot)
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        if (expense is null || !approveScope.CanAccess(currentUserId, expense.ApplicantId, expense.DepartmentIdSnapshot))
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        var fromStatus = expense.Status.ToString();
        var utcNow = DateTime.UtcNow;
        ExpenseStateMachine.Approve(expense, currentUserId, request.RowVersion, utcNow);

        _dbContext.ExpenseActions.Add(new ExpenseAction
        {
            Id = Guid.NewGuid(),
            ExpenseRequestId = expense.Id,
            Action = "Approved",
            ActorId = currentUserId,
            ActorName = userContext.DisplayName,
            Reason = request.Reason?.Trim(),
            CreatedAtUtc = utcNow
        });

        _auditWriter.Stage(
            currentUserId,
            userContext.DisplayName,
            "expenses.approve",
            "ExpenseRequest",
            expense.Id.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
                ["fromStatus"] = fromStatus,
                ["toStatus"] = expense.Status.ToString(),
                ["departmentId"] = expense.DepartmentIdSnapshot
            });

        _notifications.Stage(expense.ApplicantId, "您的费用申请已通过审批", $"/expenses/{expense.Id}",
            $"expense-approved-{expense.Id}-{expense.RowVersion:N}", utcNow);

        await _dbContext.SaveChangesAsync(ct);
        return MapToDto(expense);
    }

    public async Task<ExpenseRequestDto> RejectAsync(
        Guid currentUserId,
        Guid expenseId,
        ExpenseActionRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (userContext, approveScope) = await _authScope.RequirePermissionWithContextAsync(currentUserId, ExpensesModule.Approve, ct);

        var expense = await _dbContext.ExpenseRequests
            .Include(e => e.Applicant)
            .Include(e => e.DepartmentSnapshot)
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        if (expense is null || !approveScope.CanAccess(currentUserId, expense.ApplicantId, expense.DepartmentIdSnapshot))
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        var fromStatus = expense.Status.ToString();
        var utcNow = DateTime.UtcNow;
        ExpenseStateMachine.Reject(expense, currentUserId, request.Reason, request.RowVersion, utcNow);

        _dbContext.ExpenseActions.Add(new ExpenseAction
        {
            Id = Guid.NewGuid(),
            ExpenseRequestId = expense.Id,
            Action = "Rejected",
            ActorId = currentUserId,
            ActorName = userContext.DisplayName,
            Reason = request.Reason!.Trim(),
            CreatedAtUtc = utcNow
        });

        _auditWriter.Stage(
            currentUserId,
            userContext.DisplayName,
            "expenses.reject",
            "ExpenseRequest",
            expense.Id.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
                ["fromStatus"] = fromStatus,
                ["toStatus"] = expense.Status.ToString(),
                ["reason"] = request.Reason!.Trim()
            });

        _notifications.Stage(expense.ApplicantId, "您的费用申请已被驳回", $"/expenses/{expense.Id}",
            $"expense-rejected-{expense.Id}-{expense.RowVersion:N}", utcNow);

        await _dbContext.SaveChangesAsync(ct);
        return MapToDto(expense);
    }

    public async Task<ExpenseRequestDto> WithdrawAsync(
        Guid currentUserId,
        Guid expenseId,
        ExpenseActionRequest request,
        string traceId,
        CancellationToken ct)
    {
        var userContext = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);
        var hasCreate = userContext.Grants.Any(g => string.Equals(g.PermissionCode, ExpensesModule.Create, StringComparison.Ordinal));
        if (!hasCreate)
        {
            throw ApiException.Forbidden("PERMISSION_DENIED", $"缺少操作权限：{ExpensesModule.Create}");
        }

        var expense = await _dbContext.ExpenseRequests
            .Include(e => e.Applicant)
            .Include(e => e.DepartmentSnapshot)
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        // Allow applicant to withdraw their own draft/pending expense even after a department transfer
        if (expense is null || expense.ApplicantId != currentUserId)
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        var fromStatus = expense.Status.ToString();
        var utcNow = DateTime.UtcNow;
        ExpenseStateMachine.Withdraw(expense, currentUserId, request.RowVersion, utcNow);

        _dbContext.ExpenseActions.Add(new ExpenseAction
        {
            Id = Guid.NewGuid(),
            ExpenseRequestId = expense.Id,
            Action = "Withdrawn",
            ActorId = currentUserId,
            ActorName = userContext.DisplayName,
            Reason = request.Reason?.Trim(),
            CreatedAtUtc = utcNow
        });

        _auditWriter.Stage(
            currentUserId,
            userContext.DisplayName,
            "expenses.withdraw",
            "ExpenseRequest",
            expense.Id.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
                ["fromStatus"] = fromStatus,
                ["toStatus"] = expense.Status.ToString()
            });

        await _dbContext.SaveChangesAsync(ct);
        return MapToDto(expense);
    }

    private static ExpenseRequestDto MapToDto(ExpenseRequest e, string? applicantName = null, string? departmentName = null) => new(
        e.Id,
        e.ApplicantId,
        applicantName ?? e.Applicant?.DisplayName ?? string.Empty,
        e.DepartmentIdSnapshot,
        departmentName ?? e.DepartmentSnapshot?.Name ?? string.Empty,
        MoneyValidator.FormatAmount(e.Amount),
        e.Currency,
        e.Reason,
        e.Status.ToString(),
        e.RowVersion.ToString(),
        e.CreatedAtUtc,
        e.UpdatedAtUtc,
        e.SubmittedAtUtc);
}
