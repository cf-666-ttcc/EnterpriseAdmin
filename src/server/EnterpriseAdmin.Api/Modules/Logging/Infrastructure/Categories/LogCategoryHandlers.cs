using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Entities;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Partitioning;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Categories;

public sealed record LogCorrelationFilter(
    string? TraceId,
    Guid? UserId,
    Guid? SessionId,
    string? ClientIp,
    DateTime FromUtc,
    DateTime ToUtc,
    int PerCategoryLimit);

public sealed record CorrelatedLogItem(
    Guid Id,
    string Category,
    DateTime TimestampUtc,
    string Title,
    string Summary,
    string Status,
    string Severity,
    long? DurationMs,
    string TraceId,
    Guid? ActorId,
    string? ActorName,
    Guid? SessionId,
    string? ClientIp,
    string? IpLocation,
    string? DeviceSummary,
    string? TargetNodeKey,
    string? TargetNodeLabel,
    string? TargetNodeKind,
    string? EdgeLabel,
    object? Detail);

/// <summary>
/// Open/Closed extension point for each log category: handles EF staging, multi-dimensional
/// correlation queries, and partition-aware retention preview & cleanup.
/// Adding a new log category only requires registering a new ILogCategoryHandler in DI.
/// </summary>
public interface ILogCategoryHandler
{
    string CategoryKey { get; }
    string TableName { get; }
    string DisplayName { get; }

    bool CanHandle(ILogEvent logEvent);
    void Stage(AppDbContext db, ILogEvent logEvent);

    int GetRetentionDays(DataRetentionPolicySnapshot policy);

    Task<IReadOnlyList<CorrelatedLogItem>> QueryCorrelatedAsync(
        AppDbContext db,
        LogCorrelationFilter filter,
        CancellationToken ct);

    Task<DataRetentionTableSnapshot> PreviewRetentionAsync(
        AppDbContext db,
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        CancellationToken ct);

    Task<long> CleanupRetentionAsync(
        AppDbContext db,
        LogPartitionManager partitionManager,
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        int batchSize,
        int maxRowsPerTable,
        CancellationToken ct);
}

