using System.ComponentModel;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Permissions.Services;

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
        Grants.Select(g => g.PermissionCode).Distinct(StringComparer.Ordinal).OrderBy(x => x).ToList();
}

public interface IAuthorizationScopeService
{
    Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct);
    Task<EffectiveDataScope> RequirePermissionAndScopeAsync(Guid userId, string permissionCode, CancellationToken ct);
    Task<(UserAuthContext Context, EffectiveDataScope Scope)> RequirePermissionWithContextAsync(Guid userId, string permissionCode, CancellationToken ct);
    Task<UserAuthContext> RequireAnyPermissionWithContextAsync(Guid userId, IReadOnlyCollection<string> permissionCodes, CancellationToken ct);
    IQueryable<ApplicationUser> ApplyUserScope(IQueryable<ApplicationUser> query, Guid currentUserId, EffectiveDataScope scope);
    Task<IReadOnlyList<Guid>> FindAuthorizedUsersAsync(string permissionCode, Guid ownerId, Guid departmentId,
        IReadOnlyList<DepartmentLink> departments, CancellationToken ct);
}

public sealed class AuthorizationScopeService : IAuthorizationScopeService
{
    private readonly AppDbContext _dbContext;
    private readonly AuthCache? _cache;
    private (long Generation, string[] Tags, UserAuthContext User)? _current;

    public AuthorizationScopeService(AppDbContext dbContext, AuthCache? cache = null)
    {
        _dbContext = dbContext;
        _cache = cache;
    }

