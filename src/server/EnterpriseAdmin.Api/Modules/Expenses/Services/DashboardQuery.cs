using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Expenses.Services;

public sealed class DashboardQuery(AppDbContext db, IAuthorizationScopeService authScope)
{
    public async Task<DashboardSummaryDto> GetDashboardSummaryAsync(Guid currentUserId, CancellationToken ct)
    {
        var context = await authScope.GetCurrentUserContextAsync(currentUserId, ct);
        var childrenLookup = ScopeEvaluator.BuildChildrenLookup(context.AllDepartments);

        var readScope = ScopeEvaluator.EvaluateForOperation(
            ExpensesModule.Read,
            context.DepartmentId,
            context.Grants,
            context.AllDepartments,
            childrenLookup);

        var approveScope = ScopeEvaluator.EvaluateForOperation(
            ExpensesModule.Approve,
            context.DepartmentId,
            context.Grants,
            context.AllDepartments,
            childrenLookup);

        var pendingApprovalCount = 0;
        if (approveScope.HasPermission)
        {
            var approveQuery = ExpenseScope.Apply(
                db.ExpenseRequests.AsNoTracking(),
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
            var visibleQuery = ExpenseScope.Apply(
                db.ExpenseRequests.AsNoTracking(),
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
}