internal abstract class PartitionedCategoryHandlerBase<TEntity>(
    string categoryKey,
    string tableName,
    string displayName) : ILogCategoryHandler
    where TEntity : class, IPartitionedLogEntity
{
    public string CategoryKey { get; } = categoryKey;
    public string TableName { get; } = tableName;
    public string DisplayName { get; } = displayName;

    public abstract bool CanHandle(ILogEvent logEvent);
    public abstract void Stage(AppDbContext db, ILogEvent logEvent);
    public abstract int GetRetentionDays(DataRetentionPolicySnapshot policy);
    public abstract Task<IReadOnlyList<CorrelatedLogItem>> QueryCorrelatedAsync(
        AppDbContext db,
        LogCorrelationFilter filter,
        CancellationToken ct);

    protected abstract DbSet<TEntity> GetSet(AppDbContext db);

    public async Task<DataRetentionTableSnapshot> PreviewRetentionAsync(
        AppDbContext db,
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        CancellationToken ct)
    {
        var days = GetRetentionDays(policy);
        var cutoff = evaluatedAtUtc.AddDays(-days);
        var set = GetSet(db).AsNoTracking();
        var eligible = await set.LongCountAsync(x => x.CreatedAtUtc < cutoff, ct);
        var oldest = await set
            .OrderBy(x => x.CreatedAtUtc)
            .Select(x => (DateTime?)x.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

        return new DataRetentionTableSnapshot(TableName, DisplayName, days, cutoff, eligible, oldest);
    }

    public async Task<long> CleanupRetentionAsync(
        AppDbContext db,
        LogPartitionManager partitionManager,
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        int batchSize,
        int maxRowsPerTable,
        CancellationToken ct)
    {
        var days = GetRetentionDays(policy);
        var cutoff = evaluatedAtUtc.AddDays(-days);

        // 1. Instant zero-bloat DROP TABLE for fully expired monthly partitions on PostgreSQL
        var total = await partitionManager.DropExpiredPartitionsAsync(db, TableName, cutoff, ct);

        // 2. Precise batched delete for remaining boundary rows inside the cutoff month
        var set = GetSet(db);
        var relational = db.Database.IsRelational();
        long rowDeleted = 0;

        while (rowDeleted < maxRowsPerTable)
        {
            var take = (int)Math.Min(batchSize, maxRowsPerTable - rowDeleted);
            var keys = await set.AsNoTracking()
                .Where(x => x.CreatedAtUtc < cutoff)
                .OrderBy(x => x.CreatedAtUtc)
                .ThenBy(x => x.Id)
                .Take(take)
                .Select(x => new { x.Id, x.CreatedAtUtc })
                .ToListAsync(ct);

            if (keys.Count == 0)
            {
                break;
            }

            if (relational)
            {
                var ids = keys.Select(k => k.Id).ToArray();
                var affected = await set
                    .Where(x => x.CreatedAtUtc < cutoff && ids.Contains(x.Id))
                    .ExecuteDeleteAsync(ct);
                if (affected == 0) break;
                rowDeleted += affected;
            }
            else
            {
                var ids = keys.Select(k => k.Id).ToHashSet();
                var toRemove = await set.Where(x => x.CreatedAtUtc < cutoff && ids.Contains(x.Id)).ToListAsync(ct);
                if (toRemove.Count == 0) break;
                set.RemoveRange(toRemove);
                await db.SaveChangesAsync(ct);
                rowDeleted += toRemove.Count;
            }

            if (keys.Count < take)
            {
                break;
            }
        }

        return total + rowDeleted;
    }

    protected static string? FormatDevice(string? browser, string? os, string? deviceType)
    {
        if (string.IsNullOrWhiteSpace(browser) && string.IsNullOrWhiteSpace(os) && string.IsNullOrWhiteSpace(deviceType))
            return null;
        return $"{browser ?? "Unknown"} / {os ?? "Unknown"} ({deviceType ?? "Unknown"})";
    }
}

internal sealed class AccessLogCategoryHandler()
    : PartitionedCategoryHandlerBase<AccessLog>(LogCategoryKeys.Access, LogTableNames.Access, "访问日志")
{
    public override bool CanHandle(ILogEvent logEvent) => logEvent is AccessLogEvent;
    protected override DbSet<AccessLog> GetSet(AppDbContext db) => db.AccessLogs;
    public override int GetRetentionDays(DataRetentionPolicySnapshot policy) => Math.Max(3, policy.AccessLogRetentionDays);

    public override void Stage(AppDbContext db, ILogEvent logEvent)
    {
        var e = (AccessLogEvent)logEvent;
        db.AccessLogs.Add(new AccessLog
        {
            Id = e.Id,
            TraceId = e.TraceId,
            SpanId = e.SpanId,
            HttpMethod = e.HttpMethod,
            RequestPath = e.RequestPath,
            RouteTemplate = e.RouteTemplate,
            QueryString = e.QueryString,
            StatusCode = e.StatusCode,
            DurationMs = e.DurationMs,
            IsSlow = e.IsSlow,
            RequestBytes = e.RequestBytes,
            ResponseBytes = e.ResponseBytes,
            Referer = e.Referer,
            ActorId = e.ActorId,
            ActorName = e.ActorName,
            SessionId = e.SessionId,
            ClientIp = e.ClientIp,
            IpLocation = e.IpLocation,
            UserAgent = e.UserAgent,
            Browser = e.Browser,
            OperatingSystem = e.OperatingSystem,
            DeviceType = e.DeviceType,
            CreatedAtUtc = e.CreatedAtUtc
        });
    }

    public override async Task<IReadOnlyList<CorrelatedLogItem>> QueryCorrelatedAsync(
        AppDbContext db, LogCorrelationFilter f, CancellationToken ct)
    {
        var q = db.AccessLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= f.FromUtc && x.CreatedAtUtc <= f.ToUtc);
        if (!string.IsNullOrWhiteSpace(f.TraceId)) q = q.Where(x => x.TraceId == f.TraceId);
        if (f.UserId.HasValue) q = q.Where(x => x.ActorId == f.UserId.Value);
        if (f.SessionId.HasValue) q = q.Where(x => x.SessionId == f.SessionId.Value);
        if (!string.IsNullOrWhiteSpace(f.ClientIp)) q = q.Where(x => x.ClientIp == f.ClientIp);

        var rows = await q.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(f.PerCategoryLimit).ToListAsync(ct);
        return rows.Select(x => new CorrelatedLogItem(
            x.Id, CategoryKey, x.CreatedAtUtc,
            $"{x.HttpMethod} {x.RequestPath}",
            $"HTTP {x.StatusCode} · {x.DurationMs}ms{(x.IsSlow ? " (慢请求)" : string.Empty)}",
            x.StatusCode >= 500 ? "Error" : x.StatusCode >= 400 ? "Warning" : "Success",
            x.StatusCode >= 500 ? "Error" : x.StatusCode >= 400 || x.IsSlow ? "Warning" : "Info",
            x.DurationMs, x.TraceId, x.ActorId, x.ActorName, x.SessionId, x.ClientIp, x.IpLocation,
            FormatDevice(x.Browser, x.OperatingSystem, x.DeviceType),
            $"endpoint:{x.HttpMethod}:{x.RouteTemplate ?? x.RequestPath}",
            $"{x.HttpMethod} {x.RouteTemplate ?? x.RequestPath}",
            "Endpoint",
            $"HTTP {x.StatusCode}",
            x)).ToList();
    }
}

