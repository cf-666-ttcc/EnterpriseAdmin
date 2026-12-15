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
    private readonly Histogram<double> _httpDurationMs;
    private readonly Counter<long> _httpErrors;
    private readonly Counter<long> _jobsCompleted;
    private readonly Counter<long> _jobsFailed;
    private readonly Counter<long> _jobPollErrors;
    private long _queueBacklog;

    public AppMetrics()
    {
        _meter = new Meter(MeterName, "1.0.0");
        _httpDurationMs = _meter.CreateHistogram<double>("http.server.request.duration.ms", "ms", "HTTP request duration in milliseconds");
        _httpErrors = _meter.CreateCounter<long>("http.server.request.errors", "{error}", "Count of 4xx/5xx HTTP responses");
        _jobsCompleted = _meter.CreateCounter<long>("jobs.completed", "{job}", "Count of completed background jobs");
        _jobsFailed = _meter.CreateCounter<long>("jobs.failed", "{job}", "Count of failed background jobs");
        _jobPollErrors = _meter.CreateCounter<long>("jobs.worker.poll_errors", "{error}", "Count of background job worker polling failures");
        _meter.CreateObservableGauge("jobs.queue.backlog", () => Interlocked.Read(ref _queueBacklog), "{job}", "Current pending background jobs");
    }

    public void RecordHttpRequest(string method, string routeTemplate, int statusCode, double elapsedMs)
    {
        var statusClass = $"{statusCode / 100}xx";
        var tags = new TagList
        {
            { "http.method", method },
            { "http.route", routeTemplate },
            { "http.status_class", statusClass }
        };

        _httpDurationMs.Record(elapsedMs, tags);
        if (statusCode >= 400)
        {
            _httpErrors.Add(1, tags);
        }
    }

    public void RecordJobCompleted(string jobType) =>
        _jobsCompleted.Add(1, new KeyValuePair<string, object?>("job.type", jobType));

    public void RecordJobFailed(string jobType) =>
        _jobsFailed.Add(1, new KeyValuePair<string, object?>("job.type", jobType));

    public void RecordJobPollError() =>
        _jobPollErrors.Add(1);

    public void SetQueueBacklog(long count) =>
        Interlocked.Exchange(ref _queueBacklog, count);

    public void Dispose() => _meter.Dispose();
}
