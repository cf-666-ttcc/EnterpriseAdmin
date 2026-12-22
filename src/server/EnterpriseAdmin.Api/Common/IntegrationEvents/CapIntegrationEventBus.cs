using System.Diagnostics;
using DotNetCore.CAP;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace EnterpriseAdmin.Api.Common.IntegrationEvents;

internal sealed class CapIntegrationEventBus(
    ICapPublisher capPublisher,
    IHttpContextAccessor? httpContextAccessor = null,
    ILogPublisher? logPublisher = null) : IIntegrationEventBus
{
    public Task SaveAndPublishAsync<TEvent>(
        AppDbContext db,
        TEvent integrationEvent,
        CancellationToken ct = default)
        where TEvent : IIntegrationEvent =>
        SaveAndPublishAsync(db, integrationEvent, new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase), ct);

    public async Task SaveAndPublishAsync<TEvent>(
        AppDbContext db,
        TEvent integrationEvent,
        IDictionary<string, string?> headers,
        CancellationToken ct = default)
        where TEvent : IIntegrationEvent
    {
        var enriched = EnrichHeaders(headers);
        var sw = Stopwatch.StartNew();

        try
        {
            if (!db.Database.IsRelational())
            {
                await db.SaveChangesAsync(ct);
                await capPublisher.PublishAsync(TEvent.EventName, integrationEvent, enriched, ct);
            }
            else if (db.Database.CurrentTransaction is not null)
            {
                await db.SaveChangesAsync(ct);
                await capPublisher.PublishAsync(TEvent.EventName, integrationEvent, enriched, ct);
            }
            else
            {
                await using var transaction = db.Database.BeginTransaction(capPublisher, autoCommit: false);
                await db.SaveChangesAsync(ct);
                await capPublisher.PublishAsync(TEvent.EventName, integrationEvent, enriched, ct);
                await transaction.CommitAsync(ct);
            }

            sw.Stop();
            PublishSystemEvent(TEvent.EventName, enriched, sw.ElapsedMilliseconds, SystemEventStatuses.Succeeded, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            PublishSystemEvent(TEvent.EventName, enriched, sw.ElapsedMilliseconds, SystemEventStatuses.Failed, ex);
            throw;
        }
    }

    public Task<IDbContextTransaction?> BeginTransactionAsync(AppDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsRelational())
        {
            return Task.FromResult<IDbContextTransaction?>(null);
        }

        IDbContextTransaction transaction = db.Database.BeginTransaction(capPublisher, autoCommit: false);
        return Task.FromResult<IDbContextTransaction?>(transaction);
    }

    public async Task PublishInTransactionAsync<TEvent>(
        TEvent integrationEvent,
        IDictionary<string, string?>? headers = null,
        CancellationToken ct = default)
        where TEvent : IIntegrationEvent
    {
        var enriched = EnrichHeaders(headers);
        var sw = Stopwatch.StartNew();
        try
        {
            await capPublisher.PublishAsync(TEvent.EventName, integrationEvent, enriched, ct);
            sw.Stop();
            PublishSystemEvent(TEvent.EventName, enriched, sw.ElapsedMilliseconds, SystemEventStatuses.Succeeded, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            sw.Stop();
            PublishSystemEvent(TEvent.EventName, enriched, sw.ElapsedMilliseconds, SystemEventStatuses.Failed, ex);
            throw;
        }
    }

    private void PublishSystemEvent(
        string eventName,
        Dictionary<string, string?> headers,
        long elapsedMs,
        string status,
        Exception? exception)
    {
        if (logPublisher is null)
        {
            return;
        }

        headers.TryGetValue(IntegrationEventScope.CorrelationIdHeader, out var traceId);
        logPublisher.Publish(new SystemEventLogEvent
        {
            TraceId = traceId ?? string.Empty,
            EventCategory = SystemEventCategories.IntegrationEvent,
            EventName = eventName,
            Direction = SystemEventDirections.Published,
            Status = status,
            DurationMs = elapsedMs,
            Target = "outbox",
            Summary = status == SystemEventStatuses.Succeeded
                ? "已写入 CAP Outbox 并提交发布"
                : "发布集成事件失败",
            ErrorCode = exception?.GetType().Name,
            ErrorMessage = exception?.Message
        });
    }

    private Dictionary<string, string?> EnrichHeaders(IDictionary<string, string?>? headers)
    {
        var result = headers is null
            ? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string?>(headers, StringComparer.OrdinalIgnoreCase);

        var httpTraceId = httpContextAccessor?.HttpContext?.TraceIdentifier;
        var activity = Activity.Current;
        if (!result.ContainsKey(IntegrationEventScope.CorrelationIdHeader))
        {
            var resolvedTraceId = !string.IsNullOrWhiteSpace(httpTraceId)
                ? httpTraceId
                : activity?.TraceId.ToString();
            if (!string.IsNullOrWhiteSpace(resolvedTraceId))
            {
                result[IntegrationEventScope.CorrelationIdHeader] = resolvedTraceId;
            }
        }

        if (activity is not null
            && !result.ContainsKey(IntegrationEventScope.TraceParentHeader)
            && !string.IsNullOrWhiteSpace(activity.Id))
        {
            result[IntegrationEventScope.TraceParentHeader] = activity.Id;
        }

        return result;
    }
}
