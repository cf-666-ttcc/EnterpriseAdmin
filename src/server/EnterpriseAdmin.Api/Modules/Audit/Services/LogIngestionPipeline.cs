using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Threading.Channels;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Auth.Services;

namespace EnterpriseAdmin.Api.Modules.Audit.Services;

public interface ILogIngestionChannel
{
    bool Enqueue(object logEntity);
    int PendingCount { get; }
}

public static class StructuredLogContextKeys
{
    public const string FileLogRecorded = "__EnterpriseAdmin.FileLogRecorded";
}

public static class StructuredExceptionTracker
{
    private static readonly ConditionalWeakTable<Exception, object> Recorded = new();
    private static readonly object Marker = new();

    public static bool TryMarkRecorded(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (Recorded.TryGetValue(exception, out _))
        {
            return false;
        }

        Recorded.AddOrUpdate(exception, Marker);
        return true;
    }

    public static void MarkRecorded(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Recorded.AddOrUpdate(exception, Marker);
    }
}

public interface IStructuredLogWriter
{
    void EnqueueAudit(AuditEvent entry);
    void EnqueueException(ExceptionLog entry);
    Task WriteExceptionImmediateAsync(ExceptionLog entry, CancellationToken ct = default);
    void EnqueueDiff(DataDiffLog entry);
    void EnqueueRequest(RequestLog entry);
    void EnqueueMessage(MessageLog entry);
    void EnqueueEvent(AppEventLog entry);
    void EnqueueFile(FileLog entry);
}

/// <summary>
/// Bounded non-blocking channel for structured log records.
/// Never blocks business threads; drops newest records under saturation and increments AppMetrics.
/// </summary>
public sealed class LogIngestionChannel : ILogIngestionChannel
{
    public const int DefaultCapacity = 10_000;

    private readonly Channel<object> _channel;
    private readonly AppMetrics? _metrics;
    private int _pending;

    public LogIngestionChannel(AppMetrics? metrics = null, int capacity = DefaultCapacity)
    {
        _metrics = metrics;
        _channel = Channel.CreateBounded<object>(new BoundedChannelOptions(Math.Max(100, capacity))
        {
            // FullMode.Wait with non-blocking TryWrite guarantees TryWrite returns false when full
            // so dropped entries are accurately counted and never block producer threads.
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });
    }

    public ChannelReader<object> Reader => _channel.Reader;

    public int PendingCount => Math.Max(0, Volatile.Read(ref _pending));

    public bool Enqueue(object logEntity)
    {
        ArgumentNullException.ThrowIfNull(logEntity);
        var logKind = ResolveLogKind(logEntity);
        if (_channel.Writer.TryWrite(logEntity))
        {
            Interlocked.Increment(ref _pending);
            return true;
        }

        _metrics?.RecordLogDropped(logKind);
        return false;
    }

    internal void MarkDequeued(int count)
    {
        if (count > 0)
        {
            Interlocked.Add(ref _pending, -count);
        }
    }

    internal static string ResolveLogKind(object entity) => entity switch
    {
        AuditEvent => "audit",
        ExceptionLog => "exception",
        DataDiffLog => "diff",
        RequestLog => "request",
        MessageLog => "message",
        AppEventLog => "event",
        FileLog => "file",
        _ => "unknown"
    };
}

