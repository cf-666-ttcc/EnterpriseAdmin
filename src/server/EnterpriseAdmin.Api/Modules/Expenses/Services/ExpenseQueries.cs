using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Expenses.Services;

public sealed class ExpenseQueries(AppDbContext db, IAuthorizationScopeService authScope)
{
    public async Task<PagedResult<ExpenseRequestDto>> ListAsync(ExpenseListCommand command, CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var queryParams = command.Query;
        var (page, pageSize) = PaginationHelper.Normalize(queryParams.Page, queryParams.PageSize);

        var requiredPermission = queryParams.PendingApproval == true
            ? ExpensesModule.Approve
            : ExpensesModule.Read;

        var scope = await authScope.RequirePermissionAndScopeAsync(new PermissionScopeQuery(currentUserId, requiredPermission), ct);

        var query = ExpenseScope.Query(
            db,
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
            var kw = SearchPattern.ContainsLiteral(queryParams.Keyword.Trim());
            query = query.Where(e => EF.Functions.ILike(e.Reason, kw, "!") || EF.Functions.ILike(e.Applicant.DisplayName, kw, "!"));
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

    public async Task<ExpenseRequestDto> GetByIdAsync(ExpenseLookupQuery query, CancellationToken ct)
    {
        var currentUserId = query.CurrentUserId;
        var expenseId = query.ExpenseId;
        var scope = await authScope.RequirePermissionAndScopeAsync(new PermissionScopeQuery(currentUserId, ExpensesModule.Read), ct);

        var expense = await db.ExpenseRequests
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

    public async Task<IReadOnlyList<ExpenseActionDto>> GetTimelineAsync(ExpenseLookupQuery query, CancellationToken ct)
    {
        var currentUserId = query.CurrentUserId;
        var expenseId = query.ExpenseId;
        var scope = await authScope.RequirePermissionAndScopeAsync(new PermissionScopeQuery(currentUserId, ExpensesModule.Read), ct);

        var expense = await db.ExpenseRequests
            .AsNoTracking()
            .Where(e => e.Id == expenseId)
            .Select(e => new { e.Id, e.ApplicantId, e.DepartmentIdSnapshot })
            .FirstOrDefaultAsync(ct);

        if (expense is null || !scope.CanAccess(currentUserId, expense.ApplicantId, expense.DepartmentIdSnapshot))
        {
            throw ApiException.NotFound("EXPENSE_NOT_FOUND", "费用申请不存在或无权访问");
        }

        var actions = await db.ExpenseActions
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
}
