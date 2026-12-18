using System.Diagnostics;
using EnterpriseAdmin.Api.Common.Observability;

namespace EnterpriseAdmin.Api.Common.Middleware;

/// <summary>
/// Records low-cardinality HTTP metrics using canonical route templates
/// after exception handling produces the final status code.
/// Standard HTTP request duration histograms are emitted by OpenTelemetry.Instrumentation.AspNetCore;
/// API traffic (/api/*) is also aggregated in-process for F12 operational overview and alerting.
/// </summary>
public sealed class RequestMetricsMiddleware
{
    private readonly RequestDelegate _next;
    private readonly AppMetrics _metrics;
    private readonly RuntimeHttpMetricsStore? _runtimeStore;

    public RequestMetricsMiddleware(
        RequestDelegate next,
        AppMetrics metrics,
        RuntimeHttpMetricsStore? runtimeStore = null)
    {
        _next = next;
        _metrics = metrics;
        _runtimeStore = runtimeStore;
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
            var route = ResolveRouteTemplate(context.GetEndpoint());
            if (context.Response.StatusCode >= 400)
            {
                _metrics.RecordHttpRequest(
                    context.Request.Method,
                    route,
                    context.Response.StatusCode);
            }

            if (_runtimeStore is not null
                && context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase))
            {
                var elapsedMs = Stopwatch.GetElapsedTime(startTimestamp).TotalMilliseconds;
                _runtimeStore.Record(
                    context.Request.Method,
                    route,
                    context.Response.StatusCode,
                    elapsedMs);
            }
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
