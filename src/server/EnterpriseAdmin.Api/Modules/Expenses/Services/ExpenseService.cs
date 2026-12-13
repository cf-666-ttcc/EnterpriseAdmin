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

public interface IExpenseService
{
    Task<PagedResult<ExpenseRequestDto>> ListAsync(Guid currentUserId, ExpenseListQuery queryParams, CancellationToken ct);
    Task<ExpenseRequestDto> GetByIdAsync(Guid currentUserId, Guid expenseId, CancellationToken ct);
    Task<IReadOnlyList<ExpenseActionDto>> GetTimelineAsync(Guid currentUserId, Guid expenseId, CancellationToken ct);
    Task<ExpenseRequestDto> CreateAsync(Guid currentUserId, CreateExpenseRequest request, string traceId, CancellationToken ct);
    Task<ExpenseRequestDto> UpdateAsync(Guid currentUserId, Guid expenseId, UpdateExpenseRequest request, string traceId, CancellationToken ct);
    Task<ExpenseRequestDto> SubmitAsync(Guid currentUserId, Guid expenseId, ExpenseActionRequest request, string traceId, CancellationToken ct);
    Task<ExpenseRequestDto> ApproveAsync(Guid currentUserId, Guid expenseId, ExpenseActionRequest request, string traceId, CancellationToken ct);
    Task<ExpenseRequestDto> RejectAsync(Guid currentUserId, Guid expenseId, ExpenseActionRequest request, string traceId, CancellationToken ct);
    Task<ExpenseRequestDto> WithdrawAsync(Guid currentUserId, Guid expenseId, ExpenseActionRequest request, string traceId, CancellationToken ct);
    Task<DashboardSummaryDto> GetDashboardSummaryAsync(Guid currentUserId, CancellationToken ct);
}

