namespace EnterpriseAdmin.Api.Common.Observability;

public sealed record RouteMetricsBucketSnapshot(
    string Method,
    string RouteTemplate,
    long TotalRequests,
    long ServerErrorCount,
    long ClientErrorCount,
    double? P95LatencyMs);

public sealed record HttpWindowMetricsSnapshot(
    int WindowSeconds,
    long TotalRequests,
    long ServerErrorCount,
    long ClientErrorCount,
    long AuthDeniedCount,
    long ValidationAndOther4xxCount,
    double? ServerErrorRatePercent,
    double? P95LatencyMs,
    DateTime? LastRequestRecordedAtUtc,
    IReadOnlyList<RouteMetricsBucketSnapshot> TopRoutes);

/// <summary>
/// Thread-safe, bounded-memory, low-cardinality sliding-window HTTP telemetry recorder.
/// Tracks only canonical route templates (never userId/resourceId) for /api/* traffic,
/// separating 5xx server availability errors from 4xx client/auth diagnostic counts.
/// </summary>
public sealed class RuntimeHttpMetricsStore
{
    public const int BucketSeconds = 10;
    public const int MaxSupportedWindowSeconds = 900;
    private const int BucketCount = (MaxSupportedWindowSeconds / BucketSeconds) + 6; // 96 slots = 16 minutes
    private const int MaxLatencySamplesPerBucket = 512;
    private const int MaxRoutesPerBucket = 128;
    private const string OverflowRouteTemplate = "(other)";

    private readonly TimeProvider _timeProvider;
    private readonly Bucket[] _buckets;
    private long _lastRecordedUnixMs;

    public RuntimeHttpMetricsStore(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _buckets = new Bucket[BucketCount];
        for (var i = 0; i < BucketCount; i++)
        {
            _buckets[i] = new Bucket();
        }
    }

    public void Record(string method, string routeTemplate, int statusCode, double durationMs)
    {
        var nowUtc = _timeProvider.GetUtcNow();
        var epochSeconds = nowUtc.ToUnixTimeSeconds();
        var bucketId = epochSeconds / BucketSeconds;
        var slot = (int)(bucketId % BucketCount);
        if (slot < 0) slot += BucketCount;

        var clampedDuration = double.IsFinite(durationMs) && durationMs >= 0 ? durationMs : 0;
        var normalizedMethod = string.IsNullOrWhiteSpace(method) ? "UNKNOWN" : method.ToUpperInvariant();
        var normalizedRoute = string.IsNullOrWhiteSpace(routeTemplate) ? "unmatched" : routeTemplate;

        var bucket = _buckets[slot];
        bucket.Record(bucketId, normalizedMethod, normalizedRoute, statusCode, clampedDuration);

        var nowMs = nowUtc.ToUnixTimeMilliseconds();
        long prev;
        do
        {
            prev = Interlocked.Read(ref _lastRecordedUnixMs);
            if (nowMs <= prev) break;
        }
        while (Interlocked.CompareExchange(ref _lastRecordedUnixMs, nowMs, prev) != prev);
    }

    public HttpWindowMetricsSnapshot GetSnapshot(int windowSeconds, int maxRoutes = 10)
    {
        var effectiveWindow = Math.Clamp(windowSeconds, 60, MaxSupportedWindowSeconds);
        var nowUtc = _timeProvider.GetUtcNow();
        var currentBucketId = nowUtc.ToUnixTimeSeconds() / BucketSeconds;
        var bucketSpan = (int)Math.Ceiling((double)effectiveWindow / BucketSeconds);
        var minBucketId = currentBucketId - bucketSpan + 1;

        long total = 0;
        long serverErrors = 0;
        long clientErrors = 0;
        long authDenied = 0;
        long other4xx = 0;
        var allLatencies = new List<double>(256);
        var routeAgg = new Dictionary<(string Method, string Route), RouteAccumulator>();

        for (var i = 0; i < BucketCount; i++)
        {
            _buckets[i].AggregateIfInRange(
                minBucketId,
                currentBucketId,
                ref total,
                ref serverErrors,
                ref clientErrors,
                ref authDenied,
                ref other4xx,
                allLatencies,
                routeAgg);
        }

        double? errorRatePct = total > 0
            ? Math.Round((double)serverErrors * 100.0 / total, 2, MidpointRounding.AwayFromZero)
            : null;
        double? p95 = ComputeP95(allLatencies);

        var lastMs = Interlocked.Read(ref _lastRecordedUnixMs);
        DateTime? lastRecordedAtUtc = lastMs > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(lastMs).UtcDateTime
            : null;

        var topRoutes = routeAgg
            .OrderByDescending(kv => kv.Value.ServerErrors)
            .ThenByDescending(kv => kv.Value.Total)
            .ThenBy(kv => kv.Key.Route, StringComparer.Ordinal)
            .Take(Math.Max(1, maxRoutes))
            .Select(kv => new RouteMetricsBucketSnapshot(
                kv.Key.Method,
                kv.Key.Route,
                kv.Value.Total,
                kv.Value.ServerErrors,
                kv.Value.ClientErrors,
                ComputeP95(kv.Value.Latencies)))
            .ToArray();

        return new HttpWindowMetricsSnapshot(
            effectiveWindow,
            total,
            serverErrors,
            clientErrors,
            authDenied,
            other4xx,
            errorRatePct,
            p95,
            lastRecordedAtUtc,
            topRoutes);
    }

