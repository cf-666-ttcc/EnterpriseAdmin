using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Auth.Application;
using EnterpriseAdmin.Api.Modules.Auth.Dtos;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace EnterpriseAdmin.Api.Modules.Auth.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/auth")]
public sealed class AuthController(AuthService authService, IAntiforgery antiforgery) : ControllerBase
{
    [HttpGet("csrf")]
    [AllowAnonymous]
    public ActionResult<CsrfTokenResponse> GetCsrfToken()
    {
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Ok(new CsrfTokenResponse(tokens.RequestToken ?? string.Empty, "X-CSRF-TOKEN"));
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    public async Task<ActionResult<CurrentUserDto>> Login([FromBody] LoginRequest request, CancellationToken ct) =>
        Ok(await authService.LoginAsync(new LoginCommand(
            request,
            HttpContext.TraceIdentifier,
            ClientNetworkHelper.GetClientIp(HttpContext),
            Request.Headers.UserAgent.ToString()), ct));

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        User.TryGetSessionId(out var currentSessionId);
        await authService.LogoutAsync(new LogoutCommand(
            userId,
            User.Identity?.Name,
            HttpContext.TraceIdentifier,
            currentSessionId == Guid.Empty ? null : currentSessionId,
            ClientNetworkHelper.GetClientIp(HttpContext),
            Request.Headers.UserAgent.ToString()), ct);
        return NoContent();
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        User.TryGetSessionId(out var currentSessionId);
        await authService.ChangePasswordAsync(new ChangePasswordCommand(
            userId,
            request,
            HttpContext.TraceIdentifier,
            currentSessionId == Guid.Empty ? null : currentSessionId,
            ClientNetworkHelper.GetClientIp(HttpContext),
            Request.Headers.UserAgent.ToString()), ct);
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<CurrentUserDto>> Me(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        User.TryGetSessionId(out var currentSessionId);
        return Ok(await authService.GetCurrentUserAsync(
            userId,
            ct,
            currentSessionId == Guid.Empty ? null : currentSessionId));
    }
}