public sealed class ExpenseService : IExpenseService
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

        var query = _authScope.ApplyExpenseScope(
            _dbContext.ExpenseRequests.AsNoTracking(),
            currentUserId,
            scope);

        if (queryParams.MineOnly == true)
        {
            query = query.Where(e => e.ApplicantId == currentUserId);
        }

        if (queryParams.PendingApproval == true)
        {
            query = query.Where(e => e.Status == ExpenseStatus.PendingApproval && e.ApplicantId != currentUserId);
        }
        else if (!string.IsNullOrWhiteSpace(queryParams.Status))
        {
            if (!Enum.TryParse<ExpenseStatus>(queryParams.Status.Trim(), ignoreCase: true, out var statusFilter)
                || !Enum.IsDefined(statusFilter))
            {
                throw ApiException.BadRequest("INVALID_EXPENSE_STATUS", $"无效的费用申请状态：{queryParams.Status}");
            }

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

        // Project only required columns (avoids pulling sensitive ApplicationUser columns like PasswordHash)
        var rawItems = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(e => new
            {
                e.Id,
                e.ApplicantId,
                ApplicantName = e.Applicant != null ? e.Applicant.DisplayName : string.Empty,
                e.DepartmentIdSnapshot,
                DepartmentName = e.DepartmentSnapshot != null ? e.DepartmentSnapshot.Name : string.Empty,
                e.Amount,
                e.Currency,
                e.Reason,
                e.Status,
                e.RowVersion,
                e.CreatedAtUtc,
                e.UpdatedAtUtc,
                e.SubmittedAtUtc
            })
            .ToListAsync(ct);

        var items = rawItems.Select(e => new ExpenseRequestDto(
            e.Id,
            e.ApplicantId,
            e.ApplicantName,
            e.DepartmentIdSnapshot,
            e.DepartmentName,
            MoneyValidator.FormatAmount(e.Amount),
            e.Currency,
            e.Reason,
            e.Status.ToString(),
            e.RowVersion.ToString(),
            e.CreatedAtUtc,
            e.UpdatedAtUtc,
            e.SubmittedAtUtc)).ToList();

        return new PagedResult<ExpenseRequestDto>(items, page, pageSize, total);
    }

    public async Task<ExpenseRequestDto> GetByIdAsync(Guid currentUserId, Guid expenseId, CancellationToken ct)
    {
        var scope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.ExpensesRead, ct);

        var expense = await _dbContext.ExpenseRequests
            .AsNoTracking()
            .Where(e => e.Id == expenseId)
            .Select(e => new
            {
                e.Id,
                e.ApplicantId,
                ApplicantName = e.Applicant != null ? e.Applicant.DisplayName : string.Empty,
                e.DepartmentIdSnapshot,
                DepartmentName = e.DepartmentSnapshot != null ? e.DepartmentSnapshot.Name : string.Empty,
                e.Amount,
                e.Currency,
                e.Reason,
                e.Status,
                e.RowVersion,
                e.CreatedAtUtc,
                e.UpdatedAtUtc,
                e.SubmittedAtUtc
            })
            .FirstOrDefaultAsync(ct);

        if (expense is null || !scope.CanAccess(currentUserId, expense.ApplicantId, expense.DepartmentIdSnapshot))
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        return new ExpenseRequestDto(
            expense.Id,
            expense.ApplicantId,
            expense.ApplicantName,
            expense.DepartmentIdSnapshot,
            expense.DepartmentName,
            MoneyValidator.FormatAmount(expense.Amount),
            expense.Currency,
            expense.Reason,
            expense.Status.ToString(),
            expense.RowVersion.ToString(),
            expense.CreatedAtUtc,
            expense.UpdatedAtUtc,
            expense.SubmittedAtUtc);
    }

    public async Task<IReadOnlyList<ExpenseActionDto>> GetTimelineAsync(Guid currentUserId, Guid expenseId, CancellationToken ct)
    {
        var scope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.ExpensesRead, ct);

        var expense = await _dbContext.ExpenseRequests
            .AsNoTracking()
            .Where(e => e.Id == expenseId)
            .Select(e => new { e.Id, e.ApplicantId, e.DepartmentIdSnapshot })
            .FirstOrDefaultAsync(ct);

        if (expense is null || !scope.CanAccess(currentUserId, expense.ApplicantId, expense.DepartmentIdSnapshot))
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        var actions = await _dbContext.ExpenseActions
            .AsNoTracking()
            .Where(a => a.ExpenseRequestId == expenseId)
            .OrderBy(a => a.CreatedAtUtc)
            .ThenBy(a => a.Id)
            .Select(a => new ExpenseActionDto(
                a.Id,
                a.ExpenseRequestId,
                a.Action,
                a.ActorId,
                a.ActorName,
                a.Reason,
                a.CreatedAtUtc))
            .ToListAsync(ct);

        return actions;
    }

    public async Task<ExpenseRequestDto> CreateAsync(
        Guid currentUserId,
        CreateExpenseRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (userContext, _) = await _authScope.RequirePermissionWithContextAsync(currentUserId, PermissionCatalog.ExpensesCreate, ct);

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
        var (userContext, _) = await _authScope.RequirePermissionWithContextAsync(currentUserId, PermissionCatalog.ExpensesCreate, ct);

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
        var (userContext, _) = await _authScope.RequirePermissionWithContextAsync(currentUserId, PermissionCatalog.ExpensesCreate, ct);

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
        var approveGrants = await _dbContext.RolePermissionGrants
            .AsNoTracking()
            .Where(g => g.PermissionCode == PermissionCatalog.ExpensesApprove)
            .ToListAsync(ct);

        if (approveGrants.Count == 0)
        {
            return;
        }

        var roleIds = approveGrants.Select(g => g.RoleId).Distinct().ToList();
        var candidateUsers = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join u in _dbContext.Users.AsNoTracking() on ur.UserId equals u.Id
            where roleIds.Contains(ur.RoleId) && u.IsActive && u.Id != expense.ApplicantId
            select new { u.Id, u.DepartmentId, ur.RoleId }
        ).ToListAsync(ct);

        if (candidateUsers.Count == 0)
        {
            return;
        }

        var grantsByRole = approveGrants.ToLookup(g => g.RoleId, g => new GrantRule(
            g.PermissionCode,
            g.ScopeType,
            g.IncludeSubDepartments,
            ScopeEvaluator.ParseSpecificDepartmentIds(g.SpecificDepartmentIdsJson)));

        // Build department children lookup ONCE outside the candidate loop (fixes O(Approvers * Grants * Depts))
        var childrenLookup = ScopeEvaluator.BuildChildrenLookup(submitter.AllDepartments);
        var formattedAmount = MoneyValidator.FormatAmount(expense.Amount);
        var eventKey = $"expense-submitted-{expense.Id}-{expense.RowVersion:N}";

        foreach (var group in candidateUsers.GroupBy(x => x.Id))
        {
            var approverId = group.Key;
            var approverDeptId = group.First().DepartmentId;
            var approverGrants = group.SelectMany(x => grantsByRole[x.RoleId]).ToList();

            var scope = ScopeEvaluator.EvaluateForOperation(
                PermissionCatalog.ExpensesApprove,
                approverDeptId,
                approverGrants,
                submitter.AllDepartments,
                childrenLookup);

            if (scope.CanAccess(approverId, expense.ApplicantId, expense.DepartmentIdSnapshot))
            {
                _dbContext.Notifications.Add(new Notification
                {
                    Id = Guid.NewGuid(),
                    RecipientId = approverId,
                    Title = $"{submitter.DisplayName} 提交了 {formattedAmount} {expense.Currency} 的费用申请待您审批",
                    LinkUrl = $"/expenses/{expense.Id}",
                    EventKey = eventKey,
                    CreatedAtUtc = utcNow
                });
            }
        }
    }

    public async Task<ExpenseRequestDto> ApproveAsync(
        Guid currentUserId,
        Guid expenseId,
        ExpenseActionRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (userContext, approveScope) = await _authScope.RequirePermissionWithContextAsync(currentUserId, PermissionCatalog.ExpensesApprove, ct);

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
            EventKey = $"expense-approved-{expense.Id}-{expense.RowVersion:N}",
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
        var (userContext, approveScope) = await _authScope.RequirePermissionWithContextAsync(currentUserId, PermissionCatalog.ExpensesApprove, ct);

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
            EventKey = $"expense-rejected-{expense.Id}-{expense.RowVersion:N}",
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
        var userContext = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);
        var hasCreate = userContext.Grants.Any(g => string.Equals(g.PermissionCode, PermissionCatalog.ExpensesCreate, StringComparison.Ordinal));
        if (!hasCreate)
        {
            throw ApiException.Forbidden("PERMISSION_DENIED", $"缺少操作权限：{PermissionCatalog.ExpensesCreate}");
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

    public async Task<DashboardSummaryDto> GetDashboardSummaryAsync(Guid currentUserId, CancellationToken ct)
    {
        var context = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);
        var childrenLookup = ScopeEvaluator.BuildChildrenLookup(context.AllDepartments);

        var readScope = ScopeEvaluator.EvaluateForOperation(
            PermissionCatalog.ExpensesRead,
            context.DepartmentId,
            context.Grants,
            context.AllDepartments,
            childrenLookup);

        var approveScope = ScopeEvaluator.EvaluateForOperation(
            PermissionCatalog.ExpensesApprove,
            context.DepartmentId,
            context.Grants,
            context.AllDepartments,
            childrenLookup);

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

            // Collapse 5 sequential scans into a single grouped conditional aggregation query
            var summary = await visibleQuery
                .GroupBy(_ => 1)
                .Select(g => new
                {
                    VisibleTotalCount = g.Count(),
                    VisibleTotalAmountCny = g.Sum(e => e.Currency == "CNY" ? e.Amount : 0m),
                    MyDraftCount = g.Count(e => e.ApplicantId == currentUserId && e.Status == ExpenseStatus.Draft),
                    MyPendingCount = g.Count(e => e.ApplicantId == currentUserId && e.Status == ExpenseStatus.PendingApproval),
                    MyApprovedCount = g.Count(e => e.ApplicantId == currentUserId && e.Status == ExpenseStatus.Approved)
                })
                .FirstOrDefaultAsync(ct);

            if (summary is not null)
            {
                visibleTotalCount = summary.VisibleTotalCount;
                visibleTotalAmountCny = summary.VisibleTotalAmountCny;
                myDraftCount = summary.MyDraftCount;
                myPendingCount = summary.MyPendingCount;
                myApprovedCount = summary.MyApprovedCount;
            }
        }

        return new DashboardSummaryDto(
            pendingApprovalCount,
            myDraftCount,
            myPendingCount,
            myApprovedCount,
            visibleTotalCount,
            MoneyValidator.FormatAmount(visibleTotalAmountCny));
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
