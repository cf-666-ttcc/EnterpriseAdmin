using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Domain;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Permissions.Services;

public sealed class RoleGrantService(
    AppDbContext dbContext,
    IAuthorizationScopeService authScope,
    IAuditWriter auditWriter,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    public async Task<RoleSummaryDto> UpdateAsync(
        Guid userId, Guid id, UpdateRoleGrantsRequest request, string traceId, CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(userId, PermissionsModule.RolesManage, ct);

        var role = await dbContext.Roles
            .AsSplitQuery()
            .Include(r => r.PermissionGrants)
            .Include(r => r.RoleMenus).ThenInclude(rm => rm.MenuItem)
            .FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw ApiException.NotFound("ROLE_NOT_FOUND", "角色不存在");

        if (role.IsSystemProtected)
        {
            throw ApiException.Forbidden("SYSTEM_ROLE_PROTECTED", "受保护的系统角色不可修改权限配置");
        }

        if (!string.IsNullOrWhiteSpace(role.Name)
            && actor.Roles.Contains(role.Name, StringComparer.OrdinalIgnoreCase))
        {
            throw ApiException.Forbidden("SELF_ROLE_MODIFICATION_FORBIDDEN", "禁止修改当前登录账号所持有角色的权限配置");
        }

        if (!Guid.TryParse(request.RowVersion, out var expectedVersion) || expectedVersion != role.RowVersion)
        {
            throw ApiException.Conflict("ROLE_VERSION_CONFLICT", "角色权限已变更，请刷新后重试");
        }

        ValidateGrantInputs(request.Grants);

        var specificDeptIds = request.Grants
            .Where(g => g.SpecificDepartmentIds is { Count: > 0 })
            .SelectMany(g => g.SpecificDepartmentIds!)
            .Distinct()
            .ToList();

        if (specificDeptIds.Count > 0)
        {
            var existingCount = await dbContext.Departments
                .AsNoTracking()
                .CountAsync(d => specificDeptIds.Contains(d.Id), ct);
            if (existingCount != specificDeptIds.Count)
            {
                throw ApiException.BadRequest("DEPARTMENT_NOT_FOUND", "指定的部门范围内包含不存在的部门");
            }
        }

        List<Guid>? distinctMenuIds = null;
        if (request.MenuIds is not null)
        {
            distinctMenuIds = request.MenuIds.Distinct().ToList();
            if (distinctMenuIds.Count > 0)
            {
                var existingMenuCount = await dbContext.MenuItems
                    .AsNoTracking()
                    .CountAsync(m => distinctMenuIds.Contains(m.Id), ct);
                if (existingMenuCount != distinctMenuIds.Count)
                {
                    throw ApiException.BadRequest("MENU_NOT_FOUND", "授权配置中包含不存在的菜单或按钮节点");
                }
            }
        }

        // Set-diff RolePermissionGrants (avoids unique-index ordering issues and EF Core non-default Guid key tracking bugs)
        var existingGrantsByCode = role.PermissionGrants.ToDictionary(g => g.PermissionCode, StringComparer.Ordinal);
        var incomingGrantCodes = request.Grants.Select(g => g.PermissionCode).ToHashSet(StringComparer.Ordinal);

        // A different edition may still own grants and bindings absent from this editor.
        var grantsToRemove = role.PermissionGrants
            .Where(g => PermissionCatalog.AllCodes.Contains(g.PermissionCode) && !incomingGrantCodes.Contains(g.PermissionCode))
            .ToList();
        if (grantsToRemove.Count > 0)
        {
            dbContext.RolePermissionGrants.RemoveRange(grantsToRemove);
        }

        foreach (var grant in request.Grants)
        {
            var scopeType = Enum.Parse<DataScopeType>(grant.ScopeType, ignoreCase: true);
            var specificJson = grant.SpecificDepartmentIds is { Count: > 0 }
                ? JsonSerializer.Serialize(grant.SpecificDepartmentIds)
                : null;

            if (existingGrantsByCode.TryGetValue(grant.PermissionCode, out var existing))
            {
                existing.ScopeType = scopeType;
                existing.IncludeSubDepartments = grant.IncludeSubDepartments;
                existing.SpecificDepartmentIdsJson = specificJson;
            }
            else
            {
                dbContext.RolePermissionGrants.Add(new RolePermissionGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = role.Id,
                    PermissionCode = grant.PermissionCode,
                    ScopeType = scopeType,
                    IncludeSubDepartments = grant.IncludeSubDepartments,
                    SpecificDepartmentIdsJson = specificJson
                });
            }
        }

        if (distinctMenuIds is not null)
        {
            var incomingMenuIdSet = distinctMenuIds.ToHashSet();
            var menusToRemove = role.RoleMenus
                .Where(rm => MenuTreeBuilder.IsAvailable(rm.MenuItem) && !incomingMenuIdSet.Contains(rm.MenuItemId))
                .ToList();
            if (menusToRemove.Count > 0)
            {
                dbContext.RoleMenus.RemoveRange(menusToRemove);
            }

            var existingMenuIdSet = role.RoleMenus.Select(rm => rm.MenuItemId).ToHashSet();
            foreach (var menuId in distinctMenuIds)
            {
                if (!existingMenuIdSet.Contains(menuId))
                {
                    dbContext.RoleMenus.Add(new RoleMenu
                    {
                        Id = Guid.CreateVersion7(),
                        RoleId = role.Id,
                        MenuItemId = menuId
                    });
                }
            }
        }

        role.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        role.RowVersion = Guid.NewGuid();
        auditWriter.Stage(userId, actor.DisplayName, "roles.update_grants", "Role", role.Id.ToString(), "Success", traceId,
            new Dictionary<string, object?>
            {
                ["roleName"] = role.Name,
                ["grantCount"] = request.Grants.Count,
                ["menuCount"] = distinctMenuIds?.Count ?? role.RoleMenus.Count
            });
        await dbContext.SaveChangesAsync(ct);

        var memberCount = await dbContext.UserRoles.AsNoTracking().CountAsync(ur => ur.RoleId == role.Id, ct);
        return MapRole(role, memberCount);
    }

    public static void ValidateGrantInputs(IReadOnlyList<RoleGrantInput> grants)
    {
        var seenCodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var grant in grants)
        {
            if (!PermissionCatalog.ByCode.TryGetValue(grant.PermissionCode, out var definition))
            {
                throw ApiException.BadRequest("INVALID_PERMISSION_CODE", $"未注册的权限码：{grant.PermissionCode}");
            }

            if (!seenCodes.Add(grant.PermissionCode))
            {
                throw ApiException.BadRequest("DUPLICATE_PERMISSION_CODE", $"权限码重复：{grant.PermissionCode}");
            }

            if (!Enum.TryParse<DataScopeType>(grant.ScopeType, ignoreCase: true, out var scopeType)
                || !Enum.IsDefined(scopeType))
            {
                throw ApiException.BadRequest("INVALID_DATA_SCOPE", $"无效的数据范围类型：{grant.ScopeType}");
            }

            if (!definition.SupportsDataScope && scopeType != DataScopeType.Company)
            {
                throw ApiException.BadRequest("INVALID_DATA_SCOPE", $"权限 {grant.PermissionCode} 不支持细粒度数据范围，仅允许 Company");
            }

            if (scopeType == DataScopeType.SpecificDepartments
                && (grant.SpecificDepartmentIds is null || grant.SpecificDepartmentIds.Count == 0))
            {
                throw ApiException.BadRequest("SPECIFIC_DEPARTMENTS_REQUIRED", $"权限 {grant.PermissionCode} 选择指定部门范围时必须至少指定一个部门");
            }
        }
    }

    internal static RoleSummaryDto MapRole(ApplicationRole r, int memberCount = 0) => new(
        r.Id,
        r.Name ?? string.Empty,
        r.Description,
        r.IsSystemProtected,
        r.RowVersion.ToString(),
        r.PermissionGrants
            .Where(g => PermissionCatalog.AllCodes.Contains(g.PermissionCode))
            .OrderBy(g => g.PermissionCode)
            .Select(g => new RoleGrantDto(
                g.PermissionCode,
                g.ScopeType.ToString(),
                g.IncludeSubDepartments,
                ScopeEvaluator.ParseSpecificDepartmentIds(g.SpecificDepartmentIdsJson)))
            .ToList(),
        r.RoleMenus
            .Select(rm => rm.MenuItemId)
            .Distinct()
            .OrderBy(id => id)
            .ToList(),
        memberCount);
}
