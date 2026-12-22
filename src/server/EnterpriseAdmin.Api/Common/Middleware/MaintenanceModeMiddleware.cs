using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.System.Services;

namespace EnterpriseAdmin.Api.Common.Middleware;

public sealed class MaintenanceModeMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || IsExemptPath(path))
        {
            await next(context);
            return;
        }

        var policyProvider = context.RequestServices.GetService<ISecurityPolicyProvider>();
        if (policyProvider is null)
        {
            await next(context);
            return;
        }

        var policy = await policyProvider.GetSnapshotAsync(context.RequestAborted);
        if (!policy.MaintenanceModeEnabled)
        {
            await next(context);
            return;
        }

        if (IsSystemAdmin(context.User))
        {
            await next(context);
            return;
        }

        if (!string.IsNullOrWhiteSpace(policy.MaintenanceAllowIps))
        {
            var clientIp = ClientNetworkHelper.GetClientIp(context);
            if (ClientNetworkHelper.IsIpAllowed(clientIp, policy.MaintenanceAllowIps))
            {
                await next(context);
                return;
            }
        }

        context.RequestServices?.GetService<ILogPublisher>()?.Publish(new PolicyHitLogEvent
        {
            PolicyType = PolicyHitTypes.MaintenanceMode,
            PolicyName = "MaintenanceModeGuard",
            Decision = PolicyDecisions.Deny,
            DenyReasonCode = "SERVICE_IN_MAINTENANCE",
            HttpMethod = context.Request.Method,
            RequestPath = path.Value
        });

        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.RetryAfter = "300";
        var problem = GlobalExceptionHandler.CreateProblem(
            StatusCodes.Status503ServiceUnavailable,
            "SERVICE_IN_MAINTENANCE",
            "系统维护中",
            context.TraceIdentifier,
            detail: policy.MaintenanceMessage);
        await context.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json; charset=utf-8",
            cancellationToken: context.RequestAborted);
    }

    private static bool IsExemptPath(PathString path) =>
        path.StartsWithSegments("/api/v1/auth", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/v1/settings/public", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/v1/settings/brand-logo", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/v1/setup", StringComparison.OrdinalIgnoreCase);

    private static bool IsSystemAdmin(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true
        && (user.IsInRole("SystemAdmin")
            || user.Claims.Any(c =>
                (c.Type == ClaimTypes.Role || c.Type == "role")
                && string.Equals(c.Value, "SystemAdmin", StringComparison.OrdinalIgnoreCase)));
}
