using System.Diagnostics;

namespace EnterpriseAdmin.Api.Common.Middleware;

/// <summary>
/// Propagates or generates a request correlation ID and attaches it to the response and logging scope.
/// </summary>
public sealed class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-Id";
    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[HeaderName].FirstOrDefault();
        var fallback = Activity.Current?.Id ?? context.TraceIdentifier;
        var correlationId = Normalize(incoming, fallback);

        context.TraceIdentifier = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (_logger.BeginScope(new Dictionary<string, object> { ["TraceId"] = correlationId }))
        {
            await _next(context);
        }
    }

    /// <summary>
    /// Accepts client-supplied correlation IDs only if they are non-empty, <= 128 chars,
    /// and composed solely of safe printable token characters (prevents header/log injection).
    /// </summary>
    public static string Normalize(string? incoming, string fallback)
    {
        if (string.IsNullOrWhiteSpace(incoming) || incoming.Length > 128)
        {
            return fallback;
        }

        foreach (var ch in incoming)
        {
            var isSafe = (ch >= 'a' && ch <= 'z')
                         || (ch >= 'A' && ch <= 'Z')
                         || (ch >= '0' && ch <= '9')
                         || ch is '-' or '_' or '.' or ':';
            if (!isSafe)
            {
                return fallback;
            }
        }

        return incoming;
    }
}