internal sealed class OperationLogCategoryHandler()
    : PartitionedCategoryHandlerBase<OperationLog>(LogCategoryKeys.Operations, LogTableNames.Operations, "操作日志")
{
    public override bool CanHandle(ILogEvent logEvent) => logEvent is OperationLogEvent;
    protected override DbSet<OperationLog> GetSet(AppDbContext db) => db.OperationLogs;
    public override int GetRetentionDays(DataRetentionPolicySnapshot policy) => Math.Max(30, policy.OperationLogRetentionDays);

    public override void Stage(AppDbContext db, ILogEvent logEvent)
    {
        var e = (OperationLogEvent)logEvent;
        db.OperationLogs.Add(new OperationLog
        {
            Id = e.Id,
            TraceId = e.TraceId,
            SpanId = e.SpanId,
            Action = e.Action,
            TitleKey = e.TitleKey,
            LocalizedTitle = e.LocalizedTitle,
            ModuleKey = e.ModuleKey,
            ResourceType = e.ResourceType,
            ResourceId = e.ResourceId,
            HttpMethod = e.HttpMethod,
            RequestPath = e.RequestPath,
            StatusCode = e.StatusCode,
            DurationMs = e.DurationMs,
            Outcome = e.Outcome,
            FailureCode = e.FailureCode,
            RequestSummary = e.RequestSummary,
            ActorId = e.ActorId,
            ActorName = e.ActorName,
            SessionId = e.SessionId,
            ClientIp = e.ClientIp,
            IpLocation = e.IpLocation,
            UserAgent = e.UserAgent,
            Browser = e.Browser,
            OperatingSystem = e.OperatingSystem,
            DeviceType = e.DeviceType,
            CreatedAtUtc = e.CreatedAtUtc
        });
    }

    public override async Task<IReadOnlyList<CorrelatedLogItem>> QueryCorrelatedAsync(
        AppDbContext db, LogCorrelationFilter f, CancellationToken ct)
    {
        var q = db.OperationLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= f.FromUtc && x.CreatedAtUtc <= f.ToUtc);
        if (!string.IsNullOrWhiteSpace(f.TraceId)) q = q.Where(x => x.TraceId == f.TraceId);
        if (f.UserId.HasValue) q = q.Where(x => x.ActorId == f.UserId.Value);
        if (f.SessionId.HasValue) q = q.Where(x => x.SessionId == f.SessionId.Value);
        if (!string.IsNullOrWhiteSpace(f.ClientIp)) q = q.Where(x => x.ClientIp == f.ClientIp);

        var rows = await q.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(f.PerCategoryLimit).ToListAsync(ct);
        return rows.Select(x => new CorrelatedLogItem(
            x.Id, CategoryKey, x.CreatedAtUtc,
            x.LocalizedTitle,
            $"{x.Action} · {x.ResourceType}{(x.ResourceId is not null ? $"#{x.ResourceId}" : string.Empty)} · {x.Outcome}",
            x.Outcome,
            x.Outcome == OperationOutcomes.Success ? "Info" : x.Outcome == OperationOutcomes.Denied ? "Warning" : "Error",
            x.DurationMs, x.TraceId, x.ActorId, x.ActorName, x.SessionId, x.ClientIp, x.IpLocation,
            FormatDevice(x.Browser, x.OperatingSystem, x.DeviceType),
            $"operation:{x.Action}",
            x.LocalizedTitle,
            "Operation",
            x.Outcome,
            x)).ToList();
    }
}

