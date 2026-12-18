using System.Diagnostics;
using DotNetCore.CAP;
using EnterpriseAdmin.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace EnterpriseAdmin.Api.Common.IntegrationEvents;

internal sealed class CapIntegrationEventBus(ICapPublisher capPublisher) : IIntegrationEventBus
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
            return;
        }

        if (db.Database.CurrentTransaction is not null)
        {
            await db.SaveChangesAsync(ct);
            await capPublisher.PublishAsync(TEvent.EventName, integrationEvent, enriched, ct);
            return;
        }

        await using var transaction = db.Database.BeginTransaction(capPublisher, autoCommit: false);
        await db.SaveChangesAsync(ct);
        await capPublisher.PublishAsync(TEvent.EventName, integrationEvent, enriched, ct);
        await transaction.CommitAsync(ct);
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

    public Task PublishInTransactionAsync<TEvent>(
        TEvent integrationEvent,
        IDictionary<string, string?>? headers = null,
        CancellationToken ct = default)
        where TEvent : IIntegrationEvent =>
        capPublisher.PublishAsync(TEvent.EventName, integrationEvent, EnrichHeaders(headers), ct);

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
