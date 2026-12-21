using System.Data.Common;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Files;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace EnterpriseAdmin.Api.Modules.Audit.Services;

public sealed record DataDiffFieldChange(string Field, string? Before, string? After);

/// <summary>
/// Captures field-level Before/After diffs for business and configuration entities,
/// and dispatches them to the async LogIngestionQueue strictly AFTER the enclosing
/// SaveChanges or DbTransaction commits (no phantom diffs on rollback, no recursion on log tables).
/// </summary>
public sealed class DataDiffSaveChangesInterceptor(
    ILogIngestionChannel queue,
    IHttpContextAccessor httpContextAccessor,
    TimeProvider timeProvider) : ISaveChangesInterceptor, IDbTransactionInterceptor
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly HashSet<Type> ExcludedLogEntityTypes =
    [
        typeof(AuditEvent),
        typeof(LoginLog),
        typeof(ExceptionLog),
        typeof(DataDiffLog),
        typeof(RequestLog),
        typeof(MessageLog),
        typeof(AppEventLog),
        typeof(FileLog)
    ];

    private static readonly HashSet<string> ExcludedTableNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "audit_events",
        "login_logs",
        "exception_logs",
        "diff_logs",
        "request_logs",
        "message_logs",
        "event_logs",
        "file_logs",
        "user_sessions",
        "notifications",
        "job_executions",
        "jobs"
    };

    private static readonly HashSet<string> ExcludedEntityTypeNames = new(StringComparer.Ordinal)
    {
        "UserSession",
        "Notification",
        "JobExecution",
        "BackgroundJob"
    };

    private static readonly HashSet<string> ExcludedPropertyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "PasswordHash",
        "SecurityStamp",
        "ConcurrencyStamp",
        "RowVersion",
        "AvatarRowVersion",
        "UpdatedAtUtc",
        "CreatedAtUtc",
        "LastActivityAtUtc",
        "NormalizedUserName",
        "NormalizedEmail",
        "NormalizedName"
    };

    private readonly ConditionalWeakTable<DbContext, List<object>> _savePending = new();
    private readonly ConditionalWeakTable<DbTransaction, List<object>> _txPending = new();

    private static volatile bool _enabled = true;

    /// <summary>
    /// Runtime switch updated from SecurityPolicySnapshot (defaults to true).
    /// </summary>
    public static bool Enabled
    {
        get => _enabled;
        set => _enabled = value;
    }

    public ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        CaptureDiffs(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        CaptureDiffs(eventData.Context);
        return result;
    }

    public ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        FlushSavePending(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        FlushSavePending(eventData.Context);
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

    public Task TransactionCommittedAsync(
        DbTransaction transaction,
        TransactionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        if (_txPending.Remove(transaction, out var items))
        {
            Dispatch(items);
        }

        return Task.CompletedTask;
    }

    public void TransactionCommitted(DbTransaction transaction, TransactionEndEventData eventData)
    {
        if (_txPending.Remove(transaction, out var items))
        {
            Dispatch(items);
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

    private void CaptureDiffs(DbContext? db)
    {
        if (db is null) return;
        _savePending.Remove(db);
        if (!Enabled) return;

        List<object>? pending = null;
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var (actorId, actorName, clientIp, traceId) = ResolveActorContext();

        foreach (var entry in db.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            var clrType = entry.Metadata.ClrType;
            var tableName = entry.Metadata.GetTableName() ?? clrType.Name;
            if (ExcludedLogEntityTypes.Contains(clrType)
                || ExcludedEntityTypeNames.Contains(clrType.Name)
                || ExcludedTableNames.Contains(tableName))
            {
                continue;
            }

            // Also exclude ASP.NET Identity token/login tables & CAP internal tables
            if (tableName.EndsWith("_logs", StringComparison.OrdinalIgnoreCase)
                || tableName.StartsWith("user_tokens", StringComparison.OrdinalIgnoreCase)
                || tableName.StartsWith("user_logins", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // Automatically emit FileLog entries for StoredFile soft-delete and restore transitions.
            if (entry.Entity is IStoredFileLifecycleSnapshot storedFile && entry.State == EntityState.Modified)
            {
                var statusProp = entry.Property(nameof(IStoredFileLifecycleSnapshot.Status));
                if (statusProp.IsModified)
                {
                    var prevStatus = statusProp.OriginalValue?.ToString();
                    var nextStatus = statusProp.CurrentValue?.ToString();
                    FileLog? fileLog = (prevStatus, nextStatus) switch
                    {
                        (_, "Deleted") when !string.Equals(prevStatus, "Deleted", StringComparison.OrdinalIgnoreCase) =>
                            BuildLifecycleFileLog(storedFile, FileLogActions.Delete, FileLogOutcomes.Success, null, actorId, actorName, clientIp, traceId, utcNow),
                        ("Deleted", "Active") =>
                            BuildLifecycleFileLog(storedFile, FileLogActions.Restore, FileLogOutcomes.Success, null, actorId, actorName, clientIp, traceId, utcNow),
                        ("Deleted", "Missing") =>
                            BuildLifecycleFileLog(storedFile, FileLogActions.Restore, FileLogOutcomes.Failed, "FILE_CONTENT_MISSING", actorId, actorName, clientIp, traceId, utcNow),
                        _ => null
                    };

                    if (fileLog is not null)
                    {
                        pending ??= [];
                        pending.Add(fileLog);
                    }
                }
            }

            var changes = BuildChanges(entry);
            if (changes.Count == 0)
            {
                continue;
            }

            var operation = entry.State switch
            {
                EntityState.Added => DiffLogOperations.Insert,
                EntityState.Deleted => DiffLogOperations.Delete,
                _ => DiffLogOperations.Update
            };

            var entityId = ResolveEntityId(entry);
            var changesJson = LogRedactor.Truncate(JsonSerializer.Serialize(changes, JsonOptions), 8000) ?? "[]";

            pending ??= [];
            pending.Add(new DataDiffLog
            {
                Id = Guid.CreateVersion7(),
                EntityType = LogRedactor.Truncate(clrType.Name, 128) ?? clrType.Name,
                TableName = LogRedactor.Truncate(tableName, 128) ?? tableName,
                EntityId = LogRedactor.Truncate(entityId, 128) ?? string.Empty,
                Operation = operation,
                ChangedFieldCount = changes.Count,
                ChangesJson = changesJson,
                ActorId = actorId,
                ActorName = LogRedactor.Truncate(actorName, 100),
                ClientIp = LogRedactor.Truncate(clientIp, 64),
                TraceId = LogRedactor.Truncate(traceId, 128) ?? string.Empty,
                CreatedAtUtc = utcNow
            });
        }

        if (pending is { Count: > 0 })
        {
            _savePending.Add(db, pending);
        }
    }

    private void FlushSavePending(DbContext? db)
    {
        if (db is null || !_savePending.Remove(db, out var items))
        {
            return;
        }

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

        Dispatch(items);
    }

    private void Dispatch(List<object> items)
    {
        foreach (var item in items)
        {
            queue.Enqueue(item);
        }
    }

    private static FileLog BuildLifecycleFileLog(
        IStoredFileLifecycleSnapshot file,
        string action,
        string outcome,
        string? failureCode,
        Guid? actorId,
        string? actorName,
        string? clientIp,
        string traceId,
        DateTime utcNow) => new()
    {
        Id = Guid.CreateVersion7(),
        FileId = file.Id,
        OriginalFileName = LogRedactor.Truncate(file.OriginalFileName, 260) ?? string.Empty,
        StorageKey = LogRedactor.Truncate(file.StorageKey, 260),
        ContentType = LogRedactor.Truncate(file.ContentType, 128),
        SizeBytes = file.SizeBytes,
        Purpose = LogRedactor.Truncate(file.Purpose, 64),
        Action = action,
        Outcome = outcome,
        FailureCode = failureCode,
        ActorId = actorId,
        ActorName = LogRedactor.Truncate(actorName, 100),
        ClientIp = LogRedactor.Truncate(clientIp, 64),
        TraceId = LogRedactor.Truncate(traceId, 128) ?? string.Empty,
        CreatedAtUtc = utcNow
    };

    private static List<DataDiffFieldChange> BuildChanges(EntityEntry entry)
    {
        var changes = new List<DataDiffFieldChange>();
        foreach (var prop in entry.Properties)
        {
            var propName = prop.Metadata.Name;
            if (prop.Metadata.IsPrimaryKey() && entry.State == EntityState.Modified)
            {
                continue;
            }

            if (ExcludedPropertyNames.Contains(propName) || LogRedactor.IsSensitiveKey(propName))
            {
                continue;
            }

            if (entry.State == EntityState.Added)
            {
                var after = FormatValue(prop.CurrentValue);
                if (after is not null)
                {
                    changes.Add(new DataDiffFieldChange(propName, null, after));
                }
            }
            else if (entry.State == EntityState.Deleted)
            {
                var before = FormatValue(prop.OriginalValue);
                if (before is not null)
                {
                    changes.Add(new DataDiffFieldChange(propName, before, null));
                }
            }
            else if (entry.State == EntityState.Modified && prop.IsModified)
            {
                var before = FormatValue(prop.OriginalValue);
                var after = FormatValue(prop.CurrentValue);
                if (!string.Equals(before, after, StringComparison.Ordinal))
                {
                    changes.Add(new DataDiffFieldChange(propName, before, after));
                }
            }
        }

        return changes;
    }

    private static string ResolveEntityId(EntityEntry entry)
    {
        var pk = entry.Metadata.FindPrimaryKey();
        if (pk is null || pk.Properties.Count == 0)
        {
            return string.Empty;
        }

        var values = pk.Properties
            .Select(p => entry.Property(p.Name).CurrentValue ?? entry.Property(p.Name).OriginalValue)
            .Select(v => v?.ToString() ?? string.Empty);

        return string.Join(":", values);
    }

    private static string? FormatValue(object? value)
    {
        if (value is null)
        {
            return null;
        }

        var text = value switch
        {
            DateTime dt => dt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            DateTimeOffset dto => dto.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            bool b => b ? "true" : "false",
            decimal d => d.ToString(CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString()
        };

        return LogRedactor.Truncate(text, 500);
    }

    private (Guid? ActorId, string? ActorName, string? ClientIp, string TraceId) ResolveActorContext()
    {
        var httpContext = httpContextAccessor.HttpContext;
        var traceId = !string.IsNullOrWhiteSpace(httpContext?.TraceIdentifier)
            ? httpContext!.TraceIdentifier
            : Activity.Current?.TraceId.ToString() ?? string.Empty;

        if (httpContext is null)
        {
            return (null, "System", null, traceId);
        }

        Guid? actorId = httpContext.User.TryGetUserId(out var parsedId) ? parsedId : null;
        var actorName = httpContext.User.FindFirst("display_name")?.Value
            ?? httpContext.User.FindFirst(ClaimTypes.Name)?.Value
            ?? httpContext.User.Identity?.Name;
        var clientIp = ClientNetworkHelper.GetClientIp(httpContext);
        return (actorId, actorName, clientIp, traceId);
    }
}
