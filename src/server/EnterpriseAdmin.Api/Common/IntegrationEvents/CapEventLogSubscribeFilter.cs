using System.Diagnostics;
using System.Globalization;
using DotNetCore.CAP.Filter;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;

namespace EnterpriseAdmin.Api.Common.IntegrationEvents;

/// <summary>
/// Records CAP integration event consumption outcomes and exceptions into EventLog and ExceptionLog.
/// </summary>
internal sealed class CapEventLogSubscribeFilter(
    IStructuredLogWriter logWriter,
    TimeProvider timeProvider) : SubscribeFilter
{
    private const string StartTickKey = "ea.cap.start_tick";

    public override Task OnSubscribeExecutingAsync(ExecutingContext context)
    {
        context.DeliverMessage.Headers[StartTickKey] = Stopwatch.GetTimestamp().ToString(CultureInfo.InvariantCulture);
        return Task.CompletedTask;
    }

    public override Task OnSubscribeExecutedAsync(ExecutedContext context)
    {
        var durationMs = ResolveDurationMs(context.DeliverMessage.Headers);
        var traceId = ResolveTraceId(context.DeliverMessage.Headers);
        var correlationId = context.DeliverMessage.Headers.TryGetValue(IntegrationEventScope.CorrelationIdHeader, out var corr) ? corr : null;

        logWriter.EnqueueEvent(new AppEventLog
        {
            Id = Guid.CreateVersion7(),
            EventType = EventLogTypes.IntegrationEvent,
            EventName = context.DeliverMessage.Headers.TryGetValue("cap-msg-name", out var name) && !string.IsNullOrWhiteSpace(name)
                ? name
                : context.ConsumerDescriptor.Attribute.Name,
            Direction = EventLogDirections.Consumed,
            SourceModule = ResolveModuleName(context.ConsumerDescriptor.ImplTypeInfo.FullName),
            HandlerName = $"{context.ConsumerDescriptor.ImplTypeInfo.Name}.{context.ConsumerDescriptor.MethodInfo.Name}",
            Status = EventLogStatuses.Succeeded,
            DurationMs = durationMs,
            PayloadJson = LogRedactor.SerializeRedactedPayload(context.DeliverMessage.Value, 4000),
            CorrelationId = correlationId,
            TraceId = traceId,
            CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime
        });

        return Task.CompletedTask;
    }

    public override Task OnSubscribeExceptionAsync(ExceptionContext context)
    {
        var durationMs = ResolveDurationMs(context.DeliverMessage.Headers);
        var traceId = ResolveTraceId(context.DeliverMessage.Headers);
        var correlationId = context.DeliverMessage.Headers.TryGetValue(IntegrationEventScope.CorrelationIdHeader, out var corr) ? corr : null;
        var eventName = context.DeliverMessage.Headers.TryGetValue("cap-msg-name", out var name) && !string.IsNullOrWhiteSpace(name)
            ? name
            : context.ConsumerDescriptor.Attribute.Name;
        var handlerName = $"{context.ConsumerDescriptor.ImplTypeInfo.Name}.{context.ConsumerDescriptor.MethodInfo.Name}";
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;

        logWriter.EnqueueEvent(new AppEventLog
        {
            Id = Guid.CreateVersion7(),
            EventType = EventLogTypes.IntegrationEvent,
            EventName = eventName,
            Direction = EventLogDirections.Consumed,
            SourceModule = ResolveModuleName(context.ConsumerDescriptor.ImplTypeInfo.FullName),
            HandlerName = handlerName,
            Status = EventLogStatuses.Failed,
            DurationMs = durationMs,
            PayloadJson = LogRedactor.SerializeRedactedPayload(context.DeliverMessage.Value, 4000),
            ErrorMessage = LogRedactor.Truncate(context.Exception.Message, 2000),
            CorrelationId = correlationId,
            TraceId = traceId,
            CreatedAtUtc = utcNow
        });

        StructuredExceptionTracker.MarkRecorded(context.Exception);
        logWriter.EnqueueException(new ExceptionLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            Source = ExceptionLogSources.Cap,
            Severity = "Error",
            RequestPath = $"{eventName} -> {handlerName}",
            ErrorCode = "CAP_SUBSCRIBE_ERROR",
            ExceptionType = context.Exception.GetType().FullName ?? context.Exception.GetType().Name,
            Message = context.Exception.Message,
            StackTrace = context.Exception.ToString(),
            ActorName = "CAP",
            CreatedAtUtc = utcNow
        });

        return Task.CompletedTask;
    }

    private static long? ResolveDurationMs(IDictionary<string, string?> headers)
    {
        if (headers.TryGetValue(StartTickKey, out var raw) && long.TryParse(raw, out var start))
        {
            return Math.Max(0, (long)Math.Round(Stopwatch.GetElapsedTime(start).TotalMilliseconds));
        }

        return null;
    }

    private static string ResolveTraceId(IDictionary<string, string?> headers)
    {
        if (headers.TryGetValue(IntegrationEventScope.CorrelationIdHeader, out var corr) && !string.IsNullOrWhiteSpace(corr))
        {
            return corr;
        }

        return Activity.Current?.TraceId.ToString() ?? string.Empty;
    }

    private static string? ResolveModuleName(string? fullTypeName)
    {
        if (string.IsNullOrWhiteSpace(fullTypeName)) return null;
        const string marker = ".Modules.";
        var idx = fullTypeName.IndexOf(marker, StringComparison.Ordinal);
        if (idx < 0) return null;
        var rest = fullTypeName[(idx + marker.Length)..];
        var dot = rest.IndexOf('.');
        return dot > 0 ? rest[..dot] : rest;
    }
}
