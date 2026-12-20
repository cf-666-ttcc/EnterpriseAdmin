using System.Diagnostics;
using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.System.Services;

namespace EnterpriseAdmin.Api.Common.Middleware;

/// <summary>
/// Captures API HTTP request logs asynchronously via IStructuredLogWriter while respecting
/// runtime collection mode (off / mutations_and_errors / all), slow request thresholds,
/// and anti-recursion exclusions (health, hubs, static assets, and log-read endpoints).
/// </summary>
public sealed class RequestLoggingMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!ShouldInspect(context.Request))
        {
            await next(context);
            return;
        }

        var startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            await next(context);
        }
        finally
        {
            await TryRecordAsync(context, startTimestamp);
        }
    }

    private static async Task TryRecordAsync(HttpContext context, long startTimestamp)
    {
        try
        {
            var writer = context.RequestServices.GetService<IStructuredLogWriter>();
            if (writer is null)
            {
                return;
            }

            var policyProvider = context.RequestServices.GetService<ISecurityPolicyProvider>();
            var mode = "mutations_and_errors";
            var slowThresholdMs = 1000;
            if (policyProvider is not null)
            {
                var snapshot = await policyProvider.GetSnapshotAsync(CancellationToken.None);
                mode = snapshot.RequestLogMode;
                slowThresholdMs = snapshot.SlowRequestThresholdMs;
                DataDiffSaveChangesInterceptor.Enabled = snapshot.DiffLogEnabled;
            }

            if (string.Equals(mode, "off", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var durationMs = Math.Max(0, (long)Math.Round(Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds));
            var statusCode = context.Response.StatusCode;
            var isSlow = durationMs >= slowThresholdMs;
            var method = context.Request.Method;
            var isReadOnly = HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);

            if (string.Equals(mode, "mutations_and_errors", StringComparison.OrdinalIgnoreCase)
                && isReadOnly
                && statusCode < 400
                && !isSlow)
            {
                return;
            }

            var path = context.Request.Path.Value ?? string.Empty;
            if (isReadOnly && IsSelfLogReadEndpoint(path) && statusCode < 400 && !isSlow)
            {
                return;
            }

            Guid? actorId = context.User.TryGetUserId(out var parsedId) ? parsedId : null;
            var actorName = context.User.FindFirst("display_name")?.Value
                ?? context.User.FindFirst(ClaimTypes.Name)?.Value
                ?? context.User.Identity?.Name;

            var timeProvider = context.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
            writer.EnqueueRequest(new RequestLog
            {
                Id = Guid.CreateVersion7(),
                TraceId = context.TraceIdentifier,
                HttpMethod = method,
                RequestPath = path,
                RouteTemplate = RequestMetricsMiddleware.ResolveRouteTemplate(context.GetEndpoint()),
                QueryString = context.Request.QueryString.HasValue ? context.Request.QueryString.Value : null,
                StatusCode = statusCode,
                DurationMs = durationMs,
                IsSlow = isSlow,
                RequestBytes = context.Request.ContentLength,
                ResponseBytes = context.Response.ContentLength,
                ActorId = actorId,
                ActorName = actorName,
                ClientIp = ClientNetworkHelper.GetClientIp(context),
                UserAgent = context.Request.Headers.UserAgent.ToString(),
                CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime
            });
        }
        catch
        {
            // Request logging must never fail or throw back into the HTTP pipeline.
        }
    }

    internal static bool ShouldInspect(HttpRequest request)
    {
        var path = request.Path;
        return path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsSelfLogReadEndpoint(string path) =>
        path.StartsWith("/api/v1/logs/", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/v1/audit-events", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/v1/login-logs", StringComparison.OrdinalIgnoreCase);
}
