using EnterpriseAdmin.Api.Common.IntegrationEvents;
using EnterpriseAdmin.Api.Modules.Expenses.Contracts;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses.Domain;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Expenses.Services;

public interface IExpenseService
{
    Task<ExpenseRequestDto> CreateAsync(CreateExpenseCommand command, CancellationToken ct);
    Task<ExpenseRequestDto> UpdateAsync(UpdateExpenseCommand command, CancellationToken ct);
    Task<ExpenseRequestDto> SubmitAsync(ExpenseActionCommand command, CancellationToken ct);
    Task<ExpenseRequestDto> ApproveAsync(ExpenseActionCommand command, CancellationToken ct);
    Task<ExpenseRequestDto> RejectAsync(ExpenseActionCommand command, CancellationToken ct);
    Task<ExpenseRequestDto> WithdrawAsync(ExpenseActionCommand command, CancellationToken ct);
    Task DeleteAsync(DeleteExpenseCommand command, CancellationToken ct);
}

public sealed class ExpenseService : IExpenseService
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly IIntegrationEventBus _eventBus;
    private readonly IInbox _notifications;
    private readonly TimeProvider _timeProvider;

    public ExpenseService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        IInbox notifications,
        IIntegrationEventBus eventBus,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _notifications = notifications;
        _eventBus = eventBus;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ExpenseRequestDto> CreateAsync(CreateExpenseCommand command, CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var request = command.Request;
        var traceId = command.TraceId;
        var (userContext, _) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(currentUserId, ExpensesModule.Create), ct);

        if (!userContext.DepartmentId.HasValue)
        {
            throw ApiException.BadRequest("USER_DEPARTMENT_REQUIRED", "当前账号未归属主部门，无法创建费用申请");
        }

        var amount = MoneyValidator.ParseAndValidateAmount(request.Amount);
        var currency = MoneyValidator.ValidateCurrency(request.Currency);
        var reason = request.Reason.Trim();
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;

        var entity = new ExpenseRequest
        {
            Id = Guid.CreateVersion7(),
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
            Id = Guid.CreateVersion7(),
            ExpenseRequestId = entity.Id,
            Action = "Created",
            ActorId = currentUserId,
            ActorName = userContext.DisplayName,
            CreatedAtUtc = utcNow
        });

        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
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
                }
            )
        );

        await _dbContext.SaveChangesAsync(ct);

        // Map directly from saved entity + actor context (eliminates redundant DB round-trip and post-commit 403/404)
        return MapToDto(entity, userContext.DisplayName, userContext.DepartmentName ?? string.Empty);
    }

    public async Task<ExpenseRequestDto> UpdateAsync(
        UpdateExpenseCommand command,
        CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var expenseId = command.ExpenseId;
        var request = command.Request;
        var traceId = command.TraceId;
        var (userContext, _) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(currentUserId, ExpensesModule.Create), ct);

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
        expense.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        expense.RowVersion = Guid.NewGuid();

        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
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
                }
            )
        );

        await _dbContext.SaveChangesAsync(ct);
        return MapToDto(expense);
    }

    public async Task<ExpenseRequestDto> SubmitAsync(
        ExpenseActionCommand command,
        CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var expenseId = command.ExpenseId;
        var request = command.Request;
        var traceId = command.TraceId;
        var (userContext, _) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(currentUserId, ExpensesModule.Create), ct);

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
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        ExpenseStateMachine.Submit(expense, currentUserId, userContext.DepartmentId.Value, request.RowVersion, utcNow);

        _dbContext.ExpenseActions.Add(new ExpenseAction
        {
            Id = Guid.CreateVersion7(),
            ExpenseRequestId = expense.Id,
            Action = "Submitted",
            ActorId = currentUserId,
            ActorName = userContext.DisplayName,
            CreatedAtUtc = utcNow
        });

        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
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
                }
            )
        );

        await _eventBus.SaveAndPublishAsync(
            _dbContext,
            new ExpenseSubmitted(
                expense.Id,
                expense.RowVersion,
                expense.ApplicantId,
                expense.DepartmentIdSnapshot,
                userContext.DisplayName,
                MoneyValidator.FormatAmount(expense.Amount),
                expense.Currency),
            ct);
        return MapToDto(expense, userContext.DisplayName, userContext.DepartmentName ?? expense.DepartmentSnapshot?.Name ?? string.Empty);
    }

    public async Task<ExpenseRequestDto> ApproveAsync(
        ExpenseActionCommand command,
        CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var expenseId = command.ExpenseId;
        var request = command.Request;
        var traceId = command.TraceId;
        var (userContext, approveScope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(currentUserId, ExpensesModule.Approve), ct);

        var expense = await _dbContext.ExpenseRequests
            .Include(e => e.Applicant)
            .Include(e => e.DepartmentSnapshot)
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        if (expense is null || !approveScope.CanAccess(currentUserId, expense.ApplicantId, expense.DepartmentIdSnapshot))
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        var fromStatus = expense.Status.ToString();
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        try
        {
            ExpenseStateMachine.Approve(expense, currentUserId, request.RowVersion, utcNow);
        }
        catch (ApiException ex) when (ex.Code == "EXPENSE_SELF_APPROVAL_FORBIDDEN")
        {
            await _auditWriter.WriteImmediateAsync(
                new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                    currentUserId,
                    userContext.DisplayName,
                    "expenses.approve",
                    "ExpenseRequest",
                    expense.Id.ToString(),
                    "Denied",
                    traceId,
                    new Dictionary<string, object?>
                    {
                        ["failureCode"] = ex.Code,
                        ["departmentId"] = expense.DepartmentIdSnapshot
                    }
                ),

                ct
            );
            throw;
        }

        _dbContext.ExpenseActions.Add(new ExpenseAction
        {
            Id = Guid.CreateVersion7(),
            ExpenseRequestId = expense.Id,
            Action = "Approved",
            ActorId = currentUserId,
            ActorName = userContext.DisplayName,
            Reason = request.Reason?.Trim(),
            CreatedAtUtc = utcNow
        });

        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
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
                }
            )
        );

        _notifications.Stage(new StageNotificationCommand(
            expense.ApplicantId,
            string.Empty,
            new NotificationMessage("expense.approved", []),
            $"/expenses/{expense.Id}",
            $"expense-approved-{expense.Id}-{expense.RowVersion:N}",
            utcNow));

        await _dbContext.SaveChangesAsync(ct);
        return MapToDto(expense);
    }

    public async Task<ExpenseRequestDto> RejectAsync(
        ExpenseActionCommand command,
        CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var expenseId = command.ExpenseId;
        var request = command.Request;
        var traceId = command.TraceId;
        var (userContext, approveScope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(currentUserId, ExpensesModule.Approve), ct);

        var expense = await _dbContext.ExpenseRequests
            .Include(e => e.Applicant)
            .Include(e => e.DepartmentSnapshot)
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        if (expense is null || !approveScope.CanAccess(currentUserId, expense.ApplicantId, expense.DepartmentIdSnapshot))
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        var fromStatus = expense.Status.ToString();
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        try
        {
            ExpenseStateMachine.Reject(expense, currentUserId, request.Reason, request.RowVersion, utcNow);
        }
        catch (ApiException ex) when (ex.Code == "EXPENSE_SELF_APPROVAL_FORBIDDEN")
        {
            await _auditWriter.WriteImmediateAsync(
                new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                    currentUserId,
                    userContext.DisplayName,
                    "expenses.reject",
                    "ExpenseRequest",
                    expense.Id.ToString(),
                    "Denied",
                    traceId,
                    new Dictionary<string, object?>
                    {
                        ["failureCode"] = ex.Code,
                        ["departmentId"] = expense.DepartmentIdSnapshot
                    }
                ),

                ct
            );
            throw;
        }

        _dbContext.ExpenseActions.Add(new ExpenseAction
        {
            Id = Guid.CreateVersion7(),
            ExpenseRequestId = expense.Id,
            Action = "Rejected",
            ActorId = currentUserId,
            ActorName = userContext.DisplayName,
            Reason = request.Reason!.Trim(),
            CreatedAtUtc = utcNow
        });

        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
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
                }
            )
        );

        _notifications.Stage(new StageNotificationCommand(
            expense.ApplicantId,
            string.Empty,
            new NotificationMessage("expense.rejected", []),
            $"/expenses/{expense.Id}",
            $"expense-rejected-{expense.Id}-{expense.RowVersion:N}",
            utcNow));

        await _dbContext.SaveChangesAsync(ct);
        return MapToDto(expense);
    }

    public async Task<ExpenseRequestDto> WithdrawAsync(
        ExpenseActionCommand command,
        CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var expenseId = command.ExpenseId;
        var request = command.Request;
        var traceId = command.TraceId;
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
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        ExpenseStateMachine.Withdraw(expense, currentUserId, request.RowVersion, utcNow);

        _dbContext.ExpenseActions.Add(new ExpenseAction
        {
            Id = Guid.CreateVersion7(),
            ExpenseRequestId = expense.Id,
            Action = "Withdrawn",
            ActorId = currentUserId,
            ActorName = userContext.DisplayName,
            Reason = request.Reason?.Trim(),
            CreatedAtUtc = utcNow
        });

        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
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
                }
            )
        );

        await _dbContext.SaveChangesAsync(ct);
        return MapToDto(expense);
    }

    public async Task DeleteAsync(
        DeleteExpenseCommand command,
        CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var expenseId = command.ExpenseId;
        var rowVersion = command.RowVersion;
        var traceId = command.TraceId;
        var (userContext, _) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(currentUserId, ExpensesModule.Create), ct);

        var expense = await _dbContext.ExpenseRequests
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        if (expense is null || expense.ApplicantId != currentUserId)
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        var fromStatus = expense.Status.ToString();
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        ExpenseStateMachine.SoftDelete(expense, currentUserId, rowVersion, utcNow);

        _dbContext.ExpenseActions.Add(new ExpenseAction
        {
            Id = Guid.CreateVersion7(),
            ExpenseRequestId = expense.Id,
            Action = "Deleted",
            ActorId = currentUserId,
            ActorName = userContext.DisplayName,
            CreatedAtUtc = utcNow
        });

        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                currentUserId,
                userContext.DisplayName,
                "expenses.delete",
                "ExpenseRequest",
                expense.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["fromStatus"] = fromStatus,
                    ["departmentId"] = expense.DepartmentIdSnapshot
                }
            )
        );

        await _dbContext.SaveChangesAsync(ct);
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
