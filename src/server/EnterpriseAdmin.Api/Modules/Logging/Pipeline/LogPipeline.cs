using System.Threading.Channels;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;

namespace EnterpriseAdmin.Api.Modules.Logging.Pipeline;

/// <summary>
/// Bounded non-blocking ingestion buffer (capacity 10,000).
/// Under saturation, drops excess events and increments OpenTelemetry counters rather than blocking request threads.
/// </summary>
public sealed class LogIngestionChannel(AppMetrics metrics, int capacity = 10_000)
{
    private readonly Channel<ILogEvent> _channel = Channel.CreateBounded<ILogEvent>(
        new BoundedChannelOptions(capacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait
        });

    public ChannelReader<ILogEvent> Reader => _channel.Reader;

    public bool TryEnqueue(ILogEvent logEvent)
    {
        if (_channel.Writer.TryWrite(logEvent))
        {
            return true;
        }

        metrics.RecordLogDropped(logEvent.Category);
        return false;
    }

    public void Complete() => _channel.Writer.TryComplete();
}

/// <summary>
/// Pluggable pipeline: Enrich -> Filter -> Redact -> (Async BoundedChannel | Immediate Sink).
/// Intentionally does not depend on ILoggerFactory or eager ILogSink instances in its constructor
/// so ILoggerProvider collectors (e.g., LoggerExceptionCaptureProvider) can inject ILogPublisher without circular DI dependencies.
/// </summary>
public sealed class LogPipeline : ILogPublisher
{
    private readonly IReadOnlyList<ILogEnricher> _enrichers;
    private readonly IReadOnlyList<ILogFilter> _filters;
    private readonly IReadOnlyList<ILogRedactor> _redactors;
    private readonly IServiceProvider _serviceProvider;
    private readonly LogIngestionChannel _channel;
    private readonly AppMetrics _metrics;
    private IReadOnlyList<ILogSink>? _cachedSinks;

    public LogPipeline(
        IEnumerable<ILogEnricher> enrichers,
        IEnumerable<ILogFilter> filters,
        IEnumerable<ILogRedactor> redactors,
        IServiceProvider serviceProvider,
        LogIngestionChannel channel,
        AppMetrics metrics)
    {
        _enrichers = enrichers.OrderBy(e => e.Order).ToArray();
        _filters = filters.OrderBy(f => f.Order).ToArray();
        _redactors = redactors.OrderBy(r => r.Order).ToArray();
        _serviceProvider = serviceProvider;
        _channel = channel;
        _metrics = metrics;
    }

    public void Publish(ILogEvent logEvent)
    {
        if (!PrepareEvent(logEvent))
        {
            return;
        }

        _channel.TryEnqueue(logEvent);
    }

    public async Task PublishImmediateAsync(ILogEvent logEvent, CancellationToken ct = default)
    {
        if (!PrepareEvent(logEvent))
        {
            return;
        }

        var sinks = _cachedSinks ??= _serviceProvider.GetServices<ILogSink>().ToArray();
        foreach (var sink in sinks)
        {
            try
            {
                await sink.WriteImmediateAsync(logEvent, ct);
                _metrics.RecordLogPersisted(logEvent.Category);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _metrics.RecordLogDropped(logEvent.Category);
            }
        }
    }

    private bool PrepareEvent(ILogEvent logEvent)
    {
        try
        {
            foreach (var enricher in _enrichers)
            {
                enricher.Enrich(logEvent);
            }

            foreach (var filter in _filters)
            {
                if (!filter.ShouldCapture(logEvent))
                {
                    return false;
                }
            }

            foreach (var redactor in _redactors)
            {
                redactor.Redact(logEvent);
            }

            return true;
        }
        catch (Exception)
        {
            _metrics.RecordLogDropped(logEvent.Category);
            return false;
        }
    }
}

/// <summary>
/// Background batch flusher: persists up to 200 log events per batch or every 1 second,
/// draining remaining buffered items on graceful shutdown.
/// </summary>
public sealed partial class LogIngestionWorker(
    LogIngestionChannel channel,
    IEnumerable<ILogSink> sinks,
    AppMetrics metrics,
    ILogger<LogIngestionWorker> logger) : BackgroundService
{
    public const int MaxBatchSize = 200;
    public static readonly TimeSpan FlushInterval = TimeSpan.FromSeconds(1);

    private readonly IReadOnlyList<ILogSink> _sinks = sinks.ToArray();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var buffer = new List<ILogEvent>(MaxBatchSize);
        var reader = channel.Reader;

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                buffer.Clear();

                if (!await reader.WaitToReadAsync(stoppingToken))
                {
                    break;
                }

                if (reader.TryRead(out var first))
                {
                    buffer.Add(first);
                }

                var deadline = DateTime.UtcNow + FlushInterval;
                while (buffer.Count < MaxBatchSize)
                {
                    while (buffer.Count < MaxBatchSize && reader.TryRead(out var item))
                    {
                        buffer.Add(item);
                    }

                    if (buffer.Count >= MaxBatchSize)
                    {
                        break;
                    }

                    var remaining = deadline - DateTime.UtcNow;
                    if (remaining <= TimeSpan.Zero)
                    {
                        break;
                    }

                    using var delayCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                    delayCts.CancelAfter(remaining);
                    try
                    {
                        if (!await reader.WaitToReadAsync(delayCts.Token))
                        {
                            break;
                        }
                    }
                    catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
                    {
                        break;
                    }
                }

                if (buffer.Count > 0)
                {
                    await FlushBatchAsync(buffer, stoppingToken);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Graceful shutdown — drain remaining queued events below.
        }

        // Drain any residual events before process exit
        buffer.Clear();
        while (reader.TryRead(out var residual))
        {
            buffer.Add(residual);
            if (buffer.Count >= MaxBatchSize)
            {
                await FlushBatchAsync(buffer, CancellationToken.None);
                buffer.Clear();
            }
        }

        if (buffer.Count > 0)
        {
            await FlushBatchAsync(buffer, CancellationToken.None);
        }
    }

    private async Task FlushBatchAsync(List<ILogEvent> batch, CancellationToken ct)
    {
        foreach (var sink in _sinks)
        {
            try
            {
                await sink.WriteBatchAsync(batch, ct);
                foreach (var group in batch.GroupBy(e => e.Category, StringComparer.Ordinal))
                {
                    metrics.RecordLogPersisted(group.Key, group.Count());
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                foreach (var group in batch.GroupBy(e => e.Category, StringComparer.Ordinal))
                {
                    metrics.RecordLogDropped(group.Key, group.Count());
                }

                LogBatchFlushFailed(logger, batch.Count, ex.Message);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to flush structured log batch of {Count} record(s): {Error}")]
    private static partial void LogBatchFlushFailed(ILogger logger, int count, string error);
}
