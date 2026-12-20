using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Application;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Permissions.Services;

public sealed record CreateRoleCommand(Guid UserId, CreateRoleRequest Request, string TraceId);

public sealed record UpdateRoleCommand(Guid UserId, Guid RoleId, UpdateRoleRequest Request, string TraceId);

public sealed class RoleAdminService(
    AppDbContext db,
    RoleManager<ApplicationRole> roleManager,
    IAuthorizationScopeService authScope,
    IAuditWriter auditWriter,
    TimeProvider clock)
{
    public async Task<RoleSummaryDto> CreateAsync(CreateRoleCommand command, CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(command.UserId, PermissionsModule.RolesManage), ct);
        var name = command.Request.Name.Trim();
        if (await roleManager.FindByNameAsync(name) is not null)
        {
            throw ApiException.Conflict("ROLE_ALREADY_EXISTS", "角色名称已存在");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var role = new ApplicationRole
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            Description = command.Request.Description?.Trim() ?? string.Empty,
            IsSystemProtected = false,
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var result = await roleManager.CreateAsync(role);
        if (!result.Succeeded)
        {
            throw ApiException.BadRequest("ROLE_CREATE_FAILED", "创建角色失败");
        }

        auditWriter.Stage(new AuditEventCommand(
            command.UserId,
            actor.DisplayName,
            "roles.create",
            "Role",
            role.Id.ToString(),
            "Success",
            command.TraceId,
            new Dictionary<string, object?> { ["roleName"] = role.Name }));
        await db.SaveChangesAsync(ct);

        return RoleSummaryMapper.Map(role);
    }

    public async Task<RoleSummaryDto> UpdateAsync(UpdateRoleCommand command, CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(command.UserId, PermissionsModule.RolesManage), ct);
        var role = await db.Roles
            .AsSplitQuery()
            .Include(item => item.PermissionGrants)
            .Include(item => item.RoleMenus)
            .FirstOrDefaultAsync(item => item.Id == command.RoleId, ct)
            ?? throw ApiException.NotFound("ROLE_NOT_FOUND", "角色不存在");

        if (role.IsSystemProtected)
        {
            throw ApiException.Forbidden("SYSTEM_ROLE_PROTECTED", "受保护的系统角色不可修改");
        }

        if (!Guid.TryParse(command.Request.RowVersion, out var expectedVersion)
            || expectedVersion != role.RowVersion)
        {
            throw ApiException.Conflict("ROLE_VERSION_CONFLICT", "角色信息已变更，请刷新后重试");
        }

        if (command.Request.Description is not null)
        {
            role.Description = command.Request.Description.Trim();
        }

        role.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
        role.RowVersion = Guid.NewGuid();
        auditWriter.Stage(new AuditEventCommand(
            command.UserId,
            actor.DisplayName,
            "roles.update",
            "Role",
            role.Id.ToString(),
            "Success",
            command.TraceId,
            new Dictionary<string, object?> { ["roleName"] = role.Name }));
        await db.SaveChangesAsync(ct);

        var memberCount = await db.UserRoles.AsNoTracking().CountAsync(userRole => userRole.RoleId == role.Id, ct);
        return RoleSummaryMapper.Map(role, memberCount);
    }
}
