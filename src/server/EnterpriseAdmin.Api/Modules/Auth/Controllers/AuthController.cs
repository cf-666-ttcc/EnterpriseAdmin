using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Auth.Dtos;
using EnterpriseAdmin.Api.Modules.Auth.Services;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Auth.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/auth")]
public sealed class AuthController : ControllerBase
{
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IMenuAuthorizationService _menuAuth;
    private readonly IAuditWriter _auditWriter;
    private readonly AppDbContext _dbContext;
    private readonly IAntiforgery _antiforgery;
    private readonly IModuleStateProvider? _moduleStates;
    private readonly TimeProvider _timeProvider;
    private readonly UserSessionService? _sessionService;
    private readonly ILoginLogWriter? _loginLogWriter;
    private readonly ISecurityPolicyProvider? _securityPolicy;
    private readonly AuthOptions _authOptions;

    public AuthController(
        UserManager<ApplicationUser> userManager,
        SignInManager<ApplicationUser> signInManager,
        IAuthorizationScopeService authScope,
        IMenuAuthorizationService menuAuth,
        IAuditWriter auditWriter,
        AppDbContext dbContext,
        IAntiforgery antiforgery,
        IModuleStateProvider? moduleStates = null,
        TimeProvider? timeProvider = null,
        UserSessionService? sessionService = null,
        IOptions<AuthOptions>? authOptions = null,
        ILoginLogWriter? loginLogWriter = null,
        ISecurityPolicyProvider? securityPolicy = null)
    {
        _userManager = userManager;
        _signInManager = signInManager;
        _authScope = authScope;
        _menuAuth = menuAuth;
        _auditWriter = auditWriter;
        _dbContext = dbContext;
        _antiforgery = antiforgery;
        _moduleStates = moduleStates;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _sessionService = sessionService;
        _authOptions = authOptions?.Value ?? new AuthOptions();
        _loginLogWriter = loginLogWriter;
        _securityPolicy = securityPolicy;
    }

    [HttpGet("csrf")]
    [AllowAnonymous]
    public ActionResult<CsrfTokenResponse> GetCsrfToken()
    {
        var tokens = _antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new CsrfTokenResponse(tokens.RequestToken ?? string.Empty, "X-CSRF-TOKEN"));
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<ActionResult<CurrentUserDto>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        var trimmedUserName = request.UserName.Trim();
        var clientIp = ClientNetworkHelper.GetClientIp(HttpContext);
        var userAgent = Request.Headers.UserAgent.ToString();
        var user = await _userManager.FindByNameAsync(trimmedUserName);
        if (user is null || !user.IsActive)
        {
            var failureCode = user is null ? "INVALID_CREDENTIALS" : "ACCOUNT_INACTIVE";
            await _auditWriter.WriteImmediateAsync(user?.Id, trimmedUserName, "auth.login", "Session", user?.Id.ToString(), "Failure", HttpContext.TraceIdentifier,
                new Dictionary<string, object?> { ["failureCode"] = failureCode }, ct);
            if (_loginLogWriter is not null)
            {
                await _loginLogWriter.WriteAsync(user?.Id, trimmedUserName, user?.DisplayName, LoginEventTypes.LoginFailure, failureCode, clientIp, userAgent, null, HttpContext.TraceIdentifier, ct);
            }
            throw ApiException.Unauthorized("INVALID_CREDENTIALS", "用户名或密码错误");
        }

        var policy = _securityPolicy is not null
            ? await _securityPolicy.GetSnapshotAsync(ct)
            : null;
        var maxFailedAttempts = policy?.LockoutMaxFailedAttempts ?? Math.Clamp(_authOptions.MaxFailedAccessAttempts, 3, 20);
        var lockoutMinutes = policy?.LockoutMinutes ?? Math.Clamp(_authOptions.LockoutMinutes, 1, 1440);
        var idleMinutes = policy?.SessionIdleTimeoutMinutes ?? Math.Clamp(_authOptions.IdleTimeoutMinutes, 5, 1440);
        var absoluteHours = policy?.SessionAbsoluteTimeoutHours ?? Math.Clamp(_authOptions.AbsoluteTimeoutHours, 1, 168);

