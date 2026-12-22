using System.Diagnostics;
using DotNetCore.CAP.Filter;
using DotNetCore.CAP.Messages;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Policies;

namespace EnterpriseAdmin.Api.Common.IntegrationEvents;

/// <summary>
/// Global CAP subscribe filter that automatically captures integration event consumption
/// into partitioned <c>log_system_events</c> (and <c>log_exceptions</c> on handler failure),
/// preserving the originating HTTP request's TraceId from CAP headers.
/// </summary>
internal sealed class CapEventLogSubscribeFilter(ILogPublisher? logPublisher = null) : SubscribeFilter
{
    private static readonly AsyncLocal<Stopwatch?> CurrentTimer = new();

    public override Task OnSubscribeExecutingAsync(ExecutingContext context)
    {
        CurrentTimer.Value = Stopwatch.StartNew();
        return Task.CompletedTask;
    }

    public override Task OnSubscribeExecutedAsync(ExecutedContext context)
    {
        var elapsedMs = StopTimer();
        if (logPublisher is null)
        {
            return Task.CompletedTask;
        }

        var (eventName, traceId, target, summary) = ExtractMetadata(context);
        logPublisher.Publish(new SystemEventLogEvent
        {
            TraceId = traceId,
            EventCategory = SystemEventCategories.IntegrationEvent,
            EventName = eventName,
            Direction = SystemEventDirections.Consumed,
            Status = SystemEventStatuses.Succeeded,
            DurationMs = elapsedMs,
            Target = target,
            Summary = summary,
            ActorName = "CAP"
        });
        return Task.CompletedTask;
    }

    public override Task OnSubscribeExceptionAsync(ExceptionContext context)
    {
        var elapsedMs = StopTimer();
        if (logPublisher is null)
        {
            return Task.CompletedTask;
        }

        var (eventName, traceId, target, summary) = ExtractMetadata(context);
        var ex = context.Exception;
        var errorCode = ex.GetType().Name;

        logPublisher.Publish(new SystemEventLogEvent
        {
            TraceId = traceId,
            EventCategory = SystemEventCategories.IntegrationEvent,
            EventName = eventName,
            Direction = SystemEventDirections.Consumed,
            Status = SystemEventStatuses.Failed,
            DurationMs = elapsedMs,
            Target = target,
            Summary = summary,
            ErrorCode = errorCode,
            ErrorMessage = ex.Message,
            ActorName = "CAP"
        });

        if (ExceptionDeduplicator.TryMarkCaptured(ex))
        {
            logPublisher.Publish(new ExceptionLogEvent
            {
                TraceId = traceId,
                Source = ExceptionSources.Cap,
                Severity = "Error",
                RequestPath = $"cap:{eventName}",
                ErrorCode = errorCode,
                ExceptionType = ex.GetType().FullName ?? ex.GetType().Name,
                Message = ex.Message,
                StackTrace = ex.ToString(),
                ActorName = "CAP"
            });
        }

        return Task.CompletedTask;
    }

    private static long? StopTimer()
    {
        var sw = CurrentTimer.Value;
        CurrentTimer.Value = null;
        if (sw is null) return null;
        sw.Stop();
        return sw.ElapsedMilliseconds;
    }

    private static (string EventName, string TraceId, string Target, string Summary) ExtractMetadata(FilterContext context)
    {
        var headers = context.DeliverMessage?.Headers;
        var eventName = (headers is not null && headers.TryGetValue(Headers.MessageName, out var name) && !string.IsNullOrWhiteSpace(name))
            ? name!
            : context.ConsumerDescriptor?.Attribute?.Name ?? "unknown";

        var messageId = headers is not null && headers.TryGetValue(Headers.MessageId, out var id) ? id : null;
        var traceId = headers is not null && headers.TryGetValue(IntegrationEventScope.CorrelationIdHeader, out var corr) && !string.IsNullOrWhiteSpace(corr)
            ? corr!
            : Activity.Current?.TraceId.ToString() ?? $"cap:{messageId ?? Guid.NewGuid().ToString("N")}";

        var consumerType = context.ConsumerDescriptor?.ImplTypeInfo?.Name;
        var methodName = context.ConsumerDescriptor?.MethodInfo?.Name;
        var group = context.ConsumerDescriptor?.Attribute?.Group;
        var target = !string.IsNullOrWhiteSpace(consumerType) && !string.IsNullOrWhiteSpace(methodName)
            ? $"{consumerType}.{methodName}"
            : group ?? "subscriber";

        var summary = messageId is not null
            ? $"messageId={messageId}{(group is not null ? $", group={group}" : string.Empty)}"
            : (group is not null ? $"group={group}" : "consumed");

        return (eventName, traceId, target, summary);
    }
}
