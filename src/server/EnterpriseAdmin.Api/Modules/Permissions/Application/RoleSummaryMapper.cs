using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;

namespace EnterpriseAdmin.Api.Modules.Permissions.Application;

public static class RoleSummaryMapper
{
    public static RoleSummaryDto Map(ApplicationRole role, int memberCount = 0) => new(
        role.Id,
        role.Name ?? string.Empty,
        role.Description,
        role.IsSystemProtected,
        role.RowVersion.ToString(),
        role.PermissionGrants
            .Where(grant => PermissionCatalog.AllCodes.Contains(grant.PermissionCode))
            .OrderBy(grant => grant.PermissionCode)
            .Select(grant => new RoleGrantDto(
                grant.PermissionCode,
                grant.ScopeType.ToString(),
                grant.IncludeSubDepartments,
                ScopeEvaluator.ParseSpecificDepartmentIds(grant.SpecificDepartmentIdsJson)))
            .ToList(),
        role.RoleMenus
            .Select(roleMenu => roleMenu.MenuItemId)
            .Distinct()
            .OrderBy(id => id)
            .ToList(),
        memberCount);
}
