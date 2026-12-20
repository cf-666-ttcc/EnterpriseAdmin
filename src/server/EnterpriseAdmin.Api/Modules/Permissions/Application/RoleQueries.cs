using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Services;

namespace EnterpriseAdmin.Api.Modules.Permissions.Application;

public sealed class RoleQueries(IRoleReader reader, IAuthorizationScopeService authScope)
{
    public async Task<IReadOnlyList<RoleSummaryDto>> ListAsync(Guid userId, CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(
            new PermissionScopeQuery(userId, PermissionsModule.RolesRead), ct);
        return await reader.ListAsync(ct);
    }

    public async Task<RoleSummaryDto> GetByIdAsync(Guid userId, Guid roleId, CancellationToken ct)
    {
        await authScope.RequirePermissionAndScopeAsync(
            new PermissionScopeQuery(userId, PermissionsModule.RolesRead), ct);
        return await reader.GetByIdAsync(roleId, ct)
            ?? throw ApiException.NotFound("ROLE_NOT_FOUND", "角色不存在");
    }
}
