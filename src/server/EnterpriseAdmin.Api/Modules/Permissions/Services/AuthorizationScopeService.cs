using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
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
    IReadOnlyList<DepartmentLink> AllDepartments)
{
    public IReadOnlyList<string> PermissionCodes =>
        Grants.Select(g => g.PermissionCode).Distinct(StringComparer.Ordinal).OrderBy(x => x).ToList();
}

public interface IAuthorizationScopeService
{
    Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct);
    Task<EffectiveDataScope> RequirePermissionAndScopeAsync(Guid userId, string permissionCode, CancellationToken ct);
    IQueryable<ExpenseRequest> ApplyExpenseScope(IQueryable<ExpenseRequest> query, Guid currentUserId, EffectiveDataScope scope);
}

public sealed class AuthorizationScopeService : IAuthorizationScopeService
{
    private readonly AppDbContext _dbContext;

    public AuthorizationScopeService(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct)
    {
        var user = await _dbContext.Users
            .AsNoTracking()
            .Include(u => u.Department)
            .FirstOrDefaultAsync(u => u.Id == userId, ct);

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

        var allDepartments = await _dbContext.Departments
            .AsNoTracking()
            .Select(d => new DepartmentLink(d.Id, d.ParentId))
            .ToListAsync(ct);

        return new UserAuthContext(
            user.Id,
            user.UserName ?? string.Empty,
            user.DisplayName,
            user.DepartmentId,
            user.Department?.Name,
            roleNames,
            grantRules,
            allDepartments);
    }

    public async Task<EffectiveDataScope> RequirePermissionAndScopeAsync(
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

        return scope;
    }

    public IQueryable<ExpenseRequest> ApplyExpenseScope(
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
        if (deptIds.Count > 0 && scope.IncludeSelf)
        {
            return query.Where(e => deptIds.Contains(e.DepartmentIdSnapshot) || e.ApplicantId == currentUserId);
        }

        if (deptIds.Count > 0)
        {
            return query.Where(e => deptIds.Contains(e.DepartmentIdSnapshot));
        }

        if (scope.IncludeSelf)
        {
            return query.Where(e => e.ApplicantId == currentUserId);
        }

        return query.Where(_ => false);
    }
}
