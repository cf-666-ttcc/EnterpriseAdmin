using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Audit.Entities;

namespace EnterpriseAdmin.Api.Modules.Audit.Services;

/// <summary>
/// Captures any Error/Critical log call carrying an Exception across the entire application
/// (including custom BackgroundServices and caught-and-logged errors) into exception_logs,
/// deduplicating exceptions already captured by GlobalExceptionHandler, Hangfire, or CAP filters.
/// Deliberately avoids injecting ILogger to prevent DI circular dependencies.
/// </summary>
public sealed class ExceptionLogLoggerProvider(
    ILogIngestionChannel channel,
    IHttpContextAccessor httpContextAccessor,
    TimeProvider timeProvider) : ILoggerProvider
{
    private static readonly AsyncLocal<bool> ReentrancyGuard = new();

    private static readonly string[] ExcludedCategoryPrefixes =
    [
        "EnterpriseAdmin.Api.Modules.Audit.Services.LogIngestionWorker",
        "EnterpriseAdmin.Api.Modules.Audit.Services.StructuredLogWriter",
        "Microsoft.EntityFrameworkCore"
    ];

    private readonly ConcurrentDictionary<string, ExceptionCapturingLogger> _loggers = new(StringComparer.Ordinal);

    public ILogger CreateLogger(string categoryName) =>
        _loggers.GetOrAdd(categoryName, name => new ExceptionCapturingLogger(name, channel, httpContextAccessor, timeProvider));

    public void Dispose() => _loggers.Clear();

    private sealed class ExceptionCapturingLogger(
        string categoryName,
        ILogIngestionChannel channel,
        IHttpContextAccessor httpContextAccessor,
        TimeProvider timeProvider) : ILogger
    {
        private readonly bool _isExcluded = IsExcludedCategory(categoryName);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => !_isExcluded && logLevel >= LogLevel.Error;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (_isExcluded || logLevel < LogLevel.Error || exception is null || ReentrancyGuard.Value)
            {
                return;
            }

            if (!StructuredExceptionTracker.TryMarkRecorded(exception))
            {
                return;
            }

            ReentrancyGuard.Value = true;
            try
            {
                var httpContext = httpContextAccessor.HttpContext;
                var traceId = !string.IsNullOrWhiteSpace(httpContext?.TraceIdentifier)
                    ? httpContext!.TraceIdentifier
                    : Activity.Current?.TraceId.ToString() ?? string.Empty;

                Guid? actorId = httpContext is not null && httpContext.User.TryGetUserId(out var parsedId)
                    ? parsedId
                    : null;
                var actorName = httpContext?.User.FindFirst("display_name")?.Value
                    ?? httpContext?.User.FindFirst(ClaimTypes.Name)?.Value
                    ?? httpContext?.User.Identity?.Name;

                var formatted = formatter(state, exception);
                var message = !string.IsNullOrWhiteSpace(formatted) ? formatted : exception.Message;

                channel.Enqueue(new ExceptionLog
                {
                    Id = Guid.CreateVersion7(),
                    TraceId = LogRedactor.Truncate(traceId, 128) ?? string.Empty,
                    Source = httpContext is not null ? ExceptionLogSources.Http : ExceptionLogSources.System,
                    Severity = logLevel >= LogLevel.Critical ? "Critical" : "Error",
                    HttpMethod = LogRedactor.Truncate(httpContext?.Request.Method, 16),
                    RequestPath = LogRedactor.Truncate(httpContext?.Request.Path.Value ?? categoryName, 512),
                    QueryString = LogRedactor.SanitizeQueryString(httpContext?.Request.QueryString.Value, 1000),
                    ErrorCode = LogRedactor.Truncate(eventId.Name, 100),
                    ExceptionType = LogRedactor.Truncate(exception.GetType().FullName ?? exception.GetType().Name, 256) ?? "Exception",
                    Message = LogRedactor.Truncate(message, 2000) ?? string.Empty,
                    StackTrace = LogRedactor.Truncate(exception.ToString(), 8000),
                    ActorId = actorId,
                    ActorName = LogRedactor.Truncate(actorName, 100),
                    ClientIp = httpContext is not null ? LogRedactor.Truncate(ClientNetworkHelper.GetClientIp(httpContext), 64) : null,
                    UserAgent = LogRedactor.Truncate(httpContext?.Request.Headers.UserAgent.ToString(), 512),
                    CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime
                });
            }
            catch
            {
                // Logging provider must never throw back into caller code.
            }
            finally
            {
                ReentrancyGuard.Value = false;
            }
        }

        private static bool IsExcludedCategory(string category)
        {
            foreach (var prefix in ExcludedCategoryPrefixes)
            {
                if (category.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
