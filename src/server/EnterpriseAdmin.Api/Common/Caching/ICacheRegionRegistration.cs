namespace EnterpriseAdmin.Api.Common.Caching;

public sealed record CacheRegionDescriptor(
    string Key,
    string DisplayName,
    string ModuleKey,
    string Tag,
    string Description,
    string AutoInvalidationNote,
    bool SupportsTargetEviction = false,
    string? TargetKind = null,
    string? TargetHint = null,
    bool SupportsWarmup = false,
    bool SupportsPreview = false,
    string? EvictionWarning = null);

public sealed record CachePreviewItem(
    string Key,
    string Label,
    string? Detail = null,
    string? Status = null);

public sealed record CacheRegionPreview(
    string RegionKey,
    DateTime GeneratedAtUtc,
    int ItemCount,
    string Summary,
    IReadOnlyList<CachePreviewItem> Items);

/// <summary>
/// Declarative cache region contract registered via DI by each owning module.
/// Mirrors SettingDefinition / FilePurpose so CacheManagement stays decoupled from module internals.
/// </summary>
public interface ICacheRegionRegistration
{
    CacheRegionDescriptor Descriptor { get; }

    ValueTask EvictAllAsync(IServiceProvider services, CancellationToken ct);

    ValueTask<bool> EvictTargetAsync(IServiceProvider services, string targetId, CancellationToken ct) =>
        ValueTask.FromResult(false);

    ValueTask WarmupAsync(IServiceProvider services, CancellationToken ct) =>
        ValueTask.CompletedTask;

    Task<CacheRegionPreview?> PreviewAsync(IServiceProvider services, CancellationToken ct) =>
        Task.FromResult<CacheRegionPreview?>(null);
}

public interface ICacheRegionRegistry
{
    IReadOnlyList<ICacheRegionRegistration> All { get; }
    ICacheRegionRegistration? Find(string regionKey);
}

public sealed class CacheRegionRegistry : ICacheRegionRegistry
{
    private readonly Dictionary<string, ICacheRegionRegistration> _byKey;

    public IReadOnlyList<ICacheRegionRegistration> All { get; }

    public CacheRegionRegistry(IEnumerable<ICacheRegionRegistration> registrations)
    {
        var list = new List<ICacheRegionRegistration>();
        var map = new Dictionary<string, ICacheRegionRegistration>(StringComparer.Ordinal);

        foreach (var registration in registrations)
        {
            var key = registration.Descriptor.Key;
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new InvalidOperationException("Cache region descriptor key must not be empty.");
            }

            if (!map.TryAdd(key, registration))
            {
                throw new InvalidOperationException($"Duplicate cache region registration '{key}'.");
            }

            list.Add(registration);
        }

        list.Sort((a, b) => string.CompareOrdinal(a.Descriptor.Key, b.Descriptor.Key));
        All = list;
        _byKey = map;
    }

    public ICacheRegionRegistration? Find(string regionKey) =>
        !string.IsNullOrWhiteSpace(regionKey) && _byKey.TryGetValue(regionKey, out var registration)
            ? registration
            : null;
}