        var nowOffset = _timeProvider.GetUtcNow();
        if (user.LockoutEnabled && user.LockoutEnd.HasValue && user.LockoutEnd.Value > nowOffset)
        {
            await _auditWriter.WriteImmediateAsync(user.Id, user.DisplayName, "auth.login", "Session", user.Id.ToString(), "Failure", HttpContext.TraceIdentifier,
                new Dictionary<string, object?> { ["failureCode"] = "ACCOUNT_LOCKED" }, ct);
            if (_loginLogWriter is not null)
            {
                await _loginLogWriter.WriteAsync(user.Id, user.UserName ?? trimmedUserName, user.DisplayName, LoginEventTypes.AccountLocked, "ACCOUNT_LOCKED", clientIp, userAgent, null, HttpContext.TraceIdentifier, ct);
            }
            throw ApiException.Unauthorized("ACCOUNT_LOCKED", "登录失败次数过多，账号已暂时锁定，请稍后再试");
        }

        var result = await _signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: false);
        if (!result.Succeeded)
        {
            var lockedNow = false;
            if (user.LockoutEnabled)
            {
                user.AccessFailedCount++;
                if (user.AccessFailedCount >= maxFailedAttempts)
                {
                    user.LockoutEnd = nowOffset.AddMinutes(lockoutMinutes);
                    user.AccessFailedCount = 0;
                    lockedNow = true;
                }
                await _userManager.UpdateAsync(user);
            }

            if (lockedNow || result.IsLockedOut)
            {
                await _auditWriter.WriteImmediateAsync(user.Id, user.DisplayName, "auth.login", "Session", user.Id.ToString(), "Failure", HttpContext.TraceIdentifier,
                    new Dictionary<string, object?> { ["failureCode"] = "ACCOUNT_LOCKED" }, ct);
                if (_loginLogWriter is not null)
                {
                    await _loginLogWriter.WriteAsync(user.Id, user.UserName ?? trimmedUserName, user.DisplayName, LoginEventTypes.AccountLocked, "ACCOUNT_LOCKED", clientIp, userAgent, null, HttpContext.TraceIdentifier, ct);
                }
                throw ApiException.Unauthorized("ACCOUNT_LOCKED", "登录失败次数过多，账号已暂时锁定，请稍后再试");
            }

            await _auditWriter.WriteImmediateAsync(user.Id, user.DisplayName, "auth.login", "Session", user.Id.ToString(), "Failure", HttpContext.TraceIdentifier,
                new Dictionary<string, object?> { ["failureCode"] = "INVALID_CREDENTIALS" }, ct);
            if (_loginLogWriter is not null)
            {
                await _loginLogWriter.WriteAsync(user.Id, user.UserName ?? trimmedUserName, user.DisplayName, LoginEventTypes.LoginFailure, "INVALID_CREDENTIALS", clientIp, userAgent, null, HttpContext.TraceIdentifier, ct);
            }
            throw ApiException.Unauthorized("INVALID_CREDENTIALS", "用户名或密码错误");
        }

        if (user.AccessFailedCount > 0 || user.LockoutEnd.HasValue)
        {
            user.AccessFailedCount = 0;
            user.LockoutEnd = null;
            await _userManager.UpdateAsync(user);
        }

        Guid? sessionId = null;
        if (_sessionService is not null)
        {
            var idleTimeout = TimeSpan.FromMinutes(idleMinutes);
            var absoluteTimeout = TimeSpan.FromHours(absoluteHours);
            var session = await _sessionService.CreateSessionAsync(user.Id, clientIp, userAgent, idleTimeout, absoluteTimeout, ct);
            sessionId = session.Id;
            await _signInManager.SignInWithClaimsAsync(
                user,
                isPersistent: false,
                [new Claim(CurrentUserExtensions.SessionIdClaimType, session.Id.ToString("N"))]);
        }
        else
        {
            await _signInManager.SignInAsync(user, isPersistent: false);
        }

        if (_loginLogWriter is not null)
        {
            await _loginLogWriter.WriteAsync(user.Id, user.UserName ?? trimmedUserName, user.DisplayName, LoginEventTypes.LoginSuccess, null, clientIp, userAgent, sessionId, HttpContext.TraceIdentifier, ct);
        }

        _auditWriter.Stage(user.Id, user.DisplayName, "auth.login", "Session", (sessionId ?? user.Id).ToString(), "Success", HttpContext.TraceIdentifier);
        await _dbContext.SaveChangesAsync(ct);

        var ctx = await _authScope.GetCurrentUserContextAsync(user.Id, ct);
        var nav = await _menuAuth.GetUserNavigationAsync(ctx.RoleIds ?? [], ctx.PermissionCodes, ct);
        var (enabledModules, moduleStateMap) = await ResolveModuleStatesAsync(ct);
        return Ok(new CurrentUserDto(
            ctx.UserId,
            ctx.UserName,
            ctx.DisplayName,
            user.Email,
            ctx.DepartmentId,
            ctx.DepartmentName,
            ctx.Roles,
            ctx.PermissionCodes,
            nav.Menus,
            nav.ButtonCodes,
            nav.AccessibleRoutes,
            FormatAvatarUrl(ctx.AvatarFileId),
            enabledModules,
            moduleStateMap,
            ctx.MustChangePassword,
            sessionId));
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var actorName = User.Identity?.Name ?? string.Empty;

        var user = await _userManager.FindByIdAsync(userId.ToString());
        if (user is not null)
        {
            actorName = user.DisplayName;
            // Rotate security stamp to immediately revoke any stolen session cookies server-side
            if (!(await _userManager.UpdateSecurityStampAsync(user)).Succeeded)
                throw ApiException.Conflict("SESSION_REVOKE_FAILED", "会话撤销失败，请重试");
        }

        Guid? currentSid = User.TryGetSessionId(out var parsedSid) ? parsedSid : null;
        if (_sessionService is not null)
        {
            await _sessionService.RevokeUserSessionsAsync(userId, userId, "Logout", excludeSessionId: null, publishRealtime: false, ct: ct);
        }

        await _signInManager.SignOutAsync();
        if (_loginLogWriter is not null)
        {
            await _loginLogWriter.WriteAsync(
                userId,
                user?.UserName ?? User.Identity?.Name ?? string.Empty,
                actorName,
                LoginEventTypes.Logout,
                null,
                ClientNetworkHelper.GetClientIp(HttpContext),
                Request.Headers.UserAgent.ToString(),
                currentSid,
                HttpContext.TraceIdentifier,
                ct);
        }
        _auditWriter.Stage(userId, actorName, "auth.logout", "Session", userId.ToString(), "Success", HttpContext.TraceIdentifier);
        await _dbContext.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var user = await _userManager.FindByIdAsync(userId.ToString())
            ?? throw ApiException.Unauthorized();

        if (string.Equals(request.CurrentPassword, request.NewPassword, StringComparison.Ordinal))
        {
            await _auditWriter.WriteImmediateAsync(user.Id, user.DisplayName, "auth.change_password", "User", user.Id.ToString(), "Failure", HttpContext.TraceIdentifier,
                new Dictionary<string, object?> { ["failureCode"] = "PASSWORD_SAME_AS_CURRENT" }, ct);
            throw ApiException.BadRequest("PASSWORD_SAME_AS_CURRENT", "新密码不能与当前密码相同",
                new Dictionary<string, string[]> { ["newPassword"] = ["新密码不能与当前密码相同"] });
        }

        var result = await _userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!result.Succeeded)
        {
            await _auditWriter.WriteImmediateAsync(user.Id, user.DisplayName, "auth.change_password", "User", user.Id.ToString(), "Failure", HttpContext.TraceIdentifier,
                new Dictionary<string, object?> { ["failureCode"] = "PASSWORD_CHANGE_FAILED" }, ct);

            var errors = new Dictionary<string, string[]>
            {
                ["password"] = result.Errors.Select(e => e.Description).ToArray()
            };
            throw ApiException.BadRequest("PASSWORD_CHANGE_FAILED", "修改密码失败", errors);
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        user.MustChangePassword = false;
        user.PasswordChangedAtUtc = utcNow;
        user.UpdatedAtUtc = utcNow;
        var updateResult = await _userManager.UpdateAsync(user);
        if (!updateResult.Succeeded)
        {
            throw ApiException.Conflict("PASSWORD_CHANGE_FAILED", "更新账号密码状态失败",
                string.Join("；", updateResult.Errors.Select(e => e.Description)));
        }

        // ChangePasswordAsync already rotates SecurityStamp; revoke other active sessions and keep current sid claim
        Guid? currentSid = User.TryGetSessionId(out var parsedSid) ? parsedSid : null;
        if (_sessionService is not null)
        {
            await _sessionService.RevokeUserSessionsAsync(user.Id, user.Id, "PasswordChanged", excludeSessionId: currentSid, publishRealtime: true, ct: ct);
        }

        if (currentSid.HasValue)
        {
            await _signInManager.SignInWithClaimsAsync(
                user,
                isPersistent: false,
                [new Claim(CurrentUserExtensions.SessionIdClaimType, currentSid.Value.ToString("N"))]);
        }
        else
        {
            await _signInManager.RefreshSignInAsync(user);
        }

        _auditWriter.Stage(user.Id, user.DisplayName, "auth.change_password", "User", user.Id.ToString(), "Success", HttpContext.TraceIdentifier);
        await _dbContext.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<CurrentUserDto>> Me(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        Guid? currentSid = User.TryGetSessionId(out var parsedSid) ? parsedSid : null;
        var ctx = await _authScope.GetCurrentUserContextAsync(userId, ct);
        var nav = await _menuAuth.GetUserNavigationAsync(ctx.RoleIds ?? [], ctx.PermissionCodes, ct);
        var (enabledModules, moduleStateMap) = await ResolveModuleStatesAsync(ct);

        return Ok(new CurrentUserDto(
            ctx.UserId,
            ctx.UserName,
            ctx.DisplayName,
            ctx.Email,
            ctx.DepartmentId,
            ctx.DepartmentName,
            ctx.Roles,
            ctx.PermissionCodes,
            nav.Menus,
            nav.ButtonCodes,
            nav.AccessibleRoutes,
            FormatAvatarUrl(ctx.AvatarFileId),
            enabledModules,
            moduleStateMap,
            ctx.MustChangePassword,
            currentSid));
    }

    private async Task<(IReadOnlyList<string> EnabledModules, IReadOnlyDictionary<string, string> ModuleStates)> ResolveModuleStatesAsync(CancellationToken ct)
    {
        if (_moduleStates is ModuleStateProvider concrete)
        {
            var snapshots = await concrete.GetAllSnapshotsAsync(ct);
            var enabled = snapshots
                .Where(kv => kv.Value.Status is ModuleRuntimeStatus.Enabled or ModuleRuntimeStatus.Draining
                    || (kv.Value.Status == ModuleRuntimeStatus.PendingRestart && kv.Value.DesiredStatus == ModuleRuntimeStatus.Disabled))
                .Select(kv => kv.Key)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToArray();
            var states = snapshots.ToDictionary(kv => kv.Key, kv => kv.Value.Status.ToString(), StringComparer.Ordinal);
            return (enabled, states);
        }

        if (_moduleStates is not null)
        {
            var statuses = await _moduleStates.GetAllStatusesAsync(ct);
            var enabled = statuses
                .Where(kv => kv.Value is ModuleRuntimeStatus.Enabled or ModuleRuntimeStatus.Draining)
                .Select(kv => kv.Key)
                .OrderBy(k => k, StringComparer.Ordinal)
                .ToArray();
            var states = statuses.ToDictionary(kv => kv.Key, kv => kv.Value.ToString(), StringComparer.Ordinal);
            return (enabled, states);
        }

        var allKeys = ModuleCatalog.All.Select(m => m.Key).OrderBy(k => k, StringComparer.Ordinal).ToArray();
        var allStates = allKeys.ToDictionary(k => k, _ => nameof(ModuleRuntimeStatus.Enabled), StringComparer.Ordinal);
        return (allKeys, allStates);
    }

    private static string? FormatAvatarUrl(Guid? avatarFileId) =>
        avatarFileId.HasValue ? $"/api/v1/files/{avatarFileId.Value}/preview" : null;
}
