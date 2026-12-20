using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Permissions.Application;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Permissions.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
[Authorize]
[ModuleOwner("permissions")]
public sealed class PermissionsController(
    RoleQueries queries,
    RoleAdminService roles,
    RoleGrantService grants,
    RoleManagementService roleManagement,
    EffectivePermissionService effectivePermissions) : ControllerBase
{
    [HttpGet("permissions/catalog")]
    [RequirePermission(PermissionsModule.RolesRead, PermissionsModule.MenusRead)]
    public ActionResult<IReadOnlyList<PermissionDefinition>> GetCatalog() => Ok(PermissionCatalog.All);

    [HttpGet("roles")]
    [RequirePermission(PermissionsModule.RolesRead)]
    public async Task<ActionResult<IReadOnlyList<RoleSummaryDto>>> ListRoles(CancellationToken ct) =>
        Ok(await queries.ListAsync(User.GetRequiredUserId(), ct));

    [HttpGet("roles/{id:guid}")]
    [RequirePermission(PermissionsModule.RolesRead)]
    public async Task<ActionResult<RoleSummaryDto>> GetRole(Guid id, CancellationToken ct) =>
        Ok(await queries.GetByIdAsync(User.GetRequiredUserId(), id, ct));

    [HttpPost("roles")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<ActionResult<RoleSummaryDto>> CreateRole([FromBody] CreateRoleRequest request, CancellationToken ct)
    {
        var result = await roles.CreateAsync(
            new CreateRoleCommand(User.GetRequiredUserId(), request, HttpContext.TraceIdentifier), ct);
        return Created($"/api/v1/roles/{result.Id}", result);
    }

    [HttpPatch("roles/{id:guid}")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<ActionResult<RoleSummaryDto>> UpdateRole(
        Guid id,
        [FromBody] UpdateRoleRequest request,
        CancellationToken ct) =>
        Ok(await roles.UpdateAsync(
            new UpdateRoleCommand(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier), ct));

    [HttpPut("roles/{id:guid}/grants")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<ActionResult<RoleSummaryDto>> UpdateRoleGrants(
        Guid id,
        [FromBody] UpdateRoleGrantsRequest request,
        CancellationToken ct) =>
        Ok(await grants.UpdateAsync(new UpdateRoleGrantsCommand(
            User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier), ct));

    [HttpDelete("roles/{id:guid}")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<IActionResult> DeleteRole(Guid id, [FromQuery] string rowVersion, CancellationToken ct)
    {
        await roleManagement.DeleteRoleAsync(new DeleteRoleCommand(
            User.GetRequiredUserId(), id, rowVersion, HttpContext.TraceIdentifier), ct);
        return NoContent();
    }

    [HttpPost("roles/{id:guid}/clone")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<ActionResult<RoleSummaryDto>> CloneRole(
        Guid id,
        [FromBody] CloneRoleRequest request,
        CancellationToken ct)
    {
        var cloned = await roleManagement.CloneRoleAsync(new CloneRoleCommand(
            User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier), ct);
        return Created($"/api/v1/roles/{cloned.Id}", cloned);
    }

    [HttpGet("roles/{id:guid}/members")]
    [RequirePermission(PermissionsModule.RolesRead)]
    public async Task<ActionResult<RoleMembersPagedDto>> ListRoleMembers(
        Guid id,
        [FromQuery] RoleMembersFilters filters,
        CancellationToken ct) =>
        Ok(await roleManagement.ListMembersAsync(
            new ListRoleMembersQuery(User.GetRequiredUserId(), id, filters), ct));

    [HttpPost("roles/{id:guid}/members")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<ActionResult<AddRoleMembersResultDto>> AddRoleMembers(
        Guid id,
        [FromBody] AddRoleMembersRequest request,
        CancellationToken ct) =>
        Ok(await roleManagement.AddMembersAsync(new AddRoleMembersCommand(
            User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier), ct));

    [HttpDelete("roles/{id:guid}/members/{userId:guid}")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<IActionResult> RemoveRoleMember(Guid id, Guid userId, CancellationToken ct)
    {
        await roleManagement.RemoveMemberAsync(new RemoveRoleMemberCommand(
            User.GetRequiredUserId(), id, userId, HttpContext.TraceIdentifier), ct);
        return NoContent();
    }

    [HttpGet("permissions/effective")]
    [RequirePermission(PermissionsModule.RolesRead)]
    public async Task<ActionResult<EffectivePermissionsDto>> GetEffectivePermissions(
        [FromQuery] Guid userId,
        CancellationToken ct) =>
        Ok(await effectivePermissions.InspectAsync(
            new EffectivePermissionsQuery(User.GetRequiredUserId(), userId), ct));
}
