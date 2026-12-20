using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Permissions.Services;

public sealed record EffectivePermissionsQuery(Guid ActorUserId, Guid TargetUserId);

public sealed class EffectivePermissionService
{
    private static readonly Dictionary<string, string> ModuleKeyByPermissionCode = BuildModuleLookup();

    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IMenuAuthorizationService _menuAuth;
    private readonly IModuleStateProvider? _moduleStates;
    private readonly TimeProvider _timeProvider;

    public EffectivePermissionService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IMenuAuthorizationService menuAuth,
        IModuleStateProvider? moduleStates = null,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _menuAuth = menuAuth;
        _moduleStates = moduleStates;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<EffectivePermissionsDto> InspectAsync(EffectivePermissionsQuery query, CancellationToken ct)
    {
        var actorUserId = query.ActorUserId;
        var targetUserId = query.TargetUserId;
        await _authScope.RequirePermissionAndScopeAsync(
            new PermissionScopeQuery(actorUserId, PermissionsModule.RolesRead), ct);
        var usersReadScope = await _authScope.RequirePermissionAndScopeAsync(
            new PermissionScopeQuery(actorUserId, OrganizationModule.UsersRead), ct);

        var targetUser = await _dbContext.Users
            .AsNoTracking()
            .Include(u => u.Department)
            .Include(u => u.Position)
            .FirstOrDefaultAsync(u => u.Id == targetUserId, ct);

        if (targetUser is null)
        {
            throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
        }

        if (actorUserId != targetUserId
            && !usersReadScope.CanAccess(actorUserId, targetUser.Id, targetUser.DepartmentId ?? Guid.Empty))
        {
            throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
        }

        var roleRows = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where ur.UserId == targetUserId
            orderby r.Name
            select r
        ).Include(r => r.PermissionGrants).ToListAsync(ct);

        var isSysAdmin = roleRows.Any(r => AuthorizationScopeService.IsSystemAdminRole(r.Name, r.NormalizedName));
        var departments = await _dbContext.Departments
            .AsNoTracking()
            .Select(d => new { d.Id, d.ParentId, d.Name })
            .ToListAsync(ct);
        var deptNameMap = departments.ToDictionary(d => d.Id, d => d.Name);
        var deptLinks = departments.Select(d => new DepartmentLink(d.Id, d.ParentId)).ToList();
        var childrenLookup = ScopeEvaluator.BuildChildrenLookup(deptLinks);

        var allGrants = new List<GrantRule>();
        var sourcesByCode = new Dictionary<string, List<EffectivePermissionSourceDto>>(StringComparer.Ordinal);

        foreach (var role in roleRows)
        {
            foreach (var grant in role.PermissionGrants.Where(g => PermissionCatalog.AllCodes.Contains(g.PermissionCode)))
            {
                var specificIds = ScopeEvaluator.ParseSpecificDepartmentIds(grant.SpecificDepartmentIdsJson);
                allGrants.Add(new GrantRule(grant.PermissionCode, grant.ScopeType, grant.IncludeSubDepartments, specificIds));

                if (!sourcesByCode.TryGetValue(grant.PermissionCode, out var list))
                {
                    list = [];
                    sourcesByCode[grant.PermissionCode] = list;
                }

                list.Add(new EffectivePermissionSourceDto(
                    role.Id,
                    role.Name ?? string.Empty,
                    grant.ScopeType.ToString(),
                    grant.IncludeSubDepartments,
                    specificIds
                        .Select(id => new EffectiveDepartmentRefDto(id, deptNameMap.GetValueOrDefault(id, id.ToString())))
                        .ToList()));
            }
        }

