using System.Diagnostics;
using EnterpriseAdmin.Api.Common.Observability;

namespace EnterpriseAdmin.Api.Common.Middleware;

/// <summary>
/// Records low-cardinality HTTP latency and error metrics using canonical route templates
/// after exception handling produces the final status code.
/// </summary>
public sealed class RequestMetricsMiddleware
{
    private readonly RequestDelegate _next;
    private readonly AppMetrics _metrics;

    public RequestMetricsMiddleware(RequestDelegate next, AppMetrics metrics)
    {
        _next = next;
        _metrics = metrics;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var startTimestamp = Stopwatch.GetTimestamp();
        try
        {
            await _next(context);
        }
        finally
        {
            var elapsedMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
            var route = ResolveRouteTemplate(context.GetEndpoint());
            _metrics.RecordHttpRequest(
                context.Request.Method,
                route,
                context.Response.StatusCode,
                elapsedMs);
        }
    }

    public static string ResolveRouteTemplate(Endpoint? endpoint)
    {
        if (endpoint is RouteEndpoint routeEndpoint && !string.IsNullOrWhiteSpace(routeEndpoint.RoutePattern.RawText))
        {
            var raw = routeEndpoint.RoutePattern.RawText.Trim();
            return raw.StartsWith('/') ? raw : "/" + raw;
        }

        return endpoint?.DisplayName ?? "unmatched";
    }
}
