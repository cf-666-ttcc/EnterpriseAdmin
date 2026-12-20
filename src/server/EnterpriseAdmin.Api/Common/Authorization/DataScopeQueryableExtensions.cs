using System.Linq.Expressions;
using System.Reflection;

namespace EnterpriseAdmin.Api.Common.Authorization;

/// <summary>
/// Unified EF Core query filter for per-operation EffectiveDataScope rules.
/// Uses display-class field access so EF Core / Npgsql parameterizes allowed department IDs
/// and consistently enforces SelfRestrictedDepartmentIds across all business modules.
/// </summary>
public static class DataScopeQueryableExtensions
{
    private static readonly MethodInfo GuidListContainsMethod =
        typeof(List<Guid>).GetMethod(nameof(List<Guid>.Contains), [typeof(Guid)])!;

    private sealed class ScopeValues(Guid currentUserId, List<Guid> deptIds, List<Guid>? selfRestrictedDeptIds)
    {
        public readonly Guid CurrentUserId = currentUserId;
        public readonly List<Guid> DeptIds = deptIds;
        public readonly List<Guid>? SelfRestrictedDeptIds = selfRestrictedDeptIds;
    }

    public static IQueryable<T> ApplyDataScope<T>(
        this IQueryable<T> query,
        Guid currentUserId,
        EffectiveDataScope scope,
        Expression<Func<T, Guid>> ownerIdSelector,
        Expression<Func<T, Guid>> departmentIdSelector)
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
        var selfRestricted = scope.SelfRestrictedDepartmentIds?.ToList();

        if (deptIds.Count == 0 && !scope.IncludeSelf)
        {
            return query.Where(_ => false);
        }

        var param = Expression.Parameter(typeof(T), "e");
        var values = Expression.Constant(new ScopeValues(currentUserId, deptIds, selfRestricted));
        var ownerBody = ReplaceParameter(ownerIdSelector, param);
        var deptBody = ReplaceParameter(departmentIdSelector, param);

        Expression? deptPredicate = deptIds.Count > 0
            ? Expression.Call(Expression.Field(values, nameof(ScopeValues.DeptIds)), GuidListContainsMethod, deptBody)
            : null;

        Expression? selfPredicate = null;
        if (scope.IncludeSelf)
        {
            var ownerMatches = Expression.Equal(ownerBody, Expression.Field(values, nameof(ScopeValues.CurrentUserId)));
            selfPredicate = selfRestricted is { Count: > 0 }
                ? Expression.AndAlso(
                    ownerMatches,
                    Expression.Call(Expression.Field(values, nameof(ScopeValues.SelfRestrictedDeptIds)), GuidListContainsMethod, deptBody))
                : ownerMatches;
        }

        var combined = CombineOr(deptPredicate, selfPredicate);
        return query.Where(Expression.Lambda<Func<T, bool>>(combined, param));
    }

    public static IQueryable<T> ApplyDataScope<T>(
        this IQueryable<T> query,
        Guid currentUserId,
        EffectiveDataScope scope,
        Expression<Func<T, Guid>> ownerIdSelector,
        Expression<Func<T, Guid?>> departmentIdSelector)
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
        var selfRestricted = scope.SelfRestrictedDepartmentIds?.ToList();

        if (deptIds.Count == 0 && !scope.IncludeSelf)
        {
            return query.Where(_ => false);
        }

        var param = Expression.Parameter(typeof(T), "e");
        var values = Expression.Constant(new ScopeValues(currentUserId, deptIds, selfRestricted));
        var ownerBody = ReplaceParameter(ownerIdSelector, param);
        var nullableDeptBody = ReplaceParameter(departmentIdSelector, param);
        var hasDept = Expression.Property(nullableDeptBody, nameof(Nullable<Guid>.HasValue));
        var deptValue = Expression.Property(nullableDeptBody, nameof(Nullable<Guid>.Value));

        Expression? deptPredicate = deptIds.Count > 0
            ? Expression.AndAlso(
                hasDept,
                Expression.Call(Expression.Field(values, nameof(ScopeValues.DeptIds)), GuidListContainsMethod, deptValue))
            : null;

        Expression? selfPredicate = null;
        if (scope.IncludeSelf)
        {
            var ownerMatches = Expression.Equal(ownerBody, Expression.Field(values, nameof(ScopeValues.CurrentUserId)));
            selfPredicate = selfRestricted is { Count: > 0 }
                ? Expression.AndAlso(
                    ownerMatches,
                    Expression.AndAlso(
                        hasDept,
                        Expression.Call(Expression.Field(values, nameof(ScopeValues.SelfRestrictedDeptIds)), GuidListContainsMethod, deptValue)))
                : ownerMatches;
        }

        var combined = CombineOr(deptPredicate, selfPredicate);
        return query.Where(Expression.Lambda<Func<T, bool>>(combined, param));
    }

    private static Expression CombineOr(Expression? left, Expression? right) => (left, right) switch
    {
        (not null, not null) => Expression.OrElse(left, right),
        (not null, null) => left,
        (null, not null) => right,
        _ => Expression.Constant(false)
    };

    private static Expression ReplaceParameter(LambdaExpression selector, ParameterExpression replacement) =>
        new ParameterReplacer(selector.Parameters[0], replacement).Visit(selector.Body);

    private sealed class ParameterReplacer(ParameterExpression source, ParameterExpression target) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) =>
            node == source ? target : base.VisitParameter(node);
    }
}
