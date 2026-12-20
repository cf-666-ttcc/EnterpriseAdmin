using System.Linq.Expressions;

namespace EnterpriseAdmin.Api.Common.Authorization;

public sealed record PermissionDefinition(
    string Code,
    string Resource,
    string Operation,
    string DisplayName,
    bool SupportsDataScope);

public enum DataScopeType
{
    Self = 0,
    Department = 1,
    SpecificDepartments = 2,
    Company = 3
}

public sealed record DepartmentLink(Guid Id, Guid? ParentId);

public sealed record GrantRule(
    string PermissionCode,
    DataScopeType ScopeType,
    bool IncludeSubDepartments,
    IReadOnlyCollection<Guid>? SpecificDepartmentIds = null);

public sealed record ExportScopeSnapshot(
    bool IsCompanyWide,
    bool IncludeSelf,
    IReadOnlyCollection<Guid> AllowedDepartmentIds,
    IReadOnlyCollection<Guid>? SelfRestrictedDepartmentIds = null);

/// <summary>Effective access for one operation, including restrictions on self-owned records.</summary>
public sealed record EffectiveDataScope(
    bool HasPermission,
    bool IsCompanyWide,
    bool IncludeSelf,
    IReadOnlySet<Guid> AllowedDepartmentIds,
    IReadOnlySet<Guid>? SelfRestrictedDepartmentIds = null)
{
    public static readonly EffectiveDataScope Denied = new(false, false, false, new HashSet<Guid>());

    public ExportScopeSnapshot ToSnapshot() => new(
        IsCompanyWide,
        IncludeSelf,
        AllowedDepartmentIds.OrderBy(id => id).ToList(),
        SelfRestrictedDepartmentIds?.OrderBy(id => id).ToList());

    public bool Covers(ExportScopeSnapshot exportedScope, Guid? currentUserDepartmentId)
    {
        if (!HasPermission) return false;
        if (IsCompanyWide) return true;
        if (exportedScope.IsCompanyWide) return false;
        if (!exportedScope.AllowedDepartmentIds.All(AllowedDepartmentIds.Contains)) return false;

        if (!exportedScope.IncludeSelf) return true;
        if (exportedScope.SelfRestrictedDepartmentIds is { Count: > 0 } exportedSelfDepts)
        {
            return exportedSelfDepts.All(departmentId =>
                AllowedDepartmentIds.Contains(departmentId)
                || (IncludeSelf && (SelfRestrictedDepartmentIds is null || SelfRestrictedDepartmentIds.Contains(departmentId))));
        }

        return IncludeSelf && SelfRestrictedDepartmentIds is null;
    }

    public bool CanAccess(Guid currentUserId, Guid ownerUserId, Guid departmentIdSnapshot)
    {
        if (!HasPermission) return false;
        if (IsCompanyWide) return true;
        if (AllowedDepartmentIds.Contains(departmentIdSnapshot)) return true;
        return IncludeSelf && ownerUserId == currentUserId
            && (SelfRestrictedDepartmentIds is null || SelfRestrictedDepartmentIds.Contains(departmentIdSnapshot));
    }
}

public sealed record UserAuthContext(
    Guid UserId,
    string UserName,
    string DisplayName,
    Guid? DepartmentId,
    string? DepartmentName,
    IReadOnlyList<string> Roles,
    IReadOnlyList<GrantRule> Grants,
    IReadOnlyList<DepartmentLink> AllDepartments,
    string? Email = null,
    IReadOnlyList<Guid>? RoleIds = null,
    string? SecurityStamp = null,
    Guid? AvatarFileId = null,
    bool MustChangePassword = false)
{
    public IReadOnlyList<string> PermissionCodes =>
        Grants.Select(grant => grant.PermissionCode).Distinct(StringComparer.Ordinal).OrderBy(code => code).ToList();
}

public sealed record PermissionScopeQuery(Guid UserId, string PermissionCode);

public sealed record AnyPermissionQuery(Guid UserId, IReadOnlyCollection<string> PermissionCodes);

public sealed record AuthorizedUsersQuery(
    string PermissionCode,
    Guid OwnerId,
    Guid DepartmentId,
    IReadOnlyList<DepartmentLink> Departments);

public interface IAuthorizationScopeService
{
    Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct);
    Task<EffectiveDataScope> RequirePermissionAndScopeAsync(PermissionScopeQuery query, CancellationToken ct);
    Task<(UserAuthContext Context, EffectiveDataScope Scope)> RequirePermissionWithContextAsync(PermissionScopeQuery query, CancellationToken ct);
    Task<UserAuthContext> RequireAnyPermissionWithContextAsync(AnyPermissionQuery query, CancellationToken ct);
    Task EnsureCanDelegateRolesAsync(UserAuthContext actor, IReadOnlyCollection<string> targetRoleNames, CancellationToken ct);
    IQueryable<T> ApplyUserScope<T>(
        IQueryable<T> query,
        Guid currentUserId,
        EffectiveDataScope scope,
        Expression<Func<T, Guid>> userIdSelector,
        Expression<Func<T, Guid?>> departmentIdSelector);
    Task<IReadOnlyList<Guid>> FindAuthorizedUsersAsync(AuthorizedUsersQuery query, CancellationToken ct);
}
