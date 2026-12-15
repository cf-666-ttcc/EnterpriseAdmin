using System.Diagnostics;
using System.Text.Json;
using System.Threading.Channels;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

internal sealed class OutboxWriter(AppDbContext db, Channel<bool> wakeup) : IOutboxWriter
{
    public void Stage<T>(string eventType, T payload, DateTime utcNow) => db.OutboxMessages.Add(new OutboxMessage
    {
        Id = Guid.CreateVersion7(), EventType = eventType, PayloadJson = JsonSerializer.Serialize(payload),
        TraceParent = Activity.Current?.Id, CreatedAtUtc = utcNow, AvailableAtUtc = utcNow
    });

    public void NotifyCommitted() => wakeup.Writer.TryWrite(true);
}

internal sealed partial class OutboxDispatcherService(IServiceScopeFactory scopes, Channel<bool> wakeup,
    TimeProvider clock, IOptions<WorkerOptions> worker, ILogger<OutboxDispatcherService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var drain = new CancellationTokenSource();
        using var registration = stoppingToken.Register(() => drain.CancelAfter(TimeSpan.FromSeconds(worker.Value.ShutdownDrainSeconds)));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await DispatchNextAsync(drain.Token)) continue;
                using var poll = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                poll.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    await wakeup.Reader.ReadAsync(poll.Token);
                }
                catch (OperationCanceledException) when (poll.IsCancellationRequested)
                {
                    // Wake periodically for retries or messages persisted immediately before a restart.
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogDispatchFailed(logger, ex);
                await Task.Delay(TimeSpan.FromSeconds(2), clock, stoppingToken);
            }
        }
    }

    internal async Task<bool> DispatchNextAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var now = clock.GetUtcNow().UtcDateTime;
        var lease = now.AddSeconds(worker.Value.LeaseDurationSeconds);
        var rows = await db.OutboxMessages.FromSqlInterpolated($"""
            WITH next AS (
                SELECT "Id" FROM outbox_messages WHERE "ProcessedAtUtc" IS NULL AND "AvailableAtUtc" <= {now}
                ORDER BY "AvailableAtUtc", "Id" LIMIT 1 FOR UPDATE SKIP LOCKED
            )
            UPDATE outbox_messages m SET "LeaseToken" = gen_random_uuid(), "AvailableAtUtc" = {lease},
                "Attempts" = "Attempts" + 1 FROM next WHERE m."Id" = next."Id" RETURNING m.*
            """).ToListAsync(ct);
        if (rows.Count == 0) return false;

        var message = rows.Single();
        using var activity = AppMetrics.ActivitySource.StartActivity("outbox.dispatch", ActivityKind.Consumer, message.TraceParent);
        activity?.SetTag("event.type", message.EventType);
        var handler = scope.ServiceProvider.GetRequiredKeyedService<IOutboxHandler>(message.EventType);
        await handler.HandleAsync(message.PayloadJson, message.CreatedAtUtc, ct);
        message.ProcessedAtUtc = clock.GetUtcNow().UtcDateTime;
        // The handler only stages changes. A lost lease rolls them back with the completion marker.
        await db.SaveChangesAsync(ct);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox dispatch failed. Unfinished messages are retried after lease expiry.")]
    private static partial void LogDispatchFailed(ILogger logger, Exception exception);
}