internal sealed class AuthLogCategoryHandler()
    : PartitionedCategoryHandlerBase<AuthLog>(LogCategoryKeys.Auth, LogTableNames.Auth, "登录日志")
{
    public override bool CanHandle(ILogEvent logEvent) => logEvent is AuthLogEvent;
    protected override DbSet<AuthLog> GetSet(AppDbContext db) => db.AuthLogs;
    public override int GetRetentionDays(DataRetentionPolicySnapshot policy) => Math.Max(30, policy.AuthLogRetentionDays);

    public override void Stage(AppDbContext db, ILogEvent logEvent)
    {
        var e = (AuthLogEvent)logEvent;
        db.AuthLogs.Add(new AuthLog
        {
            Id = e.Id,
            TraceId = e.TraceId,
            ActorId = e.ActorId,
            UserName = e.UserName,
            DisplayName = e.DisplayName ?? e.ActorName,
            EventType = e.EventType,
            IsSuccess = e.IsSuccess,
            FailureCode = e.FailureCode,
            Reason = e.Reason,
            SessionId = e.SessionId,
            ClientIp = e.ClientIp,
            IpLocation = e.IpLocation,
            UserAgent = e.UserAgent,
            Browser = e.Browser,
            OperatingSystem = e.OperatingSystem,
            DeviceType = e.DeviceType,
            CreatedAtUtc = e.CreatedAtUtc
        });
    }

    public override async Task<IReadOnlyList<CorrelatedLogItem>> QueryCorrelatedAsync(
        AppDbContext db, LogCorrelationFilter f, CancellationToken ct)
    {
        var q = db.AuthLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= f.FromUtc && x.CreatedAtUtc <= f.ToUtc);
        if (!string.IsNullOrWhiteSpace(f.TraceId)) q = q.Where(x => x.TraceId == f.TraceId);
        if (f.UserId.HasValue) q = q.Where(x => x.ActorId == f.UserId.Value);
        if (f.SessionId.HasValue) q = q.Where(x => x.SessionId == f.SessionId.Value);
        if (!string.IsNullOrWhiteSpace(f.ClientIp)) q = q.Where(x => x.ClientIp == f.ClientIp);

        var rows = await q.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(f.PerCategoryLimit).ToListAsync(ct);
        return rows.Select(x => new CorrelatedLogItem(
            x.Id, CategoryKey, x.CreatedAtUtc,
            $"{x.EventType} ({x.UserName})",
            x.IsSuccess ? $"认证成功 · {x.IpLocation ?? x.ClientIp}" : $"认证失败: {x.FailureCode ?? x.Reason}",
            x.IsSuccess ? "Success" : "Failed",
            x.IsSuccess ? "Info" : "Warning",
            null, x.TraceId, x.ActorId, x.DisplayName ?? x.UserName, x.SessionId, x.ClientIp, x.IpLocation,
            FormatDevice(x.Browser, x.OperatingSystem, x.DeviceType),
            $"auth:{x.EventType}",
            $"认证 · {x.EventType}",
            "Auth",
            x.IsSuccess ? "Success" : x.FailureCode ?? "Failed",
            x)).ToList();
    }
}

internal sealed class ExceptionLogCategoryHandler()
    : PartitionedCategoryHandlerBase<ExceptionLog>(LogCategoryKeys.Exceptions, LogTableNames.Exceptions, "异常日志")
{
    public override bool CanHandle(ILogEvent logEvent) => logEvent is ExceptionLogEvent;
    protected override DbSet<ExceptionLog> GetSet(AppDbContext db) => db.ExceptionLogs;
    public override int GetRetentionDays(DataRetentionPolicySnapshot policy) => Math.Max(7, policy.ExceptionLogRetentionDays);

    public override void Stage(AppDbContext db, ILogEvent logEvent)
    {
        var e = (ExceptionLogEvent)logEvent;
        db.ExceptionLogs.Add(new ExceptionLog
        {
            Id = e.Id,
            TraceId = e.TraceId,
            SpanId = e.SpanId,
            Source = e.Source,
            Severity = e.Severity,
            HttpMethod = e.HttpMethod,
            RequestPath = e.RequestPath,
            QueryString = e.QueryString,
            StatusCode = e.StatusCode,
            ErrorCode = e.ErrorCode,
            ExceptionType = e.ExceptionType,
            Message = e.Message,
            StackTrace = e.StackTrace,
            ActorId = e.ActorId,
            ActorName = e.ActorName,
            SessionId = e.SessionId,
            ClientIp = e.ClientIp,
            IpLocation = e.IpLocation,
            UserAgent = e.UserAgent,
            CreatedAtUtc = e.CreatedAtUtc
        });
    }

    public override async Task<IReadOnlyList<CorrelatedLogItem>> QueryCorrelatedAsync(
        AppDbContext db, LogCorrelationFilter f, CancellationToken ct)
    {
        var q = db.ExceptionLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= f.FromUtc && x.CreatedAtUtc <= f.ToUtc);
        if (!string.IsNullOrWhiteSpace(f.TraceId)) q = q.Where(x => x.TraceId == f.TraceId);
        if (f.UserId.HasValue) q = q.Where(x => x.ActorId == f.UserId.Value);
        if (f.SessionId.HasValue) q = q.Where(x => x.SessionId == f.SessionId.Value);
        if (!string.IsNullOrWhiteSpace(f.ClientIp)) q = q.Where(x => x.ClientIp == f.ClientIp);

        var rows = await q.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(f.PerCategoryLimit).ToListAsync(ct);
        return rows.Select(x => new CorrelatedLogItem(
            x.Id, CategoryKey, x.CreatedAtUtc,
            x.ExceptionType.Split('.').Last(),
            $"[{x.Source}] {x.Message}",
            "Error",
            x.Severity,
            null, x.TraceId, x.ActorId, x.ActorName, x.SessionId, x.ClientIp, x.IpLocation,
            null,
            $"exception:{x.ExceptionType.Split('.').Last()}",
            $"异常 · {x.ExceptionType.Split('.').Last()}",
            "Exception",
            x.ErrorCode ?? x.Source,
            x)).ToList();
    }
}

