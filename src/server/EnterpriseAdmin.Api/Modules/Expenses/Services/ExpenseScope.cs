using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;

namespace EnterpriseAdmin.Api.Modules.Expenses.Services;

internal static class ExpenseScope
{
    public static async Task<(UserAuthContext Context, EffectiveDataScope Scope)> EvaluateExpenseExportScopeAsync(
        this IAuthorizationScopeService authorization,
        Guid userId,
        CancellationToken ct)
    {
        var context = await authorization.GetCurrentUserContextAsync(userId, ct);
        var childrenLookup = ScopeEvaluator.BuildChildrenLookup(context.AllDepartments);
        var readScope = ScopeEvaluator.EvaluateForOperation(
            ExpensesModule.Read,
            context.DepartmentId,
            context.Grants,
            context.AllDepartments,
            childrenLookup);
        var exportScope = ScopeEvaluator.EvaluateForOperation(
            ExpensesModule.Export,
            context.DepartmentId,
            context.Grants,
            context.AllDepartments,
            childrenLookup);

        var effective = ScopeEvaluator.Intersect(readScope, exportScope, context.DepartmentId);
        return (context, effective);
    }

    public static IQueryable<ExpenseRequest> Apply(
        IQueryable<ExpenseRequest> query,
        Guid currentUserId,
        EffectiveDataScope scope)
    {
        if (!scope.HasPermission)
        {
            return query.Where(_ => false);
        }

        if (scope.IsCompanyWide)
        {
            return query;
        }

        var deptIds = scope.AllowedDepartmentIds.ToList();
        var selfRestrictedDeptIds = scope.SelfRestrictedDepartmentIds?.ToList();

        if (deptIds.Count > 0 && scope.IncludeSelf)
        {
            if (selfRestrictedDeptIds is { Count: > 0 })
            {
                return query.Where(e =>
                    deptIds.Contains(e.DepartmentIdSnapshot)
                    || (e.ApplicantId == currentUserId && selfRestrictedDeptIds.Contains(e.DepartmentIdSnapshot)));
            }

            return query.Where(e => deptIds.Contains(e.DepartmentIdSnapshot) || e.ApplicantId == currentUserId);
        }

        if (deptIds.Count > 0)
        {
            return query.Where(e => deptIds.Contains(e.DepartmentIdSnapshot));
        }

        if (scope.IncludeSelf)
        {
            if (selfRestrictedDeptIds is { Count: > 0 })
            {
                return query.Where(e => e.ApplicantId == currentUserId && selfRestrictedDeptIds.Contains(e.DepartmentIdSnapshot));
            }

            return query.Where(e => e.ApplicantId == currentUserId);
        }

        return query.Where(_ => false);
    }
}
