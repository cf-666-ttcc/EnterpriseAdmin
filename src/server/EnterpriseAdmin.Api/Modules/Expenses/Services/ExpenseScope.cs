using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Expenses.Services;

internal static class ExpenseScope
{
    public static IQueryable<ExpenseRequest> Query(
        AppDbContext db,
        Guid currentUserId,
        EffectiveDataScope scope,
        bool trackChanges = false) =>
        Apply(trackChanges ? db.ExpenseRequests : db.ExpenseRequests.AsNoTracking(), currentUserId, scope);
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
        EffectiveDataScope scope) =>
        query.ApplyDataScope(currentUserId, scope, e => e.ApplicantId, e => e.DepartmentIdSnapshot);
}
