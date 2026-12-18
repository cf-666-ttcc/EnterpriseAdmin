using System.Diagnostics;
using DotNetCore.CAP;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using Microsoft.EntityFrameworkCore.Storage;

namespace EnterpriseAdmin.Api.Common.IntegrationEvents;

public interface IIntegrationEvent
{
    static abstract string EventName { get; }
}

public sealed record IntegrationEventContext(
    string EventName,
    string? MessageId,
    string? CorrelationId,
    string? TraceParent);

public interface IIntegrationEventSubscriber<in TEvent>
    where TEvent : IIntegrationEvent
{
    Task HandleAsync(TEvent message, IntegrationEventContext context, CancellationToken ct);
}

public interface IIntegrationEventBus
{
    Task SaveAndPublishAsync<TEvent>(
        AppDbContext db,
        TEvent integrationEvent,
        CancellationToken ct = default)
        where TEvent : IIntegrationEvent;

    Task SaveAndPublishAsync<TEvent>(
        AppDbContext db,
        TEvent integrationEvent,
        IDictionary<string, string?> headers,
        CancellationToken ct = default)
        where TEvent : IIntegrationEvent;

    Task<IDbContextTransaction?> BeginTransactionAsync(AppDbContext db, CancellationToken ct = default);

    Task PublishInTransactionAsync<TEvent>(
        TEvent integrationEvent,
        IDictionary<string, string?>? headers = null,
        CancellationToken ct = default)
        where TEvent : IIntegrationEvent;
}

public static class IntegrationEventScope
{
    public const string CorrelationIdHeader = "x-correlation-id";
    public const string TraceParentHeader = "x-trace-parent";

    public static IntegrationEventContext FromCapHeaders(string eventName, CapHeader headers) =>
        new(
            eventName,
            headers.TryGetValue(DotNetCore.CAP.Messages.Headers.MessageId, out var msgId) ? msgId : null,
            headers.TryGetValue(CorrelationIdHeader, out var corrId) ? corrId : null,
            headers.TryGetValue(TraceParentHeader, out var traceParent) ? traceParent : null);

    public static Activity? StartConsumerActivity(IntegrationEventContext context)
    {
        var activity = !string.IsNullOrWhiteSpace(context.TraceParent)
            && ActivityContext.TryParse(context.TraceParent, null, out var parent)
            ? AppMetrics.ActivitySource.StartActivity($"cap.consume {context.EventName}", ActivityKind.Consumer, parent)
            : AppMetrics.ActivitySource.StartActivity($"cap.consume {context.EventName}", ActivityKind.Consumer);

        if (activity is not null)
        {
            activity.SetTag("event.name", context.EventName);
            if (!string.IsNullOrWhiteSpace(context.MessageId))
            {
                activity.SetTag("messaging.message.id", context.MessageId);
            }
            if (!string.IsNullOrWhiteSpace(context.CorrelationId))
            {
                activity.SetTag("correlation.id", context.CorrelationId);
            }
        }

        return activity;
    }
}