    public async Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct) =>
        await FindUserAsync(userId, ct) ?? throw ApiException.Unauthorized("ACCOUNT_INACTIVE", "账号已停用或会话已失效");

    internal async Task<UserAuthContext?> FindUserAsync(Guid userId, CancellationToken ct)
    {
        var cache = _dbContext.Database.CurrentTransaction is null ? _cache : null;
        if (cache is not null && _current is { } current && current.User.UserId == userId
            && (current.Generation == cache.Generation || cache.Version(current.Tags) <= current.Generation))
            return current.User;

        // Membership belongs to the user. Role names and grants are shared by members of the same roles.
        var userTag = AuthCache.User(userId);
        string[] profileTags = [userTag, AuthCache.Departments];
        while (true)
        {
            var generation = cache?.Generation;
            var profile = cache is null ? await LoadProfileAsync(userId, ct)
                : await cache.ReadAsync(userTag, profileTags, token => LoadProfileAsync(userId, token), ct, AuthCache.UsersRegionKey);
            if (profile is null) return null;

            var roleIds = profile.RoleIds!;
            var roleTags = roleIds.Select(AuthCache.Role).ToArray();
            var access = cache is null ? await LoadAccessAsync(roleIds, ct)
                : await cache.ReadAsync($"grants:{string.Join(',', roleIds)}", roleTags, token => LoadAccessAsync(roleIds, token), ct, AuthCache.RolesRegionKey);
            var tree = cache is null ? await LoadDepartmentTreeAsync(ct)
                : await cache.ReadAsync("departments", [AuthCache.Departments], LoadDepartmentTreeAsync, ct, AuthCache.DepartmentsRegionKey);
            var user = profile with { Roles = access.Names, Grants = access.Grants, AllDepartments = tree.Links };
            if (cache is null) return user;

            // Compose a consistent view even if membership, grants or hierarchy changed during these reads.
            string[] tags = [.. profileTags, .. roleTags];
            if (generation != cache.Generation && cache.Version(tags) > generation) continue;
            _current = (generation!.Value, tags, user);
            return user;
        }
    }

    private async Task<UserAuthContext?> LoadProfileAsync(Guid userId, CancellationToken ct)
    {
        var user = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                u.Id,
                u.UserName,
                u.DisplayName,
                u.Email,
                u.DepartmentId,
                DepartmentName = u.Department != null ? u.Department.Name : null,
                u.SecurityStamp,
                u.AvatarFileId,
                u.IsActive,
                u.MustChangePassword
            })
            .FirstOrDefaultAsync(ct);

        if (user is null || !user.IsActive)
        {
            return null;
        }

        var roleIds = await _dbContext.UserRoles.Where(ur => ur.UserId == userId)
            .Select(ur => ur.RoleId).OrderBy(id => id).ToListAsync(ct);

        return new UserAuthContext(
            user.Id,
            user.UserName ?? string.Empty,
            user.DisplayName,
            user.DepartmentId,
            user.DepartmentName,
            [],
            [],
            [],
            user.Email,
            roleIds,
            user.SecurityStamp,
            user.AvatarFileId,
            user.MustChangePassword);
    }

    // HybridCache can share this read-only snapshot by reference across all users.
    [ImmutableObject(true)]
    private sealed record DepartmentTree(IReadOnlyList<DepartmentLink> Links);

    private async Task<DepartmentTree> LoadDepartmentTreeAsync(CancellationToken ct)
    {
        var links = await _dbContext.Departments.AsNoTracking()
            .Select(d => new DepartmentLink(d.Id, d.ParentId)).ToListAsync(ct);
        return new DepartmentTree(links.AsReadOnly());
    }

    internal async Task<IReadOnlyList<DepartmentLink>> GetDepartmentTreeSnapshotAsync(CancellationToken ct)
    {
        var tree = _cache is null || _dbContext.Database.CurrentTransaction is not null
            ? await LoadDepartmentTreeAsync(ct)
            : await _cache.ReadAsync("departments", [AuthCache.Departments], LoadDepartmentTreeAsync, ct, AuthCache.DepartmentsRegionKey);
        return tree.Links;
    }

    private sealed record RoleAccess(List<string> Names, List<GrantRule> Grants);

    private async Task<RoleAccess> LoadAccessAsync(IReadOnlyList<Guid> roleIds, CancellationToken ct)
    {
        if (roleIds.Count == 0) return new([], []);
        var roles = await _dbContext.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id))
            .Select(r => new { r.Name, r.NormalizedName, r.PermissionGrants }).ToListAsync(ct);
        var names = roles.Select(r => r.Name).OfType<string>().Where(n => n.Length > 0).Distinct().ToList();
        var grants = roles.SelectMany(r => r.PermissionGrants)
            .Where(g => PermissionCatalog.AllCodes.Contains(g.PermissionCode))
            .Select(g => new GrantRule(g.PermissionCode, g.ScopeType, g.IncludeSubDepartments,
                ScopeEvaluator.ParseSpecificDepartmentIds(g.SpecificDepartmentIdsJson))).ToList();
        if (roles.Any(r => IsSystemAdminRole(r.Name, r.NormalizedName)))
        {
            var companyGranted = grants
                .Where(g => g.ScopeType == DataScopeType.Company)
                .Select(g => g.PermissionCode)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var code in PermissionCatalog.AllCodes)
            {
                if (!companyGranted.Contains(code))
                {
                    grants.Add(new GrantRule(code, DataScopeType.Company, false));
                }
            }
        }
        return new(names, grants);
    }

    internal static bool IsSystemAdminRole(string? name, string? normalizedName) =>
        string.Equals(normalizedName, Data.ProductionAdminBootstrap.SystemAdminNormalizedRoleName, StringComparison.Ordinal)
        || string.Equals(name, Data.ProductionAdminBootstrap.SystemAdminRoleName, StringComparison.OrdinalIgnoreCase);

    public async Task<EffectiveDataScope> RequirePermissionAndScopeAsync(
        Guid userId,
        string permissionCode,
        CancellationToken ct)
    {
        var (_, scope) = await RequirePermissionWithContextAsync(userId, permissionCode, ct);
        return scope;
    }

    public async Task<(UserAuthContext Context, EffectiveDataScope Scope)> RequirePermissionWithContextAsync(
        Guid userId,
        string permissionCode,
        CancellationToken ct)
    {
        var context = await GetCurrentUserContextAsync(userId, ct);
        var scope = ScopeEvaluator.EvaluateForOperation(
            permissionCode,
            context.DepartmentId,
            context.Grants,
            context.AllDepartments);

        if (!scope.HasPermission)
        {
            throw ApiException.Forbidden("PERMISSION_DENIED", $"缺少操作权限：{permissionCode}");
        }

        return (context, scope);
    }

    public async Task<UserAuthContext> RequireAnyPermissionWithContextAsync(
        Guid userId,
        IReadOnlyCollection<string> permissionCodes,
        CancellationToken ct)
    {
        var context = await GetCurrentUserContextAsync(userId, ct);
        var held = new HashSet<string>(context.PermissionCodes, StringComparer.Ordinal);
        if (!permissionCodes.Any(held.Contains))
        {
            throw ApiException.Forbidden("PERMISSION_DENIED", $"缺少操作权限：{string.Join(" 或 ", permissionCodes)}");
        }

        return context;
    }

    public async Task<IReadOnlyList<Guid>> FindAuthorizedUsersAsync(
        string permissionCode, Guid ownerId, Guid departmentId, IReadOnlyList<DepartmentLink> departments, CancellationToken ct)
    {
        var candidates = await (
            from grant in _dbContext.RolePermissionGrants.AsNoTracking()
            join membership in _dbContext.UserRoles on grant.RoleId equals membership.RoleId
            join user in _dbContext.Users on membership.UserId equals user.Id
            where grant.PermissionCode == permissionCode && user.IsActive
            select new { user.Id, user.DepartmentId, grant.ScopeType, grant.IncludeSubDepartments, grant.SpecificDepartmentIdsJson }
        ).ToListAsync(ct);

        var children = ScopeEvaluator.BuildChildrenLookup(departments);
        var authorized = new List<Guid>();
        foreach (var user in candidates.GroupBy(x => new { x.Id, x.DepartmentId }))
        {
            var grants = user.Select(g => new GrantRule(permissionCode, g.ScopeType, g.IncludeSubDepartments,
                ScopeEvaluator.ParseSpecificDepartmentIds(g.SpecificDepartmentIdsJson))).ToList();
            var scope = ScopeEvaluator.EvaluateForOperation(permissionCode, user.Key.DepartmentId, grants, departments, children);
            if (scope.CanAccess(user.Key.Id, ownerId, departmentId))
            {
                authorized.Add(user.Key.Id);
            }
        }
        return authorized;
    }

    public IQueryable<ApplicationUser> ApplyUserScope(
        IQueryable<ApplicationUser> query,
        Guid currentUserId,
        EffectiveDataScope scope) =>
        query.ApplyDataScope(currentUserId, scope, u => u.Id, u => u.DepartmentId);
}