/// <summary>
/// Background batch persister draining LogIngestionQueue into PostgreSQL every 1s or 100 items,
/// with graceful shutdown flush and isolated failure handling so logging never crashes the app.
/// </summary>
public sealed partial class LogIngestionWorker(
    LogIngestionChannel queue,
    IServiceScopeFactory scopeFactory,
    ILogger<LogIngestionWorker> logger,
    AppMetrics? metrics = null) : BackgroundService
{
    public const int MaxBatchSize = 100;
    public static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var batch = new List<object>(MaxBatchSize);

        try
        {
            while (await queue.Reader.WaitToReadAsync(stoppingToken))
            {
                DrainAvailable(batch);
                if (batch.Count == 0)
                {
                    continue;
                }

                // Coalesce briefly when under low load to batch concurrent writes together.
                if (batch.Count < MaxBatchSize && !stoppingToken.IsCancellationRequested)
                {
                    try
                    {
                        await Task.Delay(FlushInterval, stoppingToken);
                    }
                    catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                    {
                    }

                    DrainAvailable(batch);
                }

                await PersistBatchSafeAsync(batch, CancellationToken.None);
                batch.Clear();
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown: flush remaining buffered entries before exiting.
            DrainAvailable(batch);
            if (batch.Count > 0)
            {
                await PersistBatchSafeAsync(batch, CancellationToken.None);
                batch.Clear();
            }
        }
    }

    internal async Task FlushOnceAsync(CancellationToken ct = default)
    {
        var batch = new List<object>(MaxBatchSize);
        while (true)
        {
            DrainAvailable(batch);
            if (batch.Count == 0)
            {
                break;
            }

            await PersistBatchSafeAsync(batch, ct);
            batch.Clear();
        }
    }

    private void DrainAvailable(List<object> batch)
    {
        var taken = 0;
        while (batch.Count < MaxBatchSize && queue.Reader.TryRead(out var item))
        {
            batch.Add(item);
            taken++;
        }

        queue.MarkDequeued(taken);
    }

    private async Task PersistBatchSafeAsync(List<object> batch, CancellationToken ct)
    {
        if (batch.Count == 0)
        {
            return;
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            foreach (var item in batch)
            {
                switch (item)
                {
                    case AuditEvent auditEvent:
                        db.AuditEvents.Add(auditEvent);
                        break;
                    case ExceptionLog exLog:
                        db.ExceptionLogs.Add(exLog);
                        break;
                    case DataDiffLog diffLog:
                        db.DataDiffLogs.Add(diffLog);
                        break;
                    case RequestLog reqLog:
                        db.RequestLogs.Add(reqLog);
                        break;
                    case MessageLog msgLog:
                        db.MessageLogs.Add(msgLog);
                        break;
                    case AppEventLog evtLog:
                        db.EventLogs.Add(evtLog);
                        break;
                    case FileLog fileLog:
                        db.FileLogs.Add(fileLog);
                        break;
                }
            }

            await db.SaveChangesAsync(ct);

            if (metrics is not null)
            {
                foreach (var group in batch.GroupBy(LogIngestionChannel.ResolveLogKind))
                {
                    metrics.RecordLogPersisted(group.Key, group.Count());
                }
            }
        }
        catch (Exception ex)
        {
            if (metrics is not null)
            {
                foreach (var group in batch.GroupBy(LogIngestionChannel.ResolveLogKind))
                {
                    metrics.RecordLogDropped(group.Key, group.Count());
                }
            }

            LogBatchPersistFailed(logger, batch.Count, ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to persist structured log batch ({Count} items). Entries were dropped to protect application availability.")]
    private static partial void LogBatchPersistFailed(ILogger logger, int count, Exception exception);
}

public sealed partial class StructuredLogWriter(
    ILogIngestionChannel queue,
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IHttpContextAccessor httpContextAccessor,
    ILogger<StructuredLogWriter> logger) : IStructuredLogWriter
{
    public void EnqueueAudit(AuditEvent entry)
    {
        if (entry.Id == Guid.Empty) entry.Id = Guid.CreateVersion7();
        if (entry.CreatedAtUtc == default) entry.CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        EnrichHttpContext(ref entry, (e, uid, name, ip, _, tid) =>
        {
            e.ActorId ??= uid;
            if (string.IsNullOrWhiteSpace(e.ActorName)) e.ActorName = name ?? string.Empty;
            e.ClientIp ??= ip;
            if (string.IsNullOrWhiteSpace(e.TraceId)) e.TraceId = tid;
        });

        entry.ActorName = LogRedactor.Truncate(entry.ActorName, 100) ?? string.Empty;
        entry.Action = LogRedactor.Truncate(entry.Action, 100) ?? string.Empty;
        entry.ResourceType = LogRedactor.Truncate(entry.ResourceType, 100) ?? string.Empty;
        entry.ResourceId = LogRedactor.Truncate(entry.ResourceId, 100);
        entry.Outcome = LogRedactor.Truncate(entry.Outcome, 50) ?? "Success";
        entry.TraceId = LogRedactor.Truncate(entry.TraceId, 128) ?? string.Empty;
        entry.ClientIp = LogRedactor.Truncate(entry.ClientIp, 64);
        entry.MetadataJson = LogRedactor.Truncate(entry.MetadataJson, 4000);
        queue.Enqueue(entry);
    }

    public void EnqueueException(ExceptionLog entry)
    {
        NormalizeException(entry);
        queue.Enqueue(entry);
    }

    public async Task WriteExceptionImmediateAsync(ExceptionLog entry, CancellationToken ct = default)
    {
        NormalizeException(entry);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ExceptionLogs.Add(entry);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            LogImmediateExceptionWriteFailed(logger, entry.TraceId, ex);
        }
    }

    public void EnqueueDiff(DataDiffLog entry)
    {
        if (entry.Id == Guid.Empty) entry.Id = Guid.CreateVersion7();
        if (entry.CreatedAtUtc == default) entry.CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        EnrichHttpContext(ref entry, (e, uid, name, ip, _, tid) =>
        {
            e.ActorId ??= uid;
            e.ActorName ??= name;
            e.ClientIp ??= ip;
            if (string.IsNullOrWhiteSpace(e.TraceId)) e.TraceId = tid;
        });
        entry.EntityType = LogRedactor.Truncate(entry.EntityType, 128) ?? string.Empty;
        entry.TableName = LogRedactor.Truncate(entry.TableName, 128) ?? string.Empty;
        entry.EntityId = LogRedactor.Truncate(entry.EntityId, 128) ?? string.Empty;
        entry.Operation = LogRedactor.Truncate(entry.Operation, 16) ?? DiffLogOperations.Update;
        entry.ChangesJson = LogRedactor.Truncate(entry.ChangesJson, 8000) ?? "[]";
        entry.ActorName = LogRedactor.Truncate(entry.ActorName, 100);
        entry.ClientIp = LogRedactor.Truncate(entry.ClientIp, 64);
        entry.TraceId = LogRedactor.Truncate(entry.TraceId, 128) ?? string.Empty;
        queue.Enqueue(entry);
    }

    public void EnqueueRequest(RequestLog entry)
    {
        if (entry.Id == Guid.Empty) entry.Id = Guid.CreateVersion7();
        if (entry.CreatedAtUtc == default) entry.CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (string.IsNullOrWhiteSpace(entry.Browser) && !string.IsNullOrWhiteSpace(entry.UserAgent))
        {
            var parsed = UserAgentParser.Parse(entry.UserAgent);
            entry.Browser = parsed.Browser;
            entry.OperatingSystem = parsed.OperatingSystem;
        }

        entry.TraceId = LogRedactor.Truncate(entry.TraceId, 128) ?? string.Empty;
        entry.HttpMethod = LogRedactor.Truncate(entry.HttpMethod, 16) ?? string.Empty;
        entry.RequestPath = LogRedactor.Truncate(entry.RequestPath, 512) ?? string.Empty;
        entry.RouteTemplate = LogRedactor.Truncate(entry.RouteTemplate, 256);
        entry.QueryString = LogRedactor.SanitizeQueryString(entry.QueryString, 1000);
        entry.ActorName = LogRedactor.Truncate(entry.ActorName, 100);
        entry.ClientIp = LogRedactor.Truncate(entry.ClientIp, 64);
        entry.UserAgent = LogRedactor.Truncate(entry.UserAgent, 512);
        entry.Browser = LogRedactor.Truncate(entry.Browser, 64);
        entry.OperatingSystem = LogRedactor.Truncate(entry.OperatingSystem, 64);
        queue.Enqueue(entry);
    }

    public void EnqueueMessage(MessageLog entry)
    {
        if (entry.Id == Guid.Empty) entry.Id = Guid.CreateVersion7();
        if (entry.CreatedAtUtc == default) entry.CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        EnrichHttpContext(ref entry, (e, _, _, _, _, tid) =>
        {
            if (string.IsNullOrWhiteSpace(e.TraceId)) e.TraceId = tid;
        });

        entry.Channel = LogRedactor.Truncate(entry.Channel, 32) ?? MessageLogChannels.InApp;
        entry.Category = LogRedactor.Truncate(entry.Category, 64) ?? "system";
        entry.EventKey = LogRedactor.Truncate(entry.EventKey, 160);
        entry.Title = LogRedactor.Truncate(entry.Title, 300) ?? string.Empty;
        entry.RecipientName = LogRedactor.Truncate(entry.RecipientName, 100);
        entry.RecipientTarget = LogRedactor.Truncate(entry.RecipientTarget, 160);
        entry.Status = LogRedactor.Truncate(entry.Status, 24) ?? MessageLogStatuses.Sent;
        entry.ErrorMessage = LogRedactor.Truncate(entry.ErrorMessage, 1000);
        entry.ReferenceType = LogRedactor.Truncate(entry.ReferenceType, 64);
        entry.ReferenceId = LogRedactor.Truncate(entry.ReferenceId, 128);
        entry.TraceId = LogRedactor.Truncate(entry.TraceId, 128) ?? string.Empty;
        queue.Enqueue(entry);
    }

    public void EnqueueEvent(AppEventLog entry)
    {
        if (entry.Id == Guid.Empty) entry.Id = Guid.CreateVersion7();
        if (entry.CreatedAtUtc == default) entry.CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        EnrichHttpContext(ref entry, (e, _, _, _, _, tid) =>
        {
            if (string.IsNullOrWhiteSpace(e.TraceId)) e.TraceId = tid;
        });

        entry.EventType = LogRedactor.Truncate(entry.EventType, 32) ?? EventLogTypes.IntegrationEvent;
        entry.EventName = LogRedactor.Truncate(entry.EventName, 160) ?? string.Empty;
        entry.Direction = LogRedactor.Truncate(entry.Direction, 24) ?? EventLogDirections.Published;
        entry.SourceModule = LogRedactor.Truncate(entry.SourceModule, 64);
        entry.HandlerName = LogRedactor.Truncate(entry.HandlerName, 200);
        entry.Status = LogRedactor.Truncate(entry.Status, 24) ?? EventLogStatuses.Succeeded;
        entry.PayloadJson = LogRedactor.Truncate(entry.PayloadJson, 4000);
        entry.ErrorMessage = LogRedactor.Truncate(entry.ErrorMessage, 2000);
        entry.CorrelationId = LogRedactor.Truncate(entry.CorrelationId, 128);
        entry.TraceId = LogRedactor.Truncate(entry.TraceId, 128) ?? string.Empty;
        queue.Enqueue(entry);
    }

    public void EnqueueFile(FileLog entry)
    {
        if (entry.Id == Guid.Empty) entry.Id = Guid.CreateVersion7();
        if (entry.CreatedAtUtc == default) entry.CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        EnrichHttpContext(ref entry, (e, uid, name, ip, ua, tid) =>
        {
            e.ActorId ??= uid;
            e.ActorName ??= name;
            e.ClientIp ??= ip;
            e.UserAgent ??= ua;
            if (string.IsNullOrWhiteSpace(e.TraceId)) e.TraceId = tid;
        });

        entry.OriginalFileName = LogRedactor.Truncate(entry.OriginalFileName, 260) ?? string.Empty;
        entry.StorageKey = LogRedactor.Truncate(entry.StorageKey, 260);
        entry.ContentType = LogRedactor.Truncate(entry.ContentType, 128);
        entry.Purpose = LogRedactor.Truncate(entry.Purpose, 64);
        entry.Action = LogRedactor.Truncate(entry.Action, 32) ?? FileLogActions.Upload;
        entry.Outcome = LogRedactor.Truncate(entry.Outcome, 24) ?? FileLogOutcomes.Success;
        entry.FailureCode = LogRedactor.Truncate(entry.FailureCode, 100);
        entry.ActorName = LogRedactor.Truncate(entry.ActorName, 100);
        entry.ClientIp = LogRedactor.Truncate(entry.ClientIp, 64);
        entry.UserAgent = LogRedactor.Truncate(entry.UserAgent, 512);
        entry.TraceId = LogRedactor.Truncate(entry.TraceId, 128) ?? string.Empty;
        if (httpContextAccessor.HttpContext is { } ctx)
        {
            ctx.Items[StructuredLogContextKeys.FileLogRecorded] = true;
        }
        queue.Enqueue(entry);
    }

    private void NormalizeException(ExceptionLog entry)
    {
        if (entry.Id == Guid.Empty) entry.Id = Guid.CreateVersion7();
        if (entry.CreatedAtUtc == default) entry.CreatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        EnrichHttpContext(ref entry, (e, uid, name, ip, ua, tid) =>
        {
            e.ActorId ??= uid;
            e.ActorName ??= name;
            e.ClientIp ??= ip;
            e.UserAgent ??= ua;
            if (string.IsNullOrWhiteSpace(e.TraceId)) e.TraceId = tid;
        });

        entry.TraceId = LogRedactor.Truncate(entry.TraceId, 128) ?? string.Empty;
        entry.Source = LogRedactor.Truncate(entry.Source, 32) ?? ExceptionLogSources.Http;
        entry.Severity = LogRedactor.Truncate(entry.Severity, 16) ?? "Error";
        entry.HttpMethod = LogRedactor.Truncate(entry.HttpMethod, 16);
        entry.RequestPath = LogRedactor.Truncate(entry.RequestPath, 512);
        entry.QueryString = LogRedactor.SanitizeQueryString(entry.QueryString, 1000);
        entry.ErrorCode = LogRedactor.Truncate(entry.ErrorCode, 100);
        entry.ExceptionType = LogRedactor.Truncate(entry.ExceptionType, 256) ?? "Exception";
        entry.Message = LogRedactor.Truncate(entry.Message, 2000) ?? string.Empty;
        entry.StackTrace = LogRedactor.Truncate(entry.StackTrace, 8000);
        entry.ActorName = LogRedactor.Truncate(entry.ActorName, 100);
        entry.ClientIp = LogRedactor.Truncate(entry.ClientIp, 64);
        entry.UserAgent = LogRedactor.Truncate(entry.UserAgent, 512);
    }

    private void EnrichHttpContext<T>(
        ref T entry,
        Action<T, Guid?, string?, string?, string?, string> apply)
    {
        var httpContext = httpContextAccessor.HttpContext;
        var traceId = !string.IsNullOrWhiteSpace(httpContext?.TraceIdentifier)
            ? httpContext!.TraceIdentifier
            : Activity.Current?.TraceId.ToString() ?? string.Empty;

        Guid? actorId = null;
        string? actorName = null;
        string? clientIp = null;
        string? userAgent = null;

        if (httpContext is not null)
        {
            if (httpContext.User.TryGetUserId(out var parsedId))
            {
                actorId = parsedId;
            }

            actorName = httpContext.User.FindFirst("display_name")?.Value
                ?? httpContext.User.FindFirst(ClaimTypes.Name)?.Value
                ?? httpContext.User.Identity?.Name;
            clientIp = ClientNetworkHelper.GetClientIp(httpContext);
            userAgent = httpContext.Request.Headers.UserAgent.ToString();
        }

        apply(entry, actorId, actorName, clientIp, userAgent, traceId);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to immediately persist ExceptionLog (TraceId={TraceId}).")]
    private static partial void LogImmediateExceptionWriteFailed(ILogger logger, string traceId, Exception exception);
}
