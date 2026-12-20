using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Realtime;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Services;

/// <summary>Owns password reset and account unlock commands, including session invalidation after commit.</summary>
public sealed class UserCredentialService(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    IAuthorizationScopeService authScope,
    IAuditWriter auditWriter,
    IUserSessionCacheInvalidator sessionCacheInvalidator,
    TimeProvider? timeProvider = null,
    IRealtimePublisher? realtime = null)
{
    public async Task ResetPasswordAsync(ResetUserPasswordCommand command, CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var targetUserId = command.UserId;
        var request = command.Request;
        var traceId = command.TraceId;
        var (actor, manageScope) = await authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(currentUserId, OrganizationModule.UsersManage), ct);

        if (targetUserId == currentUserId)
        {
            throw ApiException.BadRequest("SELF_PASSWORD_RESET_NOT_ALLOWED", "不能重置当前登录账号自身的密码，请使用个人修改密码功能");
        }

        var revokedSessionIds = await PostgresRetry.ExecuteSerializableAsync(db, async token =>
        {
            var (user, targetRoles) = await LoadTargetAsync(currentUserId, manageScope, targetUserId, token);
            UserIdentityPolicy.EnsureCanModifyTargetUser(actor.Roles, targetRoles);

            var resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
            var resetResult = await userManager.ResetPasswordAsync(user, resetToken, request.NewPassword);
            if (!resetResult.Succeeded)
            {
                throw ApiException.BadRequest("PASSWORD_POLICY_VIOLATION", "新密码不符合密码策略要求", new Dictionary<string, string[]>
                {
                    ["newPassword"] = resetResult.Errors.Select(error => error.Description).ToArray()
                });
            }

            var utcNow = (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;
            user.MustChangePassword = request.RequirePasswordChange;
            user.PasswordChangedAtUtc = request.RequirePasswordChange ? null : utcNow;
            user.UpdatedAtUtc = utcNow;
            if (request.UnlockAccount)
            {
                user.LockoutEnd = null;
                user.AccessFailedCount = 0;
            }

            UserIdentityPolicy.EnsureIdentitySucceeded(
                await userManager.UpdateSecurityStampAsync(user),
                "USER_STAMP_UPDATE_FAILED",
                "刷新账号安全令牌失败");

            var activeSessions = await db.UserSessions
                .Where(session => session.UserId == user.Id && session.RevokedAtUtc == null)
                .ToListAsync(token);
            var sessionIds = new List<Guid>(activeSessions.Count);
            foreach (var session in activeSessions)
            {
                session.RevokedAtUtc = utcNow;
                session.RevokedByUserId = currentUserId;
                session.RevokeReason = "PasswordReset";
                sessionIds.Add(session.Id);
            }

            auditWriter.Stage(new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                currentUserId,
                actor.DisplayName,
                "users.reset_password",
                "User",
                user.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["targetUserId"] = user.Id,
                    ["requirePasswordChange"] = request.RequirePasswordChange,
                    ["unlocked"] = request.UnlockAccount
                }));
            await db.SaveChangesAsync(token);
            return sessionIds;
        }, ct);

        // Both effects happen after the serializable database transaction commits.
        await sessionCacheInvalidator.InvalidateUserAsync(targetUserId, ct);
        await (realtime ?? NullRealtimePublisher.Instance).PublishToUserAsync(
            targetUserId,
            RealtimeChannels.Sessions,
            "revoked",
            new { sessionIds = revokedSessionIds, reason = "PasswordReset" },
            ct);
    }

    public async Task UnlockAsync(UnlockUserCommand command, CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var targetUserId = command.UserId;
        var (actor, manageScope) = await authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(currentUserId, OrganizationModule.UsersManage), ct);

        await PostgresRetry.ExecuteSerializableAsync(db, async token =>
        {
            var (user, targetRoles) = await LoadTargetAsync(currentUserId, manageScope, targetUserId, token);
            UserIdentityPolicy.EnsureCanModifyTargetUser(actor.Roles, targetRoles);

            var utcNow = (timeProvider ?? TimeProvider.System).GetUtcNow().UtcDateTime;
            var previousLockoutEndUtc = user.LockoutEnd?.UtcDateTime;
            user.LockoutEnd = null;
            user.AccessFailedCount = 0;
            user.UpdatedAtUtc = utcNow;

            auditWriter.Stage(new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                currentUserId,
                actor.DisplayName,
                "users.unlock",
                "User",
                user.Id.ToString(),
                "Success",
                command.TraceId,
                new Dictionary<string, object?>
                {
                    ["targetUserId"] = user.Id,
                    ["previousLockoutEndUtc"] = previousLockoutEndUtc?.ToString("O")
                }));
            await db.SaveChangesAsync(token);
        }, ct);
    }

    private async Task<(ApplicationUser User, IReadOnlyList<string> Roles)> LoadTargetAsync(
        Guid actorId,
        EffectiveDataScope scope,
        Guid targetUserId,
        CancellationToken ct)
    {
        var scopedUsers = authScope.ApplyUserScope(
            db.Users,
            actorId,
            scope,
            user => user.Id,
            user => user.DepartmentId);
        var user = await scopedUsers
            .Include(candidate => candidate.Department)
            .Include(candidate => candidate.Position)
            .FirstOrDefaultAsync(candidate => candidate.Id == targetUserId, ct)
            ?? throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");

        return (user, (await userManager.GetRolesAsync(user)).ToArray());
    }
}
