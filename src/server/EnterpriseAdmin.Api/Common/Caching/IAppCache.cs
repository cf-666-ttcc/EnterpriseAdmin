using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Common.Caching;

/// <summary>
/// Unified application cache facade shielding business modules from the underlying cache backend.
/// Current single-instance implementation uses HybridCache (L1 InMemory); future distributed backends
/// (e.g. HybridCache + Redis L2) can replace or extend this implementation without changing callers.
/// </summary>
public interface IAppCache
{
    ValueTask<T> GetOrCreateAsync<T>(
        string regionKey,
        string key,
        Func<CancellationToken, ValueTask<T>> factory,
        IReadOnlyCollection<string>? tags = null,
        TimeSpan? expiration = null,
        CancellationToken ct = default);

    ValueTask RemoveAsync(string regionKey, string key, CancellationToken ct = default);

    ValueTask RemoveByTagAsync(string regionKey, string tag, CancellationToken ct = default);

    ValueTask RemoveByTagsAsync(string regionKey, IReadOnlyCollection<string> tags, CancellationToken ct = default);

    TimeSpan ResolveExpiration(string regionKey, TimeSpan? overrideExpiration = null);
}

public sealed class HybridAppCache(
    HybridCache cache,
    IOptions<CacheOptions> options,
    ICacheTelemetryTracker telemetry) : IAppCache
{
    private readonly CacheOptions _options = options.Value;

    public async ValueTask<T> GetOrCreateAsync<T>(
        string regionKey,
        string key,
        Func<CancellationToken, ValueTask<T>> factory,
        IReadOnlyCollection<string>? tags = null,
        TimeSpan? expiration = null,
        CancellationToken ct = default)
    {
        var missed = false;
        var ttl = ResolveExpiration(regionKey, expiration);
        var entryOptions = new HybridCacheEntryOptions
        {
            LocalCacheExpiration = ttl,
            Flags = HybridCacheEntryFlags.DisableDistributedCache
        };

        var value = await cache.GetOrCreateAsync(
            key,
            async token =>
            {
                missed = true;
                return await factory(token);
            },
            entryOptions,
            tags,
            ct);

        telemetry.RecordAccess(regionKey, hit: !missed);
        return value;
    }

    public async ValueTask RemoveAsync(string regionKey, string key, CancellationToken ct = default)
    {
        await cache.RemoveAsync(key, ct);
        telemetry.RecordAutoEviction(regionKey);
    }

    public async ValueTask RemoveByTagAsync(string regionKey, string tag, CancellationToken ct = default)
    {
        await cache.RemoveByTagAsync(tag, ct);
        telemetry.RecordAutoEviction(regionKey);
    }

    public async ValueTask RemoveByTagsAsync(string regionKey, IReadOnlyCollection<string> tags, CancellationToken ct = default)
    {
        await cache.RemoveByTagAsync(tags, ct);
        telemetry.RecordAutoEviction(regionKey);
    }

    public TimeSpan ResolveExpiration(string regionKey, TimeSpan? overrideExpiration = null) =>
        _options.ResolveExpiration(regionKey, overrideExpiration);
}
