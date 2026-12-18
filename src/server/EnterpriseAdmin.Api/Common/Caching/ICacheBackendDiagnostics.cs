using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Common.Caching;

public sealed record AuthCacheDiagnosticsSnapshot(long Generation, int TrackedTagCount);

public interface IAuthCacheDiagnostics
{
    AuthCacheDiagnosticsSnapshot GetDiagnostics();
}

public sealed record CacheBackendStats(
    string Provider,
    bool IsDistributed,
    int MemorySizeLimitMb,
    int DefaultExpirationMinutes,
    long? CurrentEntryCount,
    long? CurrentEstimatedSizeBytes,
    long? TotalHits,
    long? TotalMisses,
    long? AuthGeneration,
    int? AuthTrackedTagCount);

/// <summary>
/// Backend-agnostic cache diagnostics and maintenance contract.
/// Single-instance deployments read IMemoryCache statistics; future distributed providers
/// (e.g. Redis L2) can supply an alternative implementation.
/// </summary>
public interface ICacheBackendDiagnostics
{
    CacheBackendStats GetStats();
    ValueTask CompactAsync(CancellationToken ct = default);
}

public sealed class InMemoryCacheBackendDiagnostics(
    IMemoryCache memoryCache,
    IOptions<CacheOptions> options,
    IAuthCacheDiagnostics? authDiagnostics = null) : ICacheBackendDiagnostics
{
    private readonly CacheOptions _options = options.Value;

    public CacheBackendStats GetStats()
    {
        var memStats = memoryCache.GetCurrentStatistics();
        var authStats = authDiagnostics?.GetDiagnostics();

        return new CacheBackendStats(
            Provider: _options.Provider,
            IsDistributed: false,
            MemorySizeLimitMb: _options.MemorySizeLimitMb,
            DefaultExpirationMinutes: _options.DefaultExpirationMinutes,
            CurrentEntryCount: memStats?.CurrentEntryCount,
            CurrentEstimatedSizeBytes: memStats?.CurrentEstimatedSize,
            TotalHits: memStats?.TotalHits,
            TotalMisses: memStats?.TotalMisses,
            AuthGeneration: authStats?.Generation,
            AuthTrackedTagCount: authStats?.TrackedTagCount);
    }

    public ValueTask CompactAsync(CancellationToken ct = default)
    {
        if (memoryCache is MemoryCache concrete)
        {
            concrete.Compact(1.0);
        }

        return ValueTask.CompletedTask;
    }
}