internal sealed class DataChangeLogCategoryHandler()
    : PartitionedCategoryHandlerBase<DataChangeLog>(LogCategoryKeys.DataChanges, LogTableNames.DataChanges, "数据变更日志")
{
    public override bool CanHandle(ILogEvent logEvent) => logEvent is DataChangeLogEvent;
    protected override DbSet<DataChangeLog> GetSet(AppDbContext db) => db.DataChangeLogs;
    public override int GetRetentionDays(DataRetentionPolicySnapshot policy) => Math.Max(7, policy.DataChangeLogRetentionDays);

    public override void Stage(AppDbContext db, ILogEvent logEvent)
    {
        var e = (DataChangeLogEvent)logEvent;
        db.DataChangeLogs.Add(new DataChangeLog
        {
            Id = e.Id,
            TraceId = e.TraceId,
            EntityType = e.EntityType,
            TableName = e.TableName,
            EntityId = e.EntityId,
            Operation = e.Operation,
            ChangedFieldCount = e.Fields.Count,
            SummaryJson = e.SummaryJson ?? "[]",
            ActorId = e.ActorId,
            ActorName = e.ActorName,
            SessionId = e.SessionId,
            ClientIp = e.ClientIp,
            CreatedAtUtc = e.CreatedAtUtc
        });

        // Normalize each changed field into log_field_changes in the same batch for fast per-field history queries
        foreach (var field in e.Fields)
        {
            db.FieldChangeLogs.Add(new FieldChangeLog
            {
                Id = Guid.CreateVersion7(),
                ChangeLogId = e.Id,
                TraceId = e.TraceId,
                EntityType = e.EntityType,
                TableName = e.TableName,
                EntityId = e.EntityId,
                Operation = e.Operation,
                FieldName = field.FieldName,
                FieldDisplayName = field.FieldDisplayName,
                BeforeValue = field.BeforeValue,
                AfterValue = field.AfterValue,
                ActorId = e.ActorId,
                ActorName = e.ActorName,
                SessionId = e.SessionId,
                ClientIp = e.ClientIp,
                CreatedAtUtc = e.CreatedAtUtc
            });
        }
    }

    public override async Task<IReadOnlyList<CorrelatedLogItem>> QueryCorrelatedAsync(
        AppDbContext db, LogCorrelationFilter f, CancellationToken ct)
    {
        var q = db.DataChangeLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= f.FromUtc && x.CreatedAtUtc <= f.ToUtc);
        if (!string.IsNullOrWhiteSpace(f.TraceId)) q = q.Where(x => x.TraceId == f.TraceId);
        if (f.UserId.HasValue) q = q.Where(x => x.ActorId == f.UserId.Value);
        if (f.SessionId.HasValue) q = q.Where(x => x.SessionId == f.SessionId.Value);
        if (!string.IsNullOrWhiteSpace(f.ClientIp)) q = q.Where(x => x.ClientIp == f.ClientIp);

        var rows = await q.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(f.PerCategoryLimit).ToListAsync(ct);
        return rows.Select(x => new CorrelatedLogItem(
            x.Id, CategoryKey, x.CreatedAtUtc,
            $"{x.Operation} {x.EntityType}",
            $"表 {x.TableName} · ID={x.EntityId} · {x.ChangedFieldCount} 字段变更",
            x.Operation,
            "Info",
            null, x.TraceId, x.ActorId, x.ActorName, x.SessionId, x.ClientIp, null, null,
            $"entity:{x.TableName}",
            $"表 · {x.TableName}",
            "Entity",
            x.Operation,
            x)).ToList();
    }
}