        if (isSysAdmin)
        {
            var sysAdminRole = roleRows.First(r => AuthorizationScopeService.IsSystemAdminRole(r.Name, r.NormalizedName));
            var companyGranted = allGrants
                .Where(g => g.ScopeType == DataScopeType.Company)
                .Select(g => g.PermissionCode)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var code in PermissionCatalog.AllCodes)
            {
                if (!companyGranted.Contains(code))
                {
                    allGrants.Add(new GrantRule(code, DataScopeType.Company, false));
                    if (!sourcesByCode.TryGetValue(code, out var list))
                    {
                        list = [];
                        sourcesByCode[code] = list;
                    }
                    list.Add(new EffectivePermissionSourceDto(
                        sysAdminRole.Id,
                        sysAdminRole.Name ?? "SystemAdmin",
                        nameof(DataScopeType.Company),
                        false,
                        []));
                }
            }
        }

        var moduleStatuses = _moduleStates is not null
            ? await _moduleStates.GetAllStatusesAsync(ct)
            : ModuleCatalog.All.ToDictionary(m => m.Key, _ => ModuleRuntimeStatus.Enabled, StringComparer.Ordinal);

        var effectiveItems = new List<EffectivePermissionItemDto>();
        foreach (var code in allGrants.Select(g => g.PermissionCode).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal))
        {
            var def = PermissionCatalog.ByCode[code];
            var effective = ScopeEvaluator.EvaluateForOperation(
                code,
                targetUser.DepartmentId,
                allGrants,
                deptLinks,
                childrenLookup);

            var moduleKey = ModuleKeyByPermissionCode.GetValueOrDefault(code, "core");
            var moduleStatus = moduleStatuses.GetValueOrDefault(moduleKey, ModuleRuntimeStatus.Enabled);
            var blocked = moduleStatus == ModuleRuntimeStatus.Disabled;

            var finalScopeType = DetermineFinalScopeType(effective, targetUser.DepartmentId);
            var resolvedDepts = effective.IsCompanyWide
                ? Array.Empty<EffectiveDepartmentRefDto>()
                : effective.AllowedDepartmentIds
                    .Select(id => new EffectiveDepartmentRefDto(id, deptNameMap.GetValueOrDefault(id, id.ToString())))
                    .OrderBy(d => d.Name, StringComparer.Ordinal)
                    .ToArray();

            effectiveItems.Add(new EffectivePermissionItemDto(
                code,
                def.DisplayName,
                moduleKey,
                moduleStatus.ToString(),
                blocked,
                finalScopeType,
                effective.IsCompanyWide,
                effective.IncludeSelf,
                resolvedDepts,
                sourcesByCode.GetValueOrDefault(code, [])));
        }

        var permCodes = effectiveItems.Select(x => x.PermissionCode).ToList();
        var nav = await _menuAuth.GetUserNavigationAsync(
            new UserNavigationQuery(roleRows.Select(role => role.Id).ToList(), permCodes), ct);

        var nowOffset = _timeProvider.GetUtcNow();
        var isLockedOut = targetUser.LockoutEnd.HasValue && targetUser.LockoutEnd.Value > nowOffset;

        return new EffectivePermissionsDto(
            new EffectiveUserInfoDto(
                targetUser.Id,
                targetUser.UserName ?? string.Empty,
                targetUser.DisplayName,
                targetUser.DepartmentId,
                targetUser.Department?.Name,
                targetUser.PositionId,
                targetUser.Position?.Name,
                targetUser.IsActive,
                isLockedOut,
                isSysAdmin),
            roleRows.Select(r => new EffectiveRoleInfoDto(r.Id, r.Name ?? string.Empty, r.IsSystemProtected)).ToList(),
            effectiveItems,
            nav.AccessibleRoutes.Count,
            nav.ButtonCodes);
    }

    private static string DetermineFinalScopeType(EffectiveDataScope scope, Guid? userDeptId)
    {
        if (scope.IsCompanyWide)
        {
            return nameof(DataScopeType.Company);
        }

        if (scope.AllowedDepartmentIds.Count == 0)
        {
            return nameof(DataScopeType.Self);
        }

        if (userDeptId.HasValue && scope.AllowedDepartmentIds.Count == 1 && scope.AllowedDepartmentIds.Contains(userDeptId.Value))
        {
            return nameof(DataScopeType.Department);
        }

        return nameof(DataScopeType.SpecificDepartments);
    }

    private static Dictionary<string, string> BuildModuleLookup()
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var module in ModuleCatalog.All)
        {
            foreach (var p in module.Permissions)
            {
                map[p.Code] = module.Key;
            }
        }
        return map;
    }
}
