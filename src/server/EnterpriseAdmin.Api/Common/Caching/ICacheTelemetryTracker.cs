using System.Collections.Concurrent;
using EnterpriseAdmin.Api.Common.Observability;

namespace EnterpriseAdmin.Api.Common.Caching;

public sealed record CacheRegionTelemetrySnapshot(
    long Hits,
    long Misses,
    long AutoEvictions,
    long ManualEvictions,
    long Warmups,
    DateTime? LastManualEvictedAtUtc,
    string? LastManualEvictedBy);

public interface ICacheTelemetryTracker
{
    void RecordAccess(string regionKey, bool hit);
    void RecordAutoEviction(string regionKey);
    void RecordManualEviction(string regionKey, DateTime utcNow, string actorName);
    void RecordWarmup(string regionKey);
    CacheRegionTelemetrySnapshot GetSnapshot(string regionKey);
}

public sealed class CacheTelemetryTracker(AppMetrics? metrics = null) : ICacheTelemetryTracker
{
    private readonly ConcurrentDictionary<string, RegionCounters> _regions = new(StringComparer.Ordinal);

    public void RecordAccess(string regionKey, bool hit)
    {
        var counters = _regions.GetOrAdd(regionKey, static _ => new RegionCounters());
        if (hit)
        {
            Interlocked.Increment(ref counters.Hits);
        }
        else
        {
            Interlocked.Increment(ref counters.Misses);
        }

        metrics?.RecordCacheRequest(regionKey, hit);
    }

    public void RecordAutoEviction(string regionKey)
    {
        var counters = _regions.GetOrAdd(regionKey, static _ => new RegionCounters());
        Interlocked.Increment(ref counters.AutoEvictions);
        metrics?.RecordCacheEviction(regionKey, "auto");
    }

    public void RecordManualEviction(string regionKey, DateTime utcNow, string actorName)
    {
        var counters = _regions.GetOrAdd(regionKey, static _ => new RegionCounters());
        Interlocked.Increment(ref counters.ManualEvictions);
        counters.SetLastManualEviction(utcNow, actorName);
        metrics?.RecordCacheEviction(regionKey, "manual");
    }

    public void RecordWarmup(string regionKey)
    {
        var counters = _regions.GetOrAdd(regionKey, static _ => new RegionCounters());
        Interlocked.Increment(ref counters.Warmups);
    }

    public CacheRegionTelemetrySnapshot GetSnapshot(string regionKey)
    {
        if (!_regions.TryGetValue(regionKey, out var counters))
        {
            return new CacheRegionTelemetrySnapshot(0, 0, 0, 0, 0, null, null);
        }

        var (lastAt, lastBy) = counters.GetLastManualEviction();
        return new CacheRegionTelemetrySnapshot(
            Interlocked.Read(ref counters.Hits),
            Interlocked.Read(ref counters.Misses),
            Interlocked.Read(ref counters.AutoEvictions),
            Interlocked.Read(ref counters.ManualEvictions),
            Interlocked.Read(ref counters.Warmups),
            lastAt,
            lastBy);
    }

    private sealed class RegionCounters
    {
        private readonly Lock _metaLock = new();
        private DateTime? _lastManualEvictedAtUtc;
        private string? _lastManualEvictedBy;

        public long Hits;
        public long Misses;
        public long AutoEvictions;
        public long ManualEvictions;
        public long Warmups;

        public void SetLastManualEviction(DateTime utcNow, string actorName)
        {
            lock (_metaLock)
            {
                _lastManualEvictedAtUtc = utcNow;
                _lastManualEvictedBy = actorName;
            }
        }

        public (DateTime? AtUtc, string? By) GetLastManualEviction()
        {
            lock (_metaLock)
            {
                return (_lastManualEvictedAtUtc, _lastManualEvictedBy);
            }
        }
    }
}