internal sealed class FieldChangeLogCategoryHandler()
    : PartitionedCategoryHandlerBase<FieldChangeLog>(LogCategoryKeys.FieldChanges, LogTableNames.FieldChanges, "字段变更历史")
{
    // Staged jointly by DataChangeLogCategoryHandler; this handler owns retention & independent correlation/partitioning.
    public override bool CanHandle(ILogEvent logEvent) => false;
    public override void Stage(AppDbContext db, ILogEvent logEvent) { }
    protected override DbSet<FieldChangeLog> GetSet(AppDbContext db) => db.FieldChangeLogs;
    public override int GetRetentionDays(DataRetentionPolicySnapshot policy) => Math.Max(7, policy.FieldChangeLogRetentionDays);

    public override Task<IReadOnlyList<CorrelatedLogItem>> QueryCorrelatedAsync(
        AppDbContext db, LogCorrelationFilter f, CancellationToken ct) =>
        // Field changes are represented under their parent DataChangeLog in correlation timeline to avoid N-fold noise.
        Task.FromResult<IReadOnlyList<CorrelatedLogItem>>([]);
}

internal sealed class PermissionChangeLogCategoryHandler()
    : PartitionedCategoryHandlerBase<PermissionChangeLog>(LogCategoryKeys.PermissionChanges, LogTableNames.PermissionChanges, "权限变更日志")
{
    public override bool CanHandle(ILogEvent logEvent) => logEvent is PermissionChangeLogEvent;
    protected override DbSet<PermissionChangeLog> GetSet(AppDbContext db) => db.PermissionChangeLogs;
    public override int GetRetentionDays(DataRetentionPolicySnapshot policy) => Math.Max(30, policy.PermissionChangeLogRetentionDays);

    public override void Stage(AppDbContext db, ILogEvent logEvent)
    {
        var e = (PermissionChangeLogEvent)logEvent;
        db.PermissionChangeLogs.Add(new PermissionChangeLog
        {
            Id = e.Id,
            TraceId = e.TraceId,
            ChangeCategory = e.ChangeCategory,
            Operation = e.Operation,
            TargetType = e.TargetType,
            TargetId = e.TargetId,
            TargetName = e.TargetName,
            PermissionCode = e.PermissionCode,
            ScopeBefore = e.ScopeBefore,
            ScopeAfter = e.ScopeAfter,
            BeforeJson = e.BeforeJson,
            AfterJson = e.AfterJson,
            ActorId = e.ActorId,
            ActorName = e.ActorName,
            SessionId = e.SessionId,
            ClientIp = e.ClientIp,
            CreatedAtUtc = e.CreatedAtUtc
        });
    }

    public override async Task<IReadOnlyList<CorrelatedLogItem>> QueryCorrelatedAsync(
        AppDbContext db, LogCorrelationFilter f, CancellationToken ct)
    {
        var q = db.PermissionChangeLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= f.FromUtc && x.CreatedAtUtc <= f.ToUtc);
        if (!string.IsNullOrWhiteSpace(f.TraceId)) q = q.Where(x => x.TraceId == f.TraceId);
        if (f.UserId.HasValue) q = q.Where(x => x.ActorId == f.UserId.Value);
        if (f.SessionId.HasValue) q = q.Where(x => x.SessionId == f.SessionId.Value);
        if (!string.IsNullOrWhiteSpace(f.ClientIp)) q = q.Where(x => x.ClientIp == f.ClientIp);

        var rows = await q.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(f.PerCategoryLimit).ToListAsync(ct);
        return rows.Select(x => new CorrelatedLogItem(
            x.Id, CategoryKey, x.CreatedAtUtc,
            $"权限变更 · {x.ChangeCategory} ({x.Operation})",
            $"{x.TargetType}#{x.TargetName ?? x.TargetId}{(x.PermissionCode is not null ? $" · {x.PermissionCode}" : string.Empty)}",
            x.Operation,
            "Warning",
            null, x.TraceId, x.ActorId, x.ActorName, x.SessionId, x.ClientIp, null, null,
            $"perm:{x.TargetType}",
            $"权限 · {x.TargetType}",
            "Permission",
            $"{x.ChangeCategory}:{x.Operation}",
            x)).ToList();
    }
}

