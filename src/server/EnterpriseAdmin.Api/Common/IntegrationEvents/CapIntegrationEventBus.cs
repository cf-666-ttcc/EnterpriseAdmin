using System.Diagnostics;
using DotNetCore.CAP;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace EnterpriseAdmin.Api.Common.IntegrationEvents;

internal sealed class CapIntegrationEventBus(
    ICapPublisher capPublisher,
    IStructuredLogWriter? logWriter = null,
    TimeProvider? timeProvider = null) : IIntegrationEventBus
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

        if (!db.Database.IsRelational())
        {
            await db.SaveChangesAsync(ct);
            await capPublisher.PublishAsync(TEvent.EventName, integrationEvent, enriched, ct);
            RecordPublished(TEvent.EventName, integrationEvent, enriched);
            return;
        }

        if (db.Database.CurrentTransaction is not null)
        {
            await db.SaveChangesAsync(ct);
            await capPublisher.PublishAsync(TEvent.EventName, integrationEvent, enriched, ct);
            RecordPublished(TEvent.EventName, integrationEvent, enriched);
            return;
        }

        await using var transaction = db.Database.BeginTransaction(capPublisher, autoCommit: false);
        await db.SaveChangesAsync(ct);
        await capPublisher.PublishAsync(TEvent.EventName, integrationEvent, enriched, ct);
        await transaction.CommitAsync(ct);
        RecordPublished(TEvent.EventName, integrationEvent, enriched);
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
        await capPublisher.PublishAsync(TEvent.EventName, integrationEvent, enriched, ct);
        RecordPublished(TEvent.EventName, integrationEvent, enriched);
    }

    private void RecordPublished<TEvent>(string eventName, TEvent integrationEvent, Dictionary<string, string?> headers)
    {
        if (logWriter is null) return;
        headers.TryGetValue(IntegrationEventScope.CorrelationIdHeader, out var correlationId);
        var clock = timeProvider ?? TimeProvider.System;
        logWriter.EnqueueEvent(new AppEventLog
        {
            Id = Guid.CreateVersion7(),
            EventType = EventLogTypes.IntegrationEvent,
            EventName = eventName,
            Direction = EventLogDirections.Published,
            SourceModule = ResolveModuleName(typeof(TEvent).FullName),
            Status = EventLogStatuses.Succeeded,
            PayloadJson = LogRedactor.SerializeRedactedPayload(integrationEvent, 4000),
            CorrelationId = correlationId,
            TraceId = correlationId ?? Activity.Current?.TraceId.ToString() ?? string.Empty,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        });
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

    private static Dictionary<string, string?> EnrichHeaders(IDictionary<string, string?>? headers)
    {
        var result = headers is null
            ? new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string?>(headers, StringComparer.OrdinalIgnoreCase);

        var activity = Activity.Current;
        if (activity is not null)
        {
            if (!result.ContainsKey(IntegrationEventScope.TraceParentHeader) && !string.IsNullOrWhiteSpace(activity.Id))
            {
                result[IntegrationEventScope.TraceParentHeader] = activity.Id;
            }
            if (!result.ContainsKey(IntegrationEventScope.CorrelationIdHeader))
            {
                result[IntegrationEventScope.CorrelationIdHeader] = activity.TraceId.ToString();
            }
        }

        return result;
    }
}
