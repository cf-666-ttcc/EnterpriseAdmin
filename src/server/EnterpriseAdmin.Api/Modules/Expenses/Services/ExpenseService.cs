using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses.Domain;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Expenses.Services;

public sealed class ExpenseService
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;

    public ExpenseService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
    }

    public async Task<PagedResult<ExpenseRequestDto>> ListAsync(
        Guid currentUserId,
        ExpenseListQuery queryParams,
        CancellationToken ct)
    {
        var (page, pageSize) = PaginationHelper.Normalize(queryParams.Page, queryParams.PageSize);

        var requiredPermission = queryParams.PendingApproval == true
            ? PermissionCatalog.ExpensesApprove
            : PermissionCatalog.ExpensesRead;

        var scope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, requiredPermission, ct);

        var query = _dbContext.ExpenseRequests
            .AsNoTracking()
            .Include(e => e.Applicant)
            .Include(e => e.DepartmentSnapshot)
            .AsQueryable();

        query = _authScope.ApplyExpenseScope(query, currentUserId, scope);

        if (queryParams.MineOnly == true)
        {
            query = query.Where(e => e.ApplicantId == currentUserId);
        }

        if (queryParams.PendingApproval == true)
        {
            query = query.Where(e => e.Status == ExpenseStatus.PendingApproval && e.ApplicantId != currentUserId);
        }
        else if (!string.IsNullOrWhiteSpace(queryParams.Status)
                 && Enum.TryParse<ExpenseStatus>(queryParams.Status, ignoreCase: true, out var statusFilter))
        {
            query = query.Where(e => e.Status == statusFilter);
        }

        if (!string.IsNullOrWhiteSpace(queryParams.Keyword))
        {
            var kw = queryParams.Keyword.Trim();
            query = query.Where(e => e.Reason.Contains(kw) || e.Applicant.DisplayName.Contains(kw));
        }

        var total = await query.CountAsync(ct);

        // Whitelisted sorting + deterministic secondary sort by Id
        var desc = !string.Equals(queryParams.SortDir, "asc", StringComparison.OrdinalIgnoreCase);
        query = (queryParams.SortBy?.ToLowerInvariant()) switch
        {
            "amount" => desc
                ? query.OrderByDescending(e => e.Amount).ThenByDescending(e => e.Id)
                : query.OrderBy(e => e.Amount).ThenBy(e => e.Id),
            "status" => desc
                ? query.OrderByDescending(e => e.Status).ThenByDescending(e => e.Id)
                : query.OrderBy(e => e.Status).ThenBy(e => e.Id),
            "updatedat" => desc
                ? query.OrderByDescending(e => e.UpdatedAtUtc).ThenByDescending(e => e.Id)
                : query.OrderBy(e => e.UpdatedAtUtc).ThenBy(e => e.Id),
            _ => desc
                ? query.OrderByDescending(e => e.CreatedAtUtc).ThenByDescending(e => e.Id)
                : query.OrderBy(e => e.CreatedAtUtc).ThenBy(e => e.Id)
        };

        var items = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return new PagedResult<ExpenseRequestDto>(
            items.Select(MapToDto).ToList(),
            page,
            pageSize,
            total);
    }

    public async Task<ExpenseRequestDto> GetByIdAsync(Guid currentUserId, Guid expenseId, CancellationToken ct)
    {
        var scope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.ExpensesRead, ct);

        var expense = await _dbContext.ExpenseRequests
            .AsNoTracking()
            .Include(e => e.Applicant)
            .Include(e => e.DepartmentSnapshot)
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        if (expense is null || !scope.CanAccess(currentUserId, expense.ApplicantId, expense.DepartmentIdSnapshot))
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        return MapToDto(expense);
    }

    public async Task<IReadOnlyList<ExpenseActionDto>> GetTimelineAsync(Guid currentUserId, Guid expenseId, CancellationToken ct)
    {
        var scope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.ExpensesRead, ct);

        var expense = await _dbContext.ExpenseRequests
            .AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        if (expense is null || !scope.CanAccess(currentUserId, expense.ApplicantId, expense.DepartmentIdSnapshot))
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        var actions = await _dbContext.ExpenseActions
            .AsNoTracking()
            .Where(a => a.ExpenseRequestId == expenseId)
            .OrderBy(a => a.CreatedAtUtc)
            .ToListAsync(ct);

        return actions.Select(a => new ExpenseActionDto(
            a.Id,
            a.ExpenseRequestId,
            a.Action,
            a.ActorId,
            a.ActorName,
            a.Reason,
            a.CreatedAtUtc)).ToList();
    }

    public async Task<ExpenseRequestDto> CreateAsync(
        Guid currentUserId,
        CreateExpenseRequest request,
        string traceId,
        CancellationToken ct)
    {
        await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.ExpensesCreate, ct);
        var userContext = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);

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

        return await GetByIdAsync(currentUserId, entity.Id, ct);
    }

    public async Task<ExpenseRequestDto> UpdateAsync(
        Guid currentUserId,
        Guid expenseId,
        UpdateExpenseRequest request,
        string traceId,
        CancellationToken ct)
    {
        await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.ExpensesCreate, ct);

        var expense = await _dbContext.ExpenseRequests
            .Include(e => e.Applicant)
            .Include(e => e.DepartmentSnapshot)
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        if (expense is null)
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        ExpenseStateMachine.EnsureCanEdit(expense, currentUserId, request.RowVersion);

        expense.Amount = MoneyValidator.ParseAndValidateAmount(request.Amount);
        expense.Currency = MoneyValidator.ValidateCurrency(request.Currency);
        expense.Reason = request.Reason.Trim();
        expense.UpdatedAtUtc = DateTime.UtcNow;
        expense.RowVersion = Guid.NewGuid();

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
        await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.ExpensesCreate, ct);
        var userContext = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);

        if (!userContext.DepartmentId.HasValue)
        {
            throw ApiException.BadRequest("USER_DEPARTMENT_REQUIRED", "当前账号未归属主部门，无法提交费用申请");
        }

        var expense = await _dbContext.ExpenseRequests
            .Include(e => e.Applicant)
            .Include(e => e.DepartmentSnapshot)
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        if (expense is null)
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

        await _dbContext.SaveChangesAsync(ct);
        return await GetByIdAsync(currentUserId, expense.Id, ct);
    }

    public async Task<ExpenseRequestDto> ApproveAsync(
        Guid currentUserId,
        Guid expenseId,
        ExpenseActionRequest request,
        string traceId,
        CancellationToken ct)
    {
        var approveScope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.ExpensesApprove, ct);
        var userContext = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);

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

        _dbContext.Notifications.Add(new Notification
        {
            Id = Guid.NewGuid(),
            RecipientId = expense.ApplicantId,
            Title = "您的费用申请已通过审批",
            LinkUrl = $"/expenses/{expense.Id}",
            EventKey = $"expense-approved-{expense.Id}",
            CreatedAtUtc = utcNow
        });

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
        var approveScope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.ExpensesApprove, ct);
        var userContext = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);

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

        _dbContext.Notifications.Add(new Notification
        {
            Id = Guid.NewGuid(),
            RecipientId = expense.ApplicantId,
            Title = "您的费用申请已被驳回",
            LinkUrl = $"/expenses/{expense.Id}",
            EventKey = $"expense-rejected-{expense.Id}",
            CreatedAtUtc = utcNow
        });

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
        var readScope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.ExpensesRead, ct);
        var userContext = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);

        var expense = await _dbContext.ExpenseRequests
            .Include(e => e.Applicant)
            .Include(e => e.DepartmentSnapshot)
            .FirstOrDefaultAsync(e => e.Id == expenseId, ct);

        if (expense is null || !readScope.CanAccess(currentUserId, expense.ApplicantId, expense.DepartmentIdSnapshot))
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

    public async Task<DashboardSummaryDto> GetDashboardSummaryAsync(Guid currentUserId, CancellationToken ct)
    {
        var context = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);

        var readScope = ScopeEvaluator.EvaluateForOperation(
            PermissionCatalog.ExpensesRead,
            context.DepartmentId,
            context.Grants,
            context.AllDepartments);

        var approveScope = ScopeEvaluator.EvaluateForOperation(
            PermissionCatalog.ExpensesApprove,
            context.DepartmentId,
            context.Grants,
            context.AllDepartments);

        var pendingApprovalCount = 0;
        if (approveScope.HasPermission)
        {
            var approveQuery = _authScope.ApplyExpenseScope(
                _dbContext.ExpenseRequests.AsNoTracking(),
                currentUserId,
                approveScope);
            pendingApprovalCount = await approveQuery
                .CountAsync(e => e.Status == ExpenseStatus.PendingApproval && e.ApplicantId != currentUserId, ct);
        }

        var myDraftCount = 0;
        var myPendingCount = 0;
        var myApprovedCount = 0;
        var visibleTotalCount = 0;
        var visibleTotalAmountCny = 0m;

        if (readScope.HasPermission)
        {
            var visibleQuery = _authScope.ApplyExpenseScope(
                _dbContext.ExpenseRequests.AsNoTracking(),
                currentUserId,
                readScope);

            visibleTotalCount = await visibleQuery.CountAsync(ct);
            visibleTotalAmountCny = await visibleQuery
                .Where(e => e.Currency == "CNY")
                .SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;

            myDraftCount = await visibleQuery.CountAsync(e => e.ApplicantId == currentUserId && e.Status == ExpenseStatus.Draft, ct);
            myPendingCount = await visibleQuery.CountAsync(e => e.ApplicantId == currentUserId && e.Status == ExpenseStatus.PendingApproval, ct);
            myApprovedCount = await visibleQuery.CountAsync(e => e.ApplicantId == currentUserId && e.Status == ExpenseStatus.Approved, ct);
        }

        return new DashboardSummaryDto(
            pendingApprovalCount,
            myDraftCount,
            myPendingCount,
            myApprovedCount,
            visibleTotalCount,
            MoneyValidator.FormatAmount(visibleTotalAmountCny));
    }

    private static ExpenseRequestDto MapToDto(ExpenseRequest e) => new(
        e.Id,
        e.ApplicantId,
        e.Applicant?.DisplayName ?? string.Empty,
        e.DepartmentIdSnapshot,
        e.DepartmentSnapshot?.Name ?? string.Empty,
        MoneyValidator.FormatAmount(e.Amount),
        e.Currency,
        e.Reason,
        e.Status.ToString(),
        e.RowVersion.ToString(),
        e.CreatedAtUtc,
        e.UpdatedAtUtc,
        e.SubmittedAtUtc);
}
