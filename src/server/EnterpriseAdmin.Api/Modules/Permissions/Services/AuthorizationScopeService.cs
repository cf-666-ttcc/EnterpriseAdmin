using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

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
    IReadOnlyList<Guid>? RoleIds = null)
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
    void InvalidateDepartmentCache();
}

public sealed class AuthorizationScopeService : IAuthorizationScopeService
{
    private const string DepartmentTreeCacheKey = "auth:department-links:v1";
    private static readonly TimeSpan DepartmentCacheTtl = TimeSpan.FromMinutes(5);

    private readonly AppDbContext _dbContext;
    private readonly IMemoryCache? _memoryCache;

    public AuthorizationScopeService(AppDbContext dbContext, IMemoryCache? memoryCache = null)
    {
        _dbContext = dbContext;
        _memoryCache = memoryCache;
    }

    public void InvalidateDepartmentCache()
    {
        _memoryCache?.Remove(DepartmentTreeCacheKey);
    }

    public async Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct)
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
                u.IsActive
            })
            .FirstOrDefaultAsync(ct);

        if (user is null || !user.IsActive)
        {
            throw ApiException.Unauthorized("ACCOUNT_INACTIVE", "账号已停用或会话已失效");
        }

        var rolePairs = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where ur.UserId == userId
            select new { r.Id, Name = r.Name ?? string.Empty }
        ).ToListAsync(ct);

        var roleIds = rolePairs.Select(x => x.Id).ToList();
        var roleNames = rolePairs.Select(x => x.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();

        var rawGrants = roleIds.Count == 0
            ? []
            : await _dbContext.RolePermissionGrants
                .AsNoTracking()
                .Where(g => roleIds.Contains(g.RoleId))
                .ToListAsync(ct);

        var grantRules = rawGrants
            .Select(g => new GrantRule(
                g.PermissionCode,
                g.ScopeType,
                g.IncludeSubDepartments,
                ScopeEvaluator.ParseSpecificDepartmentIds(g.SpecificDepartmentIdsJson)))
            .ToList();

        var allDepartments = await GetAllDepartmentsAsync(ct);

        return new UserAuthContext(
            user.Id,
            user.UserName ?? string.Empty,
            user.DisplayName,
            user.DepartmentId,
            user.DepartmentName,
            roleNames,
            grantRules,
            allDepartments,
            user.Email,
            roleIds);
    }

    private async Task<IReadOnlyList<DepartmentLink>> GetAllDepartmentsAsync(CancellationToken ct)
    {
        if (_memoryCache is not null
            && _memoryCache.TryGetValue<IReadOnlyList<DepartmentLink>>(DepartmentTreeCacheKey, out var cached)
            && cached is not null)
        {
            return cached;
        }

        var allDepartments = await _dbContext.Departments
            .AsNoTracking()
            .Select(d => new DepartmentLink(d.Id, d.ParentId))
            .ToListAsync(ct);

        _memoryCache?.Set(DepartmentTreeCacheKey, (IReadOnlyList<DepartmentLink>)allDepartments, DepartmentCacheTtl);
        return allDepartments;
    }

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
        if (deptIds.Count > 0 && scope.IncludeSelf)
        {
            return query.Where(u => (u.DepartmentId.HasValue && deptIds.Contains(u.DepartmentId.Value)) || u.Id == currentUserId);
        }

        if (deptIds.Count > 0)
        {
            return query.Where(u => u.DepartmentId.HasValue && deptIds.Contains(u.DepartmentId.Value));
        }

        if (scope.IncludeSelf)
        {
            return query.Where(u => u.Id == currentUserId);
        }

        return query.Where(_ => false);
    }
}
