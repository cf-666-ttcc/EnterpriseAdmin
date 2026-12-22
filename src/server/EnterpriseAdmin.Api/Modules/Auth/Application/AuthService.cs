using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Auth.Dtos;
using EnterpriseAdmin.Api.Modules.Auth.Services;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Auth.Application;

public sealed record LoginCommand(
    LoginRequest Request,
    string TraceId,
    string? ClientIp = null,
    string? UserAgent = null);

public sealed record LogoutCommand(
    Guid UserId,
    string? UserName,
    string TraceId,
    Guid? CurrentSessionId = null,
    string? ClientIp = null,
    string? UserAgent = null);

public sealed record ChangePasswordCommand(
    Guid UserId,
    ChangePasswordRequest Request,
    string TraceId,
    Guid? CurrentSessionId = null,
    string? ClientIp = null,
    string? UserAgent = null);

public sealed class AuthService(
    UserManager<ApplicationUser> userManager,
    SignInManager<ApplicationUser> signInManager,
    IAuthorizationScopeService authScope,
    IMenuAuthorizationService menuAuthorization,
    IAppUnitOfWork unitOfWork,
    IModuleStateProvider? moduleStates = null,
    UserSessionService? sessionService = null,
    ILogPublisher? logPublisher = null,
    ISecurityPolicyProvider? securityPolicy = null,
    IOptions<AuthOptions>? authOptions = null,
    TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly AuthOptions _authOptions = authOptions?.Value ?? new AuthOptions();

    public async Task<CurrentUserDto> LoginAsync(LoginCommand command, CancellationToken ct)
    {
        var request = command.Request;
        var userName = request.UserName.Trim();
        var user = await userManager.FindByNameAsync(userName);
        if (user is null || !user.IsActive)
        {
            var failureCode = user is null ? "INVALID_CREDENTIALS" : "ACCOUNT_INACTIVE";
            await WriteAuthLogAsync(new AuthLogEvent
            {
                ActorId = user?.Id,
                UserName = user?.UserName ?? userName,
                DisplayName = user?.DisplayName,
                EventType = AuthLogEventTypes.LoginFailure,
                IsSuccess = false,
                FailureCode = failureCode,
                Reason = user is null ? "账号不存在" : "账号已停用",
                ClientIp = command.ClientIp,
                UserAgent = command.UserAgent,
                TraceId = command.TraceId
            }, ct);
            throw ApiException.Unauthorized("INVALID_CREDENTIALS", "用户名或密码错误");
        }

        var policy = securityPolicy is not null ? await securityPolicy.GetSnapshotAsync(ct) : null;
        var maxFailedAttempts = policy?.LockoutMaxFailedAttempts ?? Math.Clamp(_authOptions.MaxFailedAccessAttempts, 3, 20);
        var lockoutMinutes = policy?.LockoutMinutes ?? Math.Clamp(_authOptions.LockoutMinutes, 1, 1440);
        var idleMinutes = policy?.SessionIdleTimeoutMinutes ?? Math.Clamp(_authOptions.IdleTimeoutMinutes, 5, 1440);
        var absoluteHours = policy?.SessionAbsoluteTimeoutHours ?? Math.Clamp(_authOptions.AbsoluteTimeoutHours, 1, 168);
        var now = _timeProvider.GetUtcNow();

        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > now)
        {
            await WriteAuthLogAsync(new AuthLogEvent
            {
                ActorId = user.Id,
                UserName = user.UserName ?? userName,
                DisplayName = user.DisplayName,
                EventType = AuthLogEventTypes.AccountLocked,
                IsSuccess = false,
                FailureCode = "ACCOUNT_LOCKED",
                Reason = "账号处于锁定状态",
                ClientIp = command.ClientIp,
                UserAgent = command.UserAgent,
                TraceId = command.TraceId
            }, ct);
            throw ApiException.Unauthorized("ACCOUNT_LOCKED", "登录失败次数过多，账号已暂时锁定，请稍后再试");
        }

        var passwordResult = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: false);
        if (!passwordResult.Succeeded)
        {
            var lockedNow = false;
            if (user.LockoutEnabled)
            {
                user.AccessFailedCount++;
                if (user.AccessFailedCount >= maxFailedAttempts)
                {
                    user.LockoutEnd = now.AddMinutes(lockoutMinutes);
                    user.AccessFailedCount = 0;
                    lockedNow = true;
                }

                await userManager.UpdateAsync(user);
            }

            if (lockedNow || passwordResult.IsLockedOut)
            {
                await WriteAuthLogAsync(new AuthLogEvent
                {
                    ActorId = user.Id,
                    UserName = user.UserName ?? userName,
                    DisplayName = user.DisplayName,
                    EventType = AuthLogEventTypes.AccountLocked,
                    IsSuccess = false,
                    FailureCode = "ACCOUNT_LOCKED",
                    Reason = "连续登录失败触发锁定",
                    ClientIp = command.ClientIp,
                    UserAgent = command.UserAgent,
                    TraceId = command.TraceId
                }, ct);
                throw ApiException.Unauthorized("ACCOUNT_LOCKED", "登录失败次数过多，账号已暂时锁定，请稍后再试");
            }

            await WriteAuthLogAsync(new AuthLogEvent
            {
                ActorId = user.Id,
                UserName = user.UserName ?? userName,
                DisplayName = user.DisplayName,
                EventType = AuthLogEventTypes.LoginFailure,
                IsSuccess = false,
                FailureCode = "INVALID_CREDENTIALS",
                Reason = "密码校验失败",
                ClientIp = command.ClientIp,
                UserAgent = command.UserAgent,
                TraceId = command.TraceId
            }, ct);
            throw ApiException.Unauthorized("INVALID_CREDENTIALS", "用户名或密码错误");
        }

        if (user.AccessFailedCount > 0 || user.LockoutEnd.HasValue)
        {
            user.AccessFailedCount = 0;
            user.LockoutEnd = null;
            await userManager.UpdateAsync(user);
        }

        Guid? sessionId = null;
        if (sessionService is not null)
        {
            var session = await sessionService.CreateSessionAsync(
                user.Id,
                command.ClientIp,
                command.UserAgent,
                TimeSpan.FromMinutes(idleMinutes),
                TimeSpan.FromHours(absoluteHours), ct);
            sessionId = session.Id;
            await signInManager.SignInWithClaimsAsync(
                user,
                isPersistent: request.RememberMe,
                [new Claim(CurrentUserExtensions.SessionIdClaimType, session.Id.ToString("N"))]);
        }
        else
        {
            await signInManager.SignInAsync(user, isPersistent: request.RememberMe);
        }

        await WriteAuthLogAsync(new AuthLogEvent
        {
            ActorId = user.Id,
            ActorName = user.DisplayName,
            UserName = user.UserName ?? userName,
            DisplayName = user.DisplayName,
            EventType = AuthLogEventTypes.LoginSuccess,
            IsSuccess = true,
            SessionId = sessionId,
            ClientIp = command.ClientIp,
            UserAgent = command.UserAgent,
            TraceId = command.TraceId
        }, ct);

        await unitOfWork.SaveChangesAsync(ct);

        return await BuildCurrentUserAsync(user.Id, user.Email, sessionId, ct);
    }

    public async Task LogoutAsync(LogoutCommand command, CancellationToken ct)
    {
        var actorName = command.UserName ?? string.Empty;
        var user = await userManager.FindByIdAsync(command.UserId.ToString());
        if (user is not null)
        {
            actorName = user.DisplayName;
            if (!(await userManager.UpdateSecurityStampAsync(user)).Succeeded)
            {
                throw ApiException.Conflict("SESSION_REVOKE_FAILED", "会话撤销失败，请重试");
            }
        }

        if (sessionService is not null)
        {
            await sessionService.RevokeUserSessionsAsync(
                command.UserId,
                command.UserId,
                "Logout",
                publishRealtime: false,
                ct: ct);
        }

        await signInManager.SignOutAsync();
        await WriteAuthLogAsync(new AuthLogEvent
        {
            ActorId = command.UserId,
            ActorName = actorName,
            UserName = user?.UserName ?? command.UserName ?? string.Empty,
            DisplayName = actorName,
            EventType = AuthLogEventTypes.Logout,
            IsSuccess = true,
            SessionId = command.CurrentSessionId,
            ClientIp = command.ClientIp,
            UserAgent = command.UserAgent,
            TraceId = command.TraceId
        }, ct);

        await unitOfWork.SaveChangesAsync(ct);
    }

    public async Task ChangePasswordAsync(ChangePasswordCommand command, CancellationToken ct)
    {
        var user = await userManager.FindByIdAsync(command.UserId.ToString())
            ?? throw ApiException.Unauthorized();

        if (string.Equals(command.Request.CurrentPassword, command.Request.NewPassword, StringComparison.Ordinal))
        {
            throw ApiException.BadRequest("PASSWORD_SAME_AS_CURRENT", "新密码不能与当前密码相同",
                new Dictionary<string, string[]> { ["newPassword"] = ["新密码不能与当前密码相同"] });
        }

        var result = await userManager.ChangePasswordAsync(
            user,
            command.Request.CurrentPassword,
            command.Request.NewPassword);
        if (!result.Succeeded)
        {
            throw ApiException.BadRequest("PASSWORD_CHANGE_FAILED", "修改密码失败",
                new Dictionary<string, string[]> { ["password"] = result.Errors.Select(error => error.Description).ToArray() });
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        user.MustChangePassword = false;
        user.PasswordChangedAtUtc = utcNow;
        user.UpdatedAtUtc = utcNow;
        var updateResult = await userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            throw ApiException.Conflict("PASSWORD_CHANGE_FAILED", "更新账号密码状态失败",
                string.Join("；", updateResult.Errors.Select(error => error.Description)));
        }

        if (sessionService is not null)
        {
            await sessionService.RevokeUserSessionsAsync(
                user.Id,
                user.Id,
                "PasswordChanged",
                excludeSessionId: command.CurrentSessionId,
                publishRealtime: true,
                ct: ct);
        }

        if (command.CurrentSessionId.HasValue)
        {
            await signInManager.SignInWithClaimsAsync(
                user,
                isPersistent: false,
                [new Claim(CurrentUserExtensions.SessionIdClaimType, command.CurrentSessionId.Value.ToString("N"))]);
        }
        else
        {
            await signInManager.RefreshSignInAsync(user);
        }

        await unitOfWork.SaveChangesAsync(ct);
    }

    public Task<CurrentUserDto> GetCurrentUserAsync(
        Guid userId,
        CancellationToken ct,
        Guid? currentSessionId = null) =>
        BuildCurrentUserAsync(userId, null, currentSessionId, ct);

    private async Task<CurrentUserDto> BuildCurrentUserAsync(
        Guid userId,
        string? email,
        Guid? currentSessionId,
        CancellationToken ct)
    {
        var context = await authScope.GetCurrentUserContextAsync(userId, ct);
        var navigation = await menuAuthorization.GetUserNavigationAsync(
            new UserNavigationQuery(context.RoleIds ?? [], context.PermissionCodes), ct);
        var (enabledModules, moduleStateMap) = await ResolveModuleStatesAsync(ct);

        return new CurrentUserDto(
            context.UserId,
            context.UserName,
            context.DisplayName,
            email ?? context.Email,
            context.DepartmentId,
            context.DepartmentName,
            context.Roles,
            context.PermissionCodes,
            navigation.Menus,
            navigation.ButtonCodes,
            navigation.AccessibleRoutes,
            FormatAvatarUrl(context.AvatarFileId),
            enabledModules,
            moduleStateMap,
            context.MustChangePassword,
            currentSessionId);
    }

    private async Task WriteAuthLogAsync(AuthLogEvent ev, CancellationToken ct)
    {
        if (logPublisher is not null)
        {
            await logPublisher.PublishImmediateAsync(ev, ct);
        }
    }

    private async Task<(IReadOnlyList<string> EnabledModules, IReadOnlyDictionary<string, string> ModuleStates)> ResolveModuleStatesAsync(
        CancellationToken ct)
    {
        if (moduleStates is not null)
        {
            var snapshots = await moduleStates.GetAllRuntimeSnapshotsAsync(ct);
            var enabled = snapshots
                .Where(pair => pair.Value.IsAvailable)
                .Select(pair => pair.Key)
                .OrderBy(key => key, StringComparer.Ordinal)
                .ToArray();
            var states = snapshots.ToDictionary(
                pair => pair.Key,
                pair => pair.Value.Status.ToString(),
                StringComparer.Ordinal);
            return (enabled, states);
        }

        var keys = ModuleCatalog.All.Select(module => module.Key).OrderBy(key => key, StringComparer.Ordinal).ToArray();
        var defaults = keys.ToDictionary(key => key, _ => nameof(ModuleRuntimeStatus.Enabled), StringComparer.Ordinal);
        return (keys, defaults);
    }

    private static string? FormatAvatarUrl(Guid? avatarFileId) =>
        avatarFileId.HasValue ? $"/api/v1/files/{avatarFileId.Value}/preview" : null;
}