    internal static double? ComputeP95(List<double> samples)
    {
        if (samples.Count == 0) return null;
        samples.Sort();
        var index = (int)Math.Ceiling(0.95 * samples.Count) - 1;
        index = Math.Clamp(index, 0, samples.Count - 1);
        return Math.Round(samples[index], 2, MidpointRounding.AwayFromZero);
    }

    private sealed class RouteAccumulator
    {
        public long Total;
        public long ServerErrors;
        public long ClientErrors;
        public List<double> Latencies { get; } = [];
    }

    private sealed class Bucket
    {
        private readonly Lock _gate = new();
        private long _bucketId = -1;
        private long _total;
        private long _serverErrors;
        private long _clientErrors;
        private long _authDenied;
        private long _other4xx;
        private int _sampleCounter;
        private readonly List<double> _latencies = new(64);
        private readonly Dictionary<(string Method, string Route), RouteAccumulator> _routes = new();

        public void Record(long bucketId, string method, string route, int statusCode, double durationMs)
        {
            lock (_gate)
            {
                if (_bucketId != bucketId)
                {
                    _bucketId = bucketId;
                    _total = 0;
                    _serverErrors = 0;
                    _clientErrors = 0;
                    _authDenied = 0;
                    _other4xx = 0;
                    _sampleCounter = 0;
                    _latencies.Clear();
                    _routes.Clear();
                }

                _total++;
                var isServerError = statusCode >= 500;
                var isClientError = statusCode is >= 400 and < 500;
                if (isServerError)
                {
                    _serverErrors++;
                }
                else if (isClientError)
                {
                    _clientErrors++;
                    if (statusCode is 401 or 403)
                    {
                        _authDenied++;
                    }
                    else
                    {
                        _other4xx++;
                    }
                }

                _sampleCounter++;
                AddReservoirSample(_latencies, durationMs, _sampleCounter, MaxLatencySamplesPerBucket);

                var key = (method, route);
                if (!_routes.TryGetValue(key, out var routeAcc))
                {
                    if (_routes.Count >= MaxRoutesPerBucket)
                    {
                        key = (method, OverflowRouteTemplate);
                        if (!_routes.TryGetValue(key, out routeAcc))
                        {
                            routeAcc = new RouteAccumulator();
                            _routes[key] = routeAcc;
                        }
                    }
                    else
                    {
                        routeAcc = new RouteAccumulator();
                        _routes[key] = routeAcc;
                    }
                }

                routeAcc.Total++;
                if (isServerError) routeAcc.ServerErrors++;
                if (isClientError) routeAcc.ClientErrors++;
                AddReservoirSample(routeAcc.Latencies, durationMs, (int)Math.Min(routeAcc.Total, int.MaxValue), 128);
            }
        }

        public void AggregateIfInRange(
            long minBucketId,
            long maxBucketId,
            ref long total,
            ref long serverErrors,
            ref long clientErrors,
            ref long authDenied,
            ref long other4xx,
            List<double> latencies,
            Dictionary<(string Method, string Route), RouteAccumulator> routeAgg)
        {
            lock (_gate)
            {
                if (_bucketId < minBucketId || _bucketId > maxBucketId || _total == 0)
                {
                    return;
                }

                total += _total;
                serverErrors += _serverErrors;
                clientErrors += _clientErrors;
                authDenied += _authDenied;
                other4xx += _other4xx;
                latencies.AddRange(_latencies);

                foreach (var (key, acc) in _routes)
                {
                    if (!routeAgg.TryGetValue(key, out var target))
                    {
                        target = new RouteAccumulator();
                        routeAgg[key] = target;
                    }
                    target.Total += acc.Total;
                    target.ServerErrors += acc.ServerErrors;
                    target.ClientErrors += acc.ClientErrors;
                    target.Latencies.AddRange(acc.Latencies);
                }
            }
        }

        private static void AddReservoirSample(List<double> target, double value, int seenCount, int capacity)
        {
            if (target.Count < capacity)
            {
                target.Add(value);
                return;
            }

            // Deterministic stride replacement keeps memory bounded without Random lock contention.
            var replaceIndex = seenCount % capacity;
            target[replaceIndex] = value;
        }
    }
}
