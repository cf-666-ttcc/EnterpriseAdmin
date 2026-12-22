using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Policies;

namespace EnterpriseAdmin.Api.Modules.Logging.Collectors;

/// <summary>
/// Captures unhandled or explicitly logged Error/Critical exceptions from any ILogger in the application
/// (background jobs, CAP consumers, SignalR hubs, services) with deduplication so exceptions already
/// recorded by GlobalExceptionHandler are never double-logged.
/// </summary>
public sealed class LoggerExceptionCaptureProvider(IServiceProvider serviceProvider) : ILoggerProvider
{
    private static readonly string[] IgnoredCategoryPrefixes =
    [
        "Microsoft.EntityFrameworkCore",
        "Npgsql",
        "EnterpriseAdmin.Api.Modules.Logging."
    ];

    private volatile bool _disposed;
    private ILogPublisher? _publisher;

    public ILogger CreateLogger(string categoryName) =>
        new CaptureLogger(categoryName, this);

    public void Dispose() => _disposed = true;

    private ILogPublisher? TryGetPublisher()
    {
        if (_disposed)
        {
            return null;
        }

        var existing = Volatile.Read(ref _publisher);
        if (existing is not null)
        {
            return existing;
        }

        try
        {
            var resolved = serviceProvider.GetService<ILogPublisher>();
            if (resolved is not null)
            {
                Volatile.Write(ref _publisher, resolved);
            }

            return resolved;
        }
        catch (ObjectDisposedException)
        {
            return null;
        }
    }

    private sealed class CaptureLogger(string categoryName, LoggerExceptionCaptureProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => !owner._disposed && logLevel >= LogLevel.Error;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (owner._disposed || logLevel < LogLevel.Error || exception is null)
            {
                return;
            }

            foreach (var prefix in IgnoredCategoryPrefixes)
            {
                if (categoryName.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return;
                }
            }

            var publisher = owner.TryGetPublisher();
            if (publisher is null)
            {
                return;
            }

            if (!ExceptionDeduplicator.TryMarkCaptured(exception))
            {
                return;
            }

            var message = formatter(state, exception);
            var source = categoryName.Contains("Hangfire", StringComparison.OrdinalIgnoreCase)
                         || categoryName.Contains(".Jobs.", StringComparison.OrdinalIgnoreCase)
                ? ExceptionSources.Hangfire
                : categoryName.Contains("Cap", StringComparison.OrdinalIgnoreCase)
                  || categoryName.Contains("IntegrationEvents", StringComparison.OrdinalIgnoreCase)
                    ? ExceptionSources.Cap
                    : ExceptionSources.System;

            publisher.Publish(new ExceptionLogEvent
            {
                Source = source,
                Severity = logLevel == LogLevel.Critical ? "Critical" : "Error",
                ExceptionType = exception.GetType().FullName ?? exception.GetType().Name,
                Message = string.IsNullOrWhiteSpace(message) ? exception.Message : message,
                StackTrace = exception.ToString()
            });
        }
    }
}