internal sealed class PolicyHitLogCategoryHandler()
    : PartitionedCategoryHandlerBase<PolicyHitLog>(LogCategoryKeys.PolicyHits, LogTableNames.PolicyHits, "策略命中日志")
{
    public override bool CanHandle(ILogEvent logEvent) => logEvent is PolicyHitLogEvent;
    protected override DbSet<PolicyHitLog> GetSet(AppDbContext db) => db.PolicyHitLogs;
    public override int GetRetentionDays(DataRetentionPolicySnapshot policy) => Math.Max(7, policy.PolicyHitLogRetentionDays);

    public override void Stage(AppDbContext db, ILogEvent logEvent)
    {
        var e = (PolicyHitLogEvent)logEvent;
        db.PolicyHitLogs.Add(new PolicyHitLog
        {
            Id = e.Id,
            TraceId = e.TraceId,
            PolicyType = e.PolicyType,
            PolicyName = e.PolicyName,
            RequiredPermissions = e.RequiredPermissions,
            MatchedPermission = e.MatchedPermission,
            DataScopeType = e.DataScopeType,
            AllowedDepartmentCount = e.AllowedDepartmentCount,
            IncludeSelf = e.IncludeSelf,
            Decision = e.Decision,
            DenyReasonCode = e.DenyReasonCode,
            HttpMethod = e.HttpMethod,
            RequestPath = e.RequestPath,
            ResourceType = e.ResourceType,
            ResourceId = e.ResourceId,
            ActorId = e.ActorId,
            ActorName = e.ActorName,
            SessionId = e.SessionId,
            ClientIp = e.ClientIp,
            CreatedAtUtc = e.CreatedAtUtc
        });
    }

    public override async Task<IReadOnlyList<CorrelatedLogItem>> QueryCorrelatedAsync(
        AppDbContext db, LogCorrelationFilter f, CancellationToken ct)
    {
        var q = db.PolicyHitLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= f.FromUtc && x.CreatedAtUtc <= f.ToUtc);
        if (!string.IsNullOrWhiteSpace(f.TraceId)) q = q.Where(x => x.TraceId == f.TraceId);
        if (f.UserId.HasValue) q = q.Where(x => x.ActorId == f.UserId.Value);
        if (f.SessionId.HasValue) q = q.Where(x => x.SessionId == f.SessionId.Value);
        if (!string.IsNullOrWhiteSpace(f.ClientIp)) q = q.Where(x => x.ClientIp == f.ClientIp);

        var rows = await q.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(f.PerCategoryLimit).ToListAsync(ct);
        return rows.Select(x => new CorrelatedLogItem(
            x.Id, CategoryKey, x.CreatedAtUtc,
            $"策略 {x.PolicyType} · {x.Decision}",
            $"{x.PolicyName}{(x.DataScopeType is not null ? $" · 范围:{x.DataScopeType}" : string.Empty)}{(x.DenyReasonCode is not null ? $" · {x.DenyReasonCode}" : string.Empty)}",
            x.Decision,
            x.Decision == PolicyDecisions.Deny ? "Warning" : "Info",
            null, x.TraceId, x.ActorId, x.ActorName, x.SessionId, x.ClientIp, null, null,
            $"policy:{x.PolicyType}",
            $"策略 · {x.PolicyType}",
            "Policy",
            x.Decision,
            x)).ToList();
    }
}

internal sealed class OutboundHttpLogCategoryHandler()
    : PartitionedCategoryHandlerBase<OutboundHttpLog>(LogCategoryKeys.OutboundHttp, LogTableNames.OutboundHttp, "出站 HTTP 日志")
{
    public override bool CanHandle(ILogEvent logEvent) => logEvent is OutboundHttpLogEvent;
    protected override DbSet<OutboundHttpLog> GetSet(AppDbContext db) => db.OutboundHttpLogs;
    public override int GetRetentionDays(DataRetentionPolicySnapshot policy) => Math.Max(3, policy.OutboundHttpLogRetentionDays);

    public override void Stage(AppDbContext db, ILogEvent logEvent)
    {
        var e = (OutboundHttpLogEvent)logEvent;
        db.OutboundHttpLogs.Add(new OutboundHttpLog
        {
            Id = e.Id,
            TraceId = e.TraceId,
            SpanId = e.SpanId,
            ClientName = e.ClientName,
            HttpMethod = e.HttpMethod,
            TargetUrl = e.TargetUrl,
            TargetHost = e.TargetHost,
            StatusCode = e.StatusCode,
            IsSuccess = e.IsSuccess,
            DurationMs = e.DurationMs,
            RequestHeadersSummary = e.RequestHeadersSummary,
            RequestBodySummary = e.RequestBodySummary,
            ResponseBodySummary = e.ResponseBodySummary,
            ErrorType = e.ErrorType,
            ErrorMessage = e.ErrorMessage,
            ActorId = e.ActorId,
            ActorName = e.ActorName,
            SessionId = e.SessionId,
            ClientIp = e.ClientIp,
            CreatedAtUtc = e.CreatedAtUtc
        });
    }

    public override async Task<IReadOnlyList<CorrelatedLogItem>> QueryCorrelatedAsync(
        AppDbContext db, LogCorrelationFilter f, CancellationToken ct)
    {
        var q = db.OutboundHttpLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= f.FromUtc && x.CreatedAtUtc <= f.ToUtc);
        if (!string.IsNullOrWhiteSpace(f.TraceId)) q = q.Where(x => x.TraceId == f.TraceId);
        if (f.UserId.HasValue) q = q.Where(x => x.ActorId == f.UserId.Value);
        if (f.SessionId.HasValue) q = q.Where(x => x.SessionId == f.SessionId.Value);
        if (!string.IsNullOrWhiteSpace(f.ClientIp)) q = q.Where(x => x.ClientIp == f.ClientIp);

        var rows = await q.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(f.PerCategoryLimit).ToListAsync(ct);
        return rows.Select(x => new CorrelatedLogItem(
            x.Id, CategoryKey, x.CreatedAtUtc,
            $"出站 {x.HttpMethod} {x.TargetHost}",
            $"{(x.StatusCode.HasValue ? $"HTTP {x.StatusCode}" : x.ErrorType ?? "Error")} · {x.DurationMs}ms · {x.TargetUrl}",
            x.IsSuccess ? "Success" : "Failed",
            x.IsSuccess ? "Info" : "Error",
            x.DurationMs, x.TraceId, x.ActorId, x.ActorName, x.SessionId, x.ClientIp, null, null,
            $"outbound:{x.TargetHost}",
            $"外部服务 · {x.TargetHost}",
            "Outbound",
            x.StatusCode.HasValue ? $"{x.HttpMethod} {x.StatusCode}" : $"{x.HttpMethod} ERR",
            x)).ToList();
    }
}

