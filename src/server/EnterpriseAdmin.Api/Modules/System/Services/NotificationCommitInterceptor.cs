using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Realtime;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace EnterpriseAdmin.Api.Modules.System.Services;

internal sealed record PendingNotificationPush(
    Guid RecipientId,
    Guid NotificationId,
    string Title,
    string? MessageJson,
    string? LinkUrl,
    string EventKey,
    DateTime CreatedAtUtc);

public sealed record RealtimeNotificationPayload(
    Guid? NotificationId,
    string Title,
    string? MessageKey,
    Dictionary<string, string> MessageParams,
    string? LinkUrl,
    DateTime CreatedAtUtc);

/// <summary>
/// Automatically pushes newly staged inbox notifications over SignalR only after the enclosing
/// SaveChanges or explicit DbTransaction has committed, and records InApp MessageLog entries.
/// </summary>
public sealed class NotificationCommitInterceptor(
    IRealtimePublisher realtime,
    IStructuredLogWriter? logWriter = null) : ISaveChangesInterceptor, IDbTransactionInterceptor
{
    private readonly ConditionalWeakTable<DbContext, List<PendingNotificationPush>> _savePending = new();
    private readonly ConditionalWeakTable<DbTransaction, List<PendingNotificationPush>> _txPending = new();

    private void CaptureAddedNotifications(DbContext? db)
    {
        if (db is null) return;
        _savePending.Remove(db);

        List<PendingNotificationPush>? items = null;
        foreach (var entry in db.ChangeTracker.Entries<Notification>())
        {
            if (entry.State != EntityState.Added) continue;
            var n = entry.Entity;
            items ??= [];
            items.Add(new PendingNotificationPush(n.RecipientId, n.Id, n.Title, n.MessageJson, n.LinkUrl, n.EventKey ?? string.Empty, n.CreatedAtUtc));
        }

        if (items is { Count: > 0 })
        {
            _savePending.Add(db, items);
        }
    }

    public ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        CaptureAddedNotifications(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        CaptureAddedNotifications(eventData.Context);
        return result;
    }

    public async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        await FlushSavePendingAsync(eventData.Context, cancellationToken);
        return result;
    }

    public int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        FlushSavePendingAsync(eventData.Context, CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    public Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is not null) _savePending.Remove(eventData.Context);
        return Task.CompletedTask;
    }

    public void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        if (eventData.Context is not null) _savePending.Remove(eventData.Context);
    }

    public async Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        if (_txPending.Remove(transaction, out var items))
        {
            await DispatchAsync(items, cancellationToken);
        }
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
    {
        if (_txPending.Remove(transaction, out var items))
        {
            DispatchAsync(items, CancellationToken.None).GetAwaiter().GetResult();
        }
    }

    public Task TransactionRolledBackAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        _txPending.Remove(transaction, out _);
        return Task.CompletedTask;
    }

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData) =>
        _txPending.Remove(transaction, out _);

    public Task TransactionFailedAsync(
        TransactionErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Transaction is not null) _txPending.Remove(eventData.Transaction, out _);
        return Task.CompletedTask;
    }

    public void TransactionFailed(TransactionErrorEventData eventData)
    {
        if (eventData.Transaction is not null) _txPending.Remove(eventData.Transaction, out _);
    }

    private async Task FlushSavePendingAsync(DbContext? db, CancellationToken ct)
    {
        if (db is null || !_savePending.Remove(db, out var items)) return;
        if (db.Database.CurrentTransaction is { } tx)
        {
            var dbTx = tx.GetDbTransaction();
            var list = _txPending.GetOrCreateValue(dbTx);
            lock (list)
            {
                list.AddRange(items);
            }
            return;
        }

        await DispatchAsync(items, ct);
    }

    private async Task DispatchAsync(List<PendingNotificationPush> items, CancellationToken ct)
    {
        if (items.Count == 0) return;

        foreach (var group in items.GroupBy(i => (i.Title, i.MessageJson, i.LinkUrl, i.EventKey, i.CreatedAtUtc)))
        {
            var message = group.Key.MessageJson is null
                ? null
                : JsonSerializer.Deserialize<NotificationMessage>(group.Key.MessageJson);
            var recipients = group.Select(g => g.RecipientId).Distinct().ToList();
            var notificationId = recipients.Count == 1 ? group.First().NotificationId : (Guid?)null;
            var payload = new RealtimeNotificationPayload(
                notificationId,
                group.Key.Title,
                message?.Key,
                message?.Parameters ?? [],
                group.Key.LinkUrl,
                group.Key.CreatedAtUtc);

            await realtime.PublishToUsersAsync(recipients, RealtimeChannels.Notifications, "received", payload, ct);

            if (logWriter is not null)
            {
                var isAnnouncement = group.Key.EventKey.StartsWith("announcement:", StringComparison.OrdinalIgnoreCase);
                var channel = isAnnouncement ? MessageLogChannels.Announcement : MessageLogChannels.InApp;
                var category = ResolveCategory(group.Key.EventKey);
                var titleText = !string.IsNullOrWhiteSpace(group.Key.Title)
                    ? group.Key.Title
                    : message?.Key ?? group.Key.EventKey;

                foreach (var item in group)
                {
                    logWriter.EnqueueMessage(new MessageLog
                    {
                        Id = Guid.CreateVersion7(),
                        Channel = channel,
                        Category = category,
                        EventKey = item.EventKey,
                        Title = titleText,
                        RecipientId = item.RecipientId,
                        RecipientTarget = $"user:{item.RecipientId:D}",
                        Status = MessageLogStatuses.Sent,
                        ReferenceType = "Notification",
                        ReferenceId = item.NotificationId.ToString(),
                        CreatedAtUtc = item.CreatedAtUtc
                    });
                }
            }
        }
    }

    private static string ResolveCategory(string eventKey)
    {
        if (string.IsNullOrWhiteSpace(eventKey)) return "system";
        var sep = eventKey.IndexOfAny([':', '.']);
        return sep > 0 ? eventKey[..sep] : eventKey;
    }
}
