using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace EnterpriseAdmin.Api.Common.Observability;

/// <summary>
/// Low-cardinality application metrics and ActivitySource (NO userId or high-cardinality tags).
/// </summary>
public sealed class AppMetrics : IDisposable
{
    public const string MeterName = "EnterpriseAdmin.Api";
    public static readonly ActivitySource ActivitySource = new(MeterName, "1.0.0");

    private readonly Meter _meter;
    private readonly Counter<long> _httpErrors;
    private readonly Counter<long> _jobsCompleted;
    private readonly Counter<long> _jobsFailed;
    private readonly Counter<long> _jobPollErrors;
    private readonly Counter<long> _cacheRequests;
    private readonly Counter<long> _cacheEvictions;
    private readonly Counter<long> _logsPersisted;
    private readonly Counter<long> _logsDropped;
    private long _queueBacklog;

    public AppMetrics()
    {
        _meter = new Meter(MeterName, "1.0.0");
        // HTTP request duration histograms are natively emitted by OpenTelemetry.Instrumentation.AspNetCore.
        _httpErrors = _meter.CreateCounter<long>("http.server.request.errors", "{error}", "Count of 4xx/5xx HTTP responses");
        _jobsCompleted = _meter.CreateCounter<long>("jobs.completed", "{job}", "Count of completed background jobs");
        _jobsFailed = _meter.CreateCounter<long>("jobs.failed", "{job}", "Count of failed background jobs");
        _jobPollErrors = _meter.CreateCounter<long>("jobs.worker.poll_errors", "{error}", "Count of background job worker polling failures");
        _cacheRequests = _meter.CreateCounter<long>("cache.requests", "{request}", "Count of application cache lookups by region and outcome");
        _cacheEvictions = _meter.CreateCounter<long>("cache.evictions", "{eviction}", "Count of application cache evictions by region and trigger");
        _logsPersisted = _meter.CreateCounter<long>("logs.ingested", "{record}", "Count of structured log records persisted to database");
        _logsDropped = _meter.CreateCounter<long>("logs.dropped", "{record}", "Count of structured log records dropped due to saturation or failure");
        _meter.CreateObservableGauge("jobs.queue.backlog", () => Interlocked.Read(ref _queueBacklog), "{job}", "Current pending background jobs");
    }

    public void RecordHttpRequest(string method, string routeTemplate, int statusCode)
    {
        if (statusCode < 400)
        {
            return;
        }

        var statusClass = $"{statusCode / 100}xx";
        var tags = new TagList
        {
            { "http.method", method },
            { "http.route", routeTemplate },
            { "http.status_class", statusClass }
        };

        _httpErrors.Add(1, tags);
    }

    public void RecordJobCompleted(string jobType) =>
        _jobsCompleted.Add(1, new KeyValuePair<string, object?>("job.type", jobType));

    public void RecordJobFailed(string jobType) =>
        _jobsFailed.Add(1, new KeyValuePair<string, object?>("job.type", jobType));

    public void RecordJobPollError() =>
        _jobPollErrors.Add(1);

    public void SetQueueBacklog(long count) =>
        Interlocked.Exchange(ref _queueBacklog, count);

    public void RecordCacheRequest(string region, bool hit) =>
        _cacheRequests.Add(1, new TagList
        {
            { "cache.region", region },
            { "cache.outcome", hit ? "hit" : "miss" }
        });

    public void RecordCacheEviction(string region, string trigger) =>
        _cacheEvictions.Add(1, new TagList
        {
            { "cache.region", region },
            { "cache.trigger", trigger }
        });

    public void RecordLogPersisted(string logKind, long count = 1) =>
        _logsPersisted.Add(count, new KeyValuePair<string, object?>("log.kind", logKind));

    public void RecordLogDropped(string logKind, long count = 1) =>
        _logsDropped.Add(count, new KeyValuePair<string, object?>("log.kind", logKind));

    public void Dispose() => _meter.Dispose();
}
