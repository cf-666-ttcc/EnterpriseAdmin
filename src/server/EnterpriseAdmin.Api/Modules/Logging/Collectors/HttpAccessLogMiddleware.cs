using System.Diagnostics;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;

namespace EnterpriseAdmin.Api.Modules.Logging.Collectors;

/// <summary>
/// Automatically captures HTTP access logs (path, route template, status, duration, slow flag,
/// byte counts, referer, actor, session, client IP, offline IP location, browser/OS/device).
/// </summary>
public sealed class HttpAccessLogMiddleware(RequestDelegate next, ILogPublisher publisher, AppMetrics metrics)
{
    private static readonly string[] IgnoredPrefixes =
    [
        "/health",
        "/metrics",
        "/swagger",
        "/openapi",
        "/hubs/",
        "/favicon.ico"
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        var path = context.Request.Path.Value ?? "/";
        if (ShouldSkipPath(path))
        {
            await next(context);
            return;
        }

        var sw = Stopwatch.StartNew();
        try
        {
            await next(context);
        }
        finally
        {
            sw.Stop();
            var durationMs = sw.ElapsedMilliseconds;
            var statusCode = context.Response.StatusCode;
            var routeTemplate = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;

            metrics.RecordHttpRequest(
                context.Request.Method,
                routeTemplate ?? path,
                statusCode);

            var queryString = context.Request.QueryString.HasValue
                ? context.Request.QueryString.Value
                : null;

            var referer = context.Request.Headers.Referer.FirstOrDefault();
            var traceId = !string.IsNullOrWhiteSpace(context.TraceIdentifier)
                ? context.TraceIdentifier
                : Activity.Current?.TraceId.ToString() ?? string.Empty;

            publisher.Publish(new AccessLogEvent
            {
                TraceId = traceId,
                SpanId = Activity.Current?.SpanId.ToString(),
                HttpMethod = context.Request.Method,
                RequestPath = path,
                RouteTemplate = routeTemplate,
                QueryString = queryString,
                StatusCode = statusCode,
                DurationMs = durationMs,
                RequestBytes = context.Request.ContentLength,
                ResponseBytes = context.Response.ContentLength,
                Referer = referer
            });
        }
    }

    private static bool ShouldSkipPath(string path)
    {
        foreach (var prefix in IgnoredPrefixes)
        {
            if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }
}
