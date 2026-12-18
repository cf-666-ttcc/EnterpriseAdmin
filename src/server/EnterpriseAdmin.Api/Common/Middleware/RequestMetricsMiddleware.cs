using EnterpriseAdmin.Api.Common.Observability;

namespace EnterpriseAdmin.Api.Common.Middleware;

/// <summary>
/// Records low-cardinality 4xx/5xx HTTP error counters using canonical route templates
/// after exception handling produces the final status code.
/// Standard HTTP request duration histograms are emitted by OpenTelemetry.Instrumentation.AspNetCore.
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
        try
        {
            await _next(context);
        }
        finally
        {
            if (context.Response.StatusCode >= 400)
            {
                var route = ResolveRouteTemplate(context.GetEndpoint());
                _metrics.RecordHttpRequest(
                    context.Request.Method,
                    route,
                    context.Response.StatusCode);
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
