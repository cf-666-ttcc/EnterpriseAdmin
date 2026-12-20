using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Identity;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Services;

/// <summary>Owns role-assignment commands and their authorization, transaction, and audit boundary.</summary>
public sealed class UserRoleAssignmentService(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    IAuthorizationScopeService authScope,
    IIdentityRoleReader identityRoles,
    IAuditWriter auditWriter,
    TimeProvider? timeProvider = null)
{
    private const string SystemAdminRoleName = "SystemAdmin";

    public async Task<UserSummaryDto> AssignRolesAsync(AssignUserRolesCommand command, CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var id = command.UserId;
        var request = command.Request;
        var traceId = command.TraceId;
        var (actor, manageScope) = await authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(currentUserId, OrganizationModule.UsersManage), ct);

        if (id == currentUserId)
        {
            throw ApiException.Forbidden("SELF_ROLE_ASSIGNMENT_FORBIDDEN", "禁止修改当前登录账号自身的角色分配");
        }

        if (request.Roles is null && request.RoleIds is null)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请提供角色列表（roles 或 roleIds）");
        }

        return await PostgresRetry.ExecuteSerializableAsync(db, async token =>
        {
            // Apply the actor's data scope in SQL before loading the tracked user for Identity updates.
            var scopedUsers = authScope.ApplyUserScope(
                db.Users,
                currentUserId,
                manageScope,
                user => user.Id,
                user => user.DepartmentId);
            var user = await scopedUsers
                .Include(user => user.Department)
                .Include(user => user.Position)
                .FirstOrDefaultAsync(user => user.Id == id, token)
                ?? throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");

            var currentRoles = (await userManager.GetRolesAsync(user)).ToList();
            var targetRoles = await UserIdentityPolicy.ResolveTargetRoleNamesAsync(
                identityRoles, request.Roles, request.RoleIds, token);

            UserIdentityPolicy.EnsureCanModifyTargetUser(actor.Roles, currentRoles);
            UserIdentityPolicy.EnsureCanDelegateRoles(new UserRoleDelegationCheck(actor.Roles, targetRoles));
            await authScope.EnsureCanDelegateRolesAsync(actor, targetRoles, token);

            var removingSysAdmin = currentRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase)
                && !targetRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase);
            if (removingSysAdmin)
            {
                UserIdentityPolicy.EnsureNotLastActiveAdmin(new LastActiveAdminCheck(
                    user.Id,
                    (await identityRoles.GetActiveSystemAdminIdsAsync(token)).ToList()));
            }

            var toRemove = currentRoles.Except(targetRoles, StringComparer.OrdinalIgnoreCase).ToList();
            var toAdd = targetRoles.Except(currentRoles, StringComparer.OrdinalIgnoreCase).ToList();
            if (toRemove.Count > 0)
            {
                UserIdentityPolicy.EnsureIdentitySucceeded(
                    await userManager.RemoveFromRolesAsync(user, toRemove),
                    "USER_ROLE_REMOVE_FAILED",
                    "移除旧角色失败");
            }

            if (toAdd.Count > 0)
            {
                UserIdentityPolicy.EnsureIdentitySucceeded(
                    await userManager.AddToRolesAsync(user, toAdd),
                    "USER_ROLE_ASSIGN_FAILED",
                    "分配新角色失败");
            }

            UserIdentityPolicy.EnsureIdentitySucceeded(
                await userManager.UpdateSecurityStampAsync(user),
                "USER_STAMP_UPDATE_FAILED",
                "刷新账号安全令牌失败");
            auditWriter.Stage(new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                currentUserId,
                actor.DisplayName,
                "users.assign_roles",
                "User",
                user.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["targetUserId"] = user.Id,
                    ["roleName"] = string.Join(",", targetRoles)
                }));
            await db.SaveChangesAsync(token);

            var updatedRoles = await userManager.GetRolesAsync(user);
            return UserSummaryMapper.Map(new UserSummaryMappingInput(
                user,
                user.Department?.Name,
                user.Position?.Name,
                updatedRoles,
                (timeProvider ?? TimeProvider.System).GetUtcNow()));
        }, ct);
    }
}
