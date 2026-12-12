using System.Diagnostics;
using EnterpriseAdmin.Api.Common.Observability;

namespace EnterpriseAdmin.Api.Common.Middleware;

/// <summary>
/// Records low-cardinality HTTP latency and error metrics after exception handling produces the final status code.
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
        var sw = Stopwatch.StartNew();
        try
        {
            await _next(context);
        }
        finally
        {
            sw.Stop();
            var route = context.GetEndpoint()?.DisplayName ?? "unmatched";
            _metrics.RecordHttpRequest(
                context.Request.Method,
                route,
                context.Response.StatusCode,
                sw.Elapsed.TotalMilliseconds);
        }
    }
}
