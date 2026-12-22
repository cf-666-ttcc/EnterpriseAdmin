using System.Linq.Expressions;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain;

namespace EnterpriseAdmin.Api.Modules.Logging.Collectors;

/// <summary>
/// Decorator over IAuthorizationScopeService that automatically records every permission condition
/// and data-scope evaluation (Allow / Deny) into PolicyHitLog without modifying Permissions internals.
/// </summary>
public sealed class LoggingAuthorizationScopeDecorator(
    IAuthorizationScopeService inner,
    ILogPublisher publisher,
    IHttpContextAccessor httpContextAccessor) : IAuthorizationScopeService
{
    public Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct) =>
        inner.GetCurrentUserContextAsync(userId, ct);

    public async Task<EffectiveDataScope> RequirePermissionAndScopeAsync(
        PermissionScopeQuery query, CancellationToken ct)
    {
        var (_, scope) = await RequirePermissionWithContextAsync(query, ct);
        return scope;
    }

    public async Task<(UserAuthContext Context, EffectiveDataScope Scope)> RequirePermissionWithContextAsync(
        PermissionScopeQuery query, CancellationToken ct)
    {
        var http = httpContextAccessor.HttpContext;
        try
        {
            var result = await inner.RequirePermissionWithContextAsync(query, ct);
            var scopeLabel = DescribeScope(result.Scope);
            publisher.Publish(new PolicyHitLogEvent
            {
                PolicyType = PolicyHitTypes.DataScope,
                PolicyName = query.PermissionCode,
                RequiredPermissions = query.PermissionCode,
                MatchedPermission = query.PermissionCode,
                DataScopeType = scopeLabel,
                AllowedDepartmentCount = result.Scope.AllowedDepartmentIds.Count,
                IncludeSelf = result.Scope.IncludeSelf,
                Decision = PolicyDecisions.Allow,
                HttpMethod = http?.Request.Method,
                RequestPath = http?.Request.Path.Value,
                ActorId = result.Context.UserId,
                ActorName = result.Context.DisplayName
            });
            return result;
        }
        catch (ApiException ex)
        {
            publisher.Publish(new PolicyHitLogEvent
            {
                PolicyType = PolicyHitTypes.Permission,
                PolicyName = query.PermissionCode,
                RequiredPermissions = query.PermissionCode,
                Decision = PolicyDecisions.Deny,
                DenyReasonCode = ex.Code,
                HttpMethod = http?.Request.Method,
                RequestPath = http?.Request.Path.Value,
                ActorId = query.UserId
            });
            throw;
        }
    }

    private static string DescribeScope(EffectiveDataScope scope)
    {
        if (scope.IsCompanyWide) return DataScopeType.Company.ToString();
        if (scope.AllowedDepartmentIds.Count > 1) return DataScopeType.SpecificDepartments.ToString();
        if (scope.AllowedDepartmentIds.Count == 1) return DataScopeType.Department.ToString();
        return DataScopeType.Self.ToString();
    }

    public async Task<UserAuthContext> RequireAnyPermissionWithContextAsync(
        AnyPermissionQuery query, CancellationToken ct)
    {
        var http = httpContextAccessor.HttpContext;
        var required = string.Join(",", query.PermissionCodes);
        try
        {
            var ctx = await inner.RequireAnyPermissionWithContextAsync(query, ct);
            var matched = query.PermissionCodes.FirstOrDefault(code =>
                ctx.PermissionCodes.Contains(code, StringComparer.Ordinal));
            publisher.Publish(new PolicyHitLogEvent
            {
                PolicyType = PolicyHitTypes.Permission,
                PolicyName = $"AnyOf({required})",
                RequiredPermissions = required,
                MatchedPermission = matched,
                Decision = PolicyDecisions.Allow,
                HttpMethod = http?.Request.Method,
                RequestPath = http?.Request.Path.Value,
                ActorId = ctx.UserId,
                ActorName = ctx.DisplayName
            });
            return ctx;
        }
        catch (ApiException ex)
        {
            publisher.Publish(new PolicyHitLogEvent
            {
                PolicyType = PolicyHitTypes.Permission,
                PolicyName = $"AnyOf({required})",
                RequiredPermissions = required,
                Decision = PolicyDecisions.Deny,
                DenyReasonCode = ex.Code,
                HttpMethod = http?.Request.Method,
                RequestPath = http?.Request.Path.Value,
                ActorId = query.UserId
            });
            throw;
        }
    }

    public async Task EnsureCanDelegateRolesAsync(
        UserAuthContext actor, IReadOnlyCollection<string> targetRoleNames, CancellationToken ct)
    {
        var http = httpContextAccessor.HttpContext;
        var target = string.Join(",", targetRoleNames);
        try
        {
            await inner.EnsureCanDelegateRolesAsync(actor, targetRoleNames, ct);
            publisher.Publish(new PolicyHitLogEvent
            {
                PolicyType = PolicyHitTypes.Permission,
                PolicyName = "RoleDelegationGuard",
                RequiredPermissions = target,
                Decision = PolicyDecisions.Allow,
                HttpMethod = http?.Request.Method,
                RequestPath = http?.Request.Path.Value,
                ActorId = actor.UserId,
                ActorName = actor.DisplayName
            });
        }
        catch (ApiException ex)
        {
            publisher.Publish(new PolicyHitLogEvent
            {
                PolicyType = PolicyHitTypes.Permission,
                PolicyName = "RoleDelegationGuard",
                RequiredPermissions = target,
                Decision = PolicyDecisions.Deny,
                DenyReasonCode = ex.Code,
                HttpMethod = http?.Request.Method,
                RequestPath = http?.Request.Path.Value,
                ActorId = actor.UserId,
                ActorName = actor.DisplayName
            });
            throw;
        }
    }

    public Task<IReadOnlyList<Guid>> FindAuthorizedUsersAsync(AuthorizedUsersQuery query, CancellationToken ct) =>
        inner.FindAuthorizedUsersAsync(query, ct);

    public IQueryable<T> ApplyUserScope<T>(
        IQueryable<T> query,
        Guid currentUserId,
        EffectiveDataScope scope,
        Expression<Func<T, Guid>> userIdSelector,
        Expression<Func<T, Guid?>> departmentIdSelector) =>
        inner.ApplyUserScope(query, currentUserId, scope, userIdSelector, departmentIdSelector);
}
