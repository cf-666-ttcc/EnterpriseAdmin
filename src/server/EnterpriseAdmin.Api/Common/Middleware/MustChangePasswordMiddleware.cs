using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;

namespace EnterpriseAdmin.Api.Common.Middleware;

/// <summary>
/// Blocks API requests from authenticated users whose accounts require an immediate password change,
/// allowing only minimal auth/public endpoints needed to complete password rotation or sign out.
/// </summary>
public sealed class MustChangePasswordMiddleware
{
    private static readonly HashSet<string> ExemptPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "/api/v1/auth/me",
        "/api/v1/auth/csrf",
        "/api/v1/auth/change-password",
        "/api/v1/auth/logout",
        "/api/v1/settings/public",
        "/api/v1/settings/brand-logo",
        "/api/v1/setup/status"
    };

    private readonly RequestDelegate _next;

    public MustChangePasswordMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context, IAuthorizationScopeService authScope)
    {
        if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            && context.User.Identity?.IsAuthenticated == true
            && !IsExemptPath(context.Request.Path)
            && context.User.TryGetUserId(out var userId))
        {
            var userCtx = await authScope.GetCurrentUserContextAsync(userId, context.RequestAborted);
            if (userCtx.MustChangePassword)
            {
                context.RequestServices?.GetService<ILogPublisher>()?.Publish(new PolicyHitLogEvent
                {
                    PolicyType = PolicyHitTypes.MustChangePassword,
                    PolicyName = "MustChangePasswordGuard",
                    Decision = PolicyDecisions.Deny,
                    DenyReasonCode = "PASSWORD_CHANGE_REQUIRED",
                    HttpMethod = context.Request.Method,
                    RequestPath = context.Request.Path.Value,
                    ActorId = userId,
                    ActorName = userCtx.DisplayName
                });

                var problem = GlobalExceptionHandler.CreateProblem(
                    StatusCodes.Status403Forbidden,
                    "PASSWORD_CHANGE_REQUIRED",
                    "请先修改初始密码后再继续操作",
                    context.TraceIdentifier);

                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(
                    problem,
                    options: null,
                    contentType: "application/problem+json; charset=utf-8",
                    cancellationToken: context.RequestAborted);
                return;
            }
        }

        await _next(context);
    }

    internal static bool IsExemptPath(PathString path)
    {
        var normalized = (path.Value ?? string.Empty).TrimEnd('/');
        return ExemptPaths.Contains(normalized);
    }
}