internal sealed class SystemEventLogCategoryHandler()
    : PartitionedCategoryHandlerBase<SystemEventLog>(LogCategoryKeys.SystemEvents, LogTableNames.SystemEvents, "系统事件与消息日志")
{
    public override bool CanHandle(ILogEvent logEvent) => logEvent is SystemEventLogEvent;
    protected override DbSet<SystemEventLog> GetSet(AppDbContext db) => db.SystemEventLogs;
    public override int GetRetentionDays(DataRetentionPolicySnapshot policy) => Math.Max(7, policy.SystemEventLogRetentionDays);

    public override void Stage(AppDbContext db, ILogEvent logEvent)
    {
        var e = (SystemEventLogEvent)logEvent;
        db.SystemEventLogs.Add(new SystemEventLog
        {
            Id = e.Id,
            TraceId = e.TraceId,
            SpanId = e.SpanId,
            EventCategory = e.EventCategory,
            EventName = e.EventName,
            Direction = e.Direction,
            Status = e.Status,
            DurationMs = e.DurationMs,
            Target = e.Target,
            Summary = e.Summary,
            ErrorCode = e.ErrorCode,
            ErrorMessage = e.ErrorMessage,
            ActorId = e.ActorId,
            ActorName = e.ActorName,
            SessionId = e.SessionId,
            ClientIp = e.ClientIp,
            CreatedAtUtc = e.CreatedAtUtc
        });
    }

    public override async Task<IReadOnlyList<CorrelatedLogItem>> QueryCorrelatedAsync(
        AppDbContext db, LogCorrelationFilter f, CancellationToken ct)
    {
        var q = db.SystemEventLogs.AsNoTracking()
            .Where(x => x.CreatedAtUtc >= f.FromUtc && x.CreatedAtUtc <= f.ToUtc);
        if (!string.IsNullOrWhiteSpace(f.TraceId)) q = q.Where(x => x.TraceId == f.TraceId);
        if (f.UserId.HasValue) q = q.Where(x => x.ActorId == f.UserId.Value);
        if (f.SessionId.HasValue) q = q.Where(x => x.SessionId == f.SessionId.Value);
        if (!string.IsNullOrWhiteSpace(f.ClientIp)) q = q.Where(x => x.ClientIp == f.ClientIp);

        var rows = await q.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id).Take(f.PerCategoryLimit).ToListAsync(ct);
        return rows.Select(x =>
        {
            var isFailed = string.Equals(x.Status, SystemEventStatuses.Failed, StringComparison.OrdinalIgnoreCase);
            var durationPart = x.DurationMs.HasValue ? $" · {x.DurationMs.Value}ms" : string.Empty;
            var targetPart = !string.IsNullOrWhiteSpace(x.Target) ? $" · {x.Target}" : string.Empty;
            return new CorrelatedLogItem(
                x.Id, CategoryKey, x.CreatedAtUtc,
                $"[{x.EventCategory}] {x.EventName}",
                $"{x.Direction} · {x.Status}{durationPart}{targetPart}{(x.Summary is not null ? $" · {x.Summary}" : string.Empty)}",
                x.Status,
                isFailed ? "Error" : "Info",
                x.DurationMs, x.TraceId, x.ActorId, x.ActorName, x.SessionId, x.ClientIp, null, null,
                $"sysevent:{x.EventCategory}:{x.EventName}",
                $"{x.EventCategory} · {x.EventName}",
                "SystemEvent",
                $"{x.Direction}:{x.Status}",
                x);
        }).ToList();
    }
}
