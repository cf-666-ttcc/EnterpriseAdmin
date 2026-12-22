using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.System.Services;

namespace EnterpriseAdmin.Api.Common.Middleware;

public sealed class IpAllowlistMiddleware(RequestDelegate next, IConfiguration configuration)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path;
        if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            || IsExemptPath(path)
            || configuration.GetValue("Security:BypassIpAllowlist", false))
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
        if (string.IsNullOrWhiteSpace(policy.AdminIpAllowlist))
        {
            await next(context);
            return;
        }

        var clientIp = ClientNetworkHelper.GetClientIp(context);
        if (ClientNetworkHelper.IsIpAllowed(clientIp, policy.AdminIpAllowlist))
        {
            await next(context);
            return;
        }

        await RecordBlockedAttemptAsync(context, path, clientIp);

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        var problem = GlobalExceptionHandler.CreateProblem(
            StatusCodes.Status403Forbidden,
            "IP_NOT_ALLOWED",
            "当前 IP 地址不在系统允许访问的白名单内",
            context.TraceIdentifier);
        await context.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json; charset=utf-8",
            cancellationToken: context.RequestAborted);
    }

    private static bool IsExemptPath(PathString path) =>
        path.StartsWithSegments("/api/v1/settings/public", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/v1/settings/brand-logo", StringComparison.OrdinalIgnoreCase)
        || path.StartsWithSegments("/api/v1/setup", StringComparison.OrdinalIgnoreCase);

    private static async Task RecordBlockedAttemptAsync(HttpContext context, PathString path, string? clientIp)
    {
        var publisher = context.RequestServices?.GetService<ILogPublisher>();
        if (publisher is null)
        {
            return;
        }

        await publisher.PublishImmediateAsync(new PolicyHitLogEvent
        {
            PolicyType = PolicyHitTypes.IpAllowlist,
            PolicyName = "AdminIpAllowlist",
            Decision = PolicyDecisions.Deny,
            DenyReasonCode = "IP_NOT_ALLOWED",
            HttpMethod = context.Request.Method,
            RequestPath = path.Value,
            ResourceType = "ClientIp",
            ResourceId = clientIp,
            ClientIp = clientIp
        }, context.RequestAborted);

        if (path.StartsWithSegments("/api/v1/auth/login", StringComparison.OrdinalIgnoreCase))
        {
            await publisher.PublishImmediateAsync(new AuthLogEvent
            {
                UserName = string.Empty,
                EventType = AuthLogEventTypes.IpBlocked,
                IsSuccess = false,
                FailureCode = "IP_BLOCKED",
                Reason = "IP 不在白名单内",
                ClientIp = clientIp
            }, context.RequestAborted);
        }
    }
}
