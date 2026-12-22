using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Entities;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Policies;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace EnterpriseAdmin.Api.Modules.Logging.Collectors;

/// <summary>
/// Two-phase transaction-safe EF Core interceptor that automatically captures:
/// 1) DataChangeLog (Insert / Update / Delete / SoftDelete / Restore)
/// 2) FieldChangeLog (every changed property with masked before/after values)
/// 3) PermissionChangeLog (specialized audit trail for Roles, RolePermissionGrants, RoleMenus, UserRoles, MenuItems)
/// Zero phantom logs on rolled-back transactions; zero recursion on log tables.
/// </summary>
public sealed class EntityChangeLogInterceptor(ILogPublisher publisher)
    : SaveChangesInterceptor, IDbTransactionInterceptor
{
    private static readonly HashSet<string> ExcludedTableNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "monitoring_samples",
        "cap.published",
        "cap.received",
        "__EFMigrationsHistory"
    };

    private static readonly HashSet<string> IgnoredPropertyNames = new(StringComparer.Ordinal)
    {
        "RowVersion",
        "ConcurrencyStamp",
        "UpdatedAtUtc"
    };

    private readonly ConcurrentDictionary<Guid, List<PendingChange>> _savePending = new();
    // Keyed by exact DbTransaction instance via ConditionalWeakTable so an implicit rollback on
    // DbTransaction.Dispose() (without calling RollbackAsync) can never leak events into a later
    // transaction on the same DbContext and never retains memory after transaction disposal.
    private readonly ConditionalWeakTable<DbTransaction, List<ILogEvent>> _transactionPending = new();

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        CaptureChanges(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        CaptureChanges(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        FlushSavedChanges(eventData.Context);
        return base.SavedChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        FlushSavedChanges(eventData.Context);
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        if (eventData.Context is not null)
        {
            _savePending.TryRemove(eventData.Context.ContextId.InstanceId, out _);
        }
        base.SaveChangesFailed(eventData);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        if (eventData.Context is not null)
        {
            _savePending.TryRemove(eventData.Context.ContextId.InstanceId, out _);
        }
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    // ── IDbTransactionInterceptor (explicit transaction commit/rollback awareness) ──────

    // Npgsql pools and reuses a single NpgsqlTransaction instance per physical connection,
    // so clearing any stale buffer on TransactionStarted prevents events from an implicitly
    // rolled-back (disposed) transaction from ever leaking into a subsequent transaction.
    public DbTransaction TransactionStarted(DbConnection connection, TransactionEndEventData eventData, DbTransaction result)
    {
        _transactionPending.Remove(result);
        return result;
    }

    public ValueTask<DbTransaction> TransactionStartedAsync(
        DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    {
        _transactionPending.Remove(result);
        return ValueTask.FromResult(result);
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
    {
        if (_transactionPending.TryGetValue(transaction, out var events))
        {
            _transactionPending.Remove(transaction);
            foreach (var ev in events)
            {
                publisher.Publish(ev);
            }
        }
    }

    public Task TransactionCommittedAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        TransactionCommitted(transaction, eventData);
        return Task.CompletedTask;
    }

    public void TransactionRolledBack(DbTransaction transaction, TransactionEndEventData eventData)
    {
        _transactionPending.Remove(transaction);
    }

    public Task TransactionRolledBackAsync(
        DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        TransactionRolledBack(transaction, eventData);
        return Task.CompletedTask;
    }

    public void TransactionFailed(DbTransaction transaction, TransactionErrorEventData eventData)
    {
        _transactionPending.Remove(transaction);
    }

    public Task TransactionFailedAsync(
        DbTransaction transaction, TransactionErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        TransactionFailed(transaction, eventData);
        return Task.CompletedTask;
    }

    // ── Capture & Materialize ───────────────────────────────────────────────────────────

    private void CaptureChanges(DbContext? context)
    {
        if (context is null) return;

        var pending = new List<PendingChange>();
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            // Never log log tables (strict recursion prevention)
            if (entry.Entity is IPartitionedLogEntity)
            {
                continue;
            }

            var tableName = entry.Metadata.GetTableName() ?? entry.Metadata.ClrType.Name;
            if (ExcludedTableNames.Contains(tableName))
            {
                continue;
            }

            var entityType = entry.Metadata.ClrType.Name;
            var operation = DetermineOperation(entry);
            var isSecretSetting = IsSecretSystemSetting(entry);

            var fields = ExtractFieldChanges(entry, operation, isSecretSetting);
            if (operation == DataChangeOperations.Update && fields.Count == 0)
            {
                continue;
            }

            var permissionEvent = TryBuildPermissionChangeEvent(entry, operation);
            pending.Add(new PendingChange(entry, entityType, tableName, operation, fields, permissionEvent));
        }

        if (pending.Count > 0)
        {
            _savePending[context.ContextId.InstanceId] = pending;
        }
    }

    private void FlushSavedChanges(DbContext? context)
    {
        if (context is null) return;
        var ctxId = context.ContextId.InstanceId;
        if (!_savePending.TryRemove(ctxId, out var pending) || pending.Count == 0)
        {
            return;
        }

        var events = new List<ILogEvent>(pending.Count * 2);
        foreach (var item in pending)
        {
            var entityId = ExtractEntityKey(item.Entry);
            var summaryJson = SensitiveDataMasker.Truncate(
                JsonSerializer.Serialize(item.Fields.Select(f => new
                {
                    field = f.FieldName,
                    before = f.BeforeValue,
                    after = f.AfterValue
                })), 8000) ?? "[]";

            events.Add(new DataChangeLogEvent
            {
                EntityType = item.EntityType,
                TableName = item.TableName,
                EntityId = entityId,
                Operation = item.Operation,
                Fields = item.Fields,
                SummaryJson = summaryJson
            });

            if (item.PermissionEvent is not null)
            {
                if (string.IsNullOrEmpty(item.PermissionEvent.TargetId))
                {
                    item.PermissionEvent.TargetId = entityId;
                }
                events.Add(item.PermissionEvent);
            }
        }

        var currentTx = context.Database.CurrentTransaction?.GetDbTransaction();
        if (currentTx is not null)
        {
            var list = _transactionPending.GetOrCreateValue(currentTx);
            lock (list)
            {
                list.AddRange(events);
            }
        }
        else
        {
            foreach (var ev in events)
            {
                publisher.Publish(ev);
            }
        }
    }

    private static string DetermineOperation(EntityEntry entry)
    {
        if (entry.State == EntityState.Added) return DataChangeOperations.Insert;
        if (entry.State == EntityState.Deleted) return DataChangeOperations.Delete;

        // Detect ISoftDeletable transitions (IsDeleted: false->true = SoftDelete, true->false = Restore)
        if (entry.Entity is ISoftDeletable)
        {
            var prop = entry.Property(nameof(ISoftDeletable.IsDeleted));
            if (prop.IsModified && prop.OriginalValue is bool before && prop.CurrentValue is bool after)
            {
                if (!before && after) return DataChangeOperations.SoftDelete;
                if (before && !after) return DataChangeOperations.Restore;
            }
        }

        // Detect StoredFile soft-delete / restore via Status property ("Deleted" <-> "Active")
        var statusProp = entry.Properties.FirstOrDefault(p => p.Metadata.Name == "Status");
        if (statusProp is { IsModified: true })
        {
            var beforeStr = statusProp.OriginalValue?.ToString();
            var afterStr = statusProp.CurrentValue?.ToString();
            if (!string.Equals(beforeStr, "Deleted", StringComparison.OrdinalIgnoreCase)
                && string.Equals(afterStr, "Deleted", StringComparison.OrdinalIgnoreCase))
            {
                return DataChangeOperations.SoftDelete;
            }
            if (string.Equals(beforeStr, "Deleted", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(afterStr, "Deleted", StringComparison.OrdinalIgnoreCase))
            {
                return DataChangeOperations.Restore;
            }
        }

        return DataChangeOperations.Update;
    }

    private static bool IsSecretSystemSetting(EntityEntry entry)
    {
        var prop = entry.Properties.FirstOrDefault(p => p.Metadata.Name == "IsSecret");
        return prop?.CurrentValue is true || prop?.OriginalValue is true;
    }

    private static List<FieldChangeItem> ExtractFieldChanges(EntityEntry entry, string operation, bool isSecretSetting)
    {
        var fields = new List<FieldChangeItem>();
        foreach (var prop in entry.Properties)
        {
            var name = prop.Metadata.Name;
            if (IgnoredPropertyNames.Contains(name))
            {
                continue;
            }

            var isSensitive = SensitiveDataMasker.IsSensitiveKey(name)
                              || (isSecretSetting && string.Equals(name, "Value", StringComparison.Ordinal));

            if (operation == DataChangeOperations.Insert)
            {
                var after = FormatValue(prop.CurrentValue, isSensitive);
                if (after is not null)
                {
                    fields.Add(new FieldChangeItem { FieldName = name, AfterValue = after });
                }
            }
            else if (operation == DataChangeOperations.Delete)
            {
                var before = FormatValue(prop.OriginalValue, isSensitive);
                if (before is not null)
                {
                    fields.Add(new FieldChangeItem { FieldName = name, BeforeValue = before });
                }
            }
            else // Update / SoftDelete / Restore
            {
                if (!prop.IsModified) continue;
                var beforeRaw = prop.OriginalValue;
                var afterRaw = prop.CurrentValue;
                if (Equals(beforeRaw, afterRaw)) continue;

                fields.Add(new FieldChangeItem
                {
                    FieldName = name,
                    BeforeValue = FormatValue(beforeRaw, isSensitive),
                    AfterValue = FormatValue(afterRaw, isSensitive)
                });
            }
        }
        return fields;
    }

    private static PermissionChangeLogEvent? TryBuildPermissionChangeEvent(EntityEntry entry, string operation)
    {
        switch (entry.Entity)
        {
            case RolePermissionGrant grant:
                var scopeBefore = operation == DataChangeOperations.Insert
                    ? null
                    : $"{entry.Property(nameof(RolePermissionGrant.ScopeType)).OriginalValue}" +
                      $" (SubDept={entry.Property(nameof(RolePermissionGrant.IncludeSubDepartments)).OriginalValue})";
                var scopeAfter = operation == DataChangeOperations.Delete
                    ? null
                    : $"{grant.ScopeType} (SubDept={grant.IncludeSubDepartments})";
                return new PermissionChangeLogEvent
                {
                    ChangeCategory = PermissionChangeCategories.RoleGrant,
                    Operation = operation,
                    TargetType = "Role",
                    TargetId = grant.RoleId.ToString(),
                    PermissionCode = grant.PermissionCode,
                    ScopeBefore = scopeBefore,
                    ScopeAfter = scopeAfter,
                    BeforeJson = operation == DataChangeOperations.Insert ? null : SerializeOriginal(entry),
                    AfterJson = operation == DataChangeOperations.Delete ? null : SerializeCurrent(entry)
                };

            case RoleMenu rm:
                return new PermissionChangeLogEvent
                {
                    ChangeCategory = PermissionChangeCategories.RoleMenu,
                    Operation = operation,
                    TargetType = "Role",
                    TargetId = rm.RoleId.ToString(),
                    PermissionCode = rm.MenuItemId.ToString(),
                    BeforeJson = operation == DataChangeOperations.Insert ? null : SerializeOriginal(entry),
                    AfterJson = operation == DataChangeOperations.Delete ? null : SerializeCurrent(entry)
                };

            case IdentityUserRole<Guid> ur:
                return new PermissionChangeLogEvent
                {
                    ChangeCategory = PermissionChangeCategories.UserRole,
                    Operation = operation,
                    TargetType = "User",
                    TargetId = ur.UserId.ToString(),
                    PermissionCode = $"role:{ur.RoleId}",
                    BeforeJson = operation == DataChangeOperations.Insert ? null : SerializeOriginal(entry),
                    AfterJson = operation == DataChangeOperations.Delete ? null : SerializeCurrent(entry)
                };

            case ApplicationRole role:
                return new PermissionChangeLogEvent
                {
                    ChangeCategory = PermissionChangeCategories.RoleDefinition,
                    Operation = operation,
                    TargetType = "Role",
                    TargetId = role.Id.ToString(),
                    TargetName = role.Name,
                    BeforeJson = operation == DataChangeOperations.Insert ? null : SerializeOriginal(entry),
                    AfterJson = operation == DataChangeOperations.Delete ? null : SerializeCurrent(entry)
                };

            case MenuItem menu:
                return new PermissionChangeLogEvent
                {
                    ChangeCategory = PermissionChangeCategories.MenuDefinition,
                    Operation = operation,
                    TargetType = "Menu",
                    TargetId = menu.Id.ToString(),
                    TargetName = menu.Title,
                    PermissionCode = menu.PermissionCode,
                    BeforeJson = operation == DataChangeOperations.Insert ? null : SerializeOriginal(entry),
                    AfterJson = operation == DataChangeOperations.Delete ? null : SerializeCurrent(entry)
                };

            default:
                return null;
        }
    }

    private static string SerializeOriginal(EntityEntry entry)
    {
        var dict = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var p in entry.Properties)
        {
            if (IgnoredPropertyNames.Contains(p.Metadata.Name)) continue;
            dict[p.Metadata.Name] = FormatValue(p.OriginalValue, SensitiveDataMasker.IsSensitiveKey(p.Metadata.Name));
        }
        return SensitiveDataMasker.Truncate(JsonSerializer.Serialize(dict), 4000) ?? "{}";
    }

    private static string SerializeCurrent(EntityEntry entry)
    {
        var dict = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var p in entry.Properties)
        {
            if (IgnoredPropertyNames.Contains(p.Metadata.Name)) continue;
            dict[p.Metadata.Name] = FormatValue(p.CurrentValue, SensitiveDataMasker.IsSensitiveKey(p.Metadata.Name));
        }
        return SensitiveDataMasker.Truncate(JsonSerializer.Serialize(dict), 4000) ?? "{}";
    }

    private static string ExtractEntityKey(EntityEntry entry)
    {
        var pk = entry.Metadata.FindPrimaryKey();
        if (pk is null || pk.Properties.Count == 0)
        {
            return "unknown";
        }
        if (pk.Properties.Count == 1)
        {
            return entry.Property(pk.Properties[0].Name).CurrentValue?.ToString()
                ?? entry.Property(pk.Properties[0].Name).OriginalValue?.ToString()
                ?? "unknown";
        }
        return string.Join(":", pk.Properties.Select(p =>
            entry.Property(p.Name).CurrentValue?.ToString()
            ?? entry.Property(p.Name).OriginalValue?.ToString()
            ?? "?"));
    }

    private static string? FormatValue(object? value, bool isSensitive)
    {
        if (value is null) return null;
        if (isSensitive) return SensitiveDataMasker.Placeholder;
        if (value is byte[] bytes) return $"[bytes:{bytes.Length}]";
        if (value is DateTime dt) return dt.ToString("O", CultureInfo.InvariantCulture);
        if (value is DateTimeOffset dto) return dto.ToString("O", CultureInfo.InvariantCulture);

        var str = value.ToString();
        if (string.IsNullOrEmpty(str)) return str;
        return SensitiveDataMasker.MaskJsonOrText(str, 2000);
    }

    private sealed record PendingChange(
        EntityEntry Entry,
        string EntityType,
        string TableName,
        string Operation,
        List<FieldChangeItem> Fields,
        PermissionChangeLogEvent? PermissionEvent);
}
