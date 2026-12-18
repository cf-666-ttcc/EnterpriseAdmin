using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Modules.Permissions.Services;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Services;

internal sealed class ModuleStateCacheRegion : ICacheRegionRegistration
{
    public CacheRegionDescriptor Descriptor { get; } = new(
        Key: AuthCache.ModulesRegionKey,
        DisplayName: "模块运行态快照",
        ModuleKey: "system",
        Tag: ModuleStateProvider.CacheTag,
        Description: "缓存所有已注册模块的当前运行态（Enabled/Draining/Disabled/PendingRestart）与期望状态。",
        AutoInvalidationNote: "启动协调或管理员在「模块管理」中变更模块状态提交后自动失效。",
        SupportsTargetEviction: false,
        SupportsWarmup: true,
        SupportsPreview: true);

    public ValueTask EvictAllAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AuthCache>().InvalidateManuallyAsync(
            new HashSet<string>(StringComparer.Ordinal) { ModuleStateProvider.CacheTag });

    public async ValueTask WarmupAsync(IServiceProvider services, CancellationToken ct)
    {
        var provider = services.GetRequiredService<ModuleStateProvider>();
        await provider.GetAllSnapshotsAsync(ct);
    }

    public async Task<CacheRegionPreview?> PreviewAsync(IServiceProvider services, CancellationToken ct)
    {
        var provider = services.GetRequiredService<ModuleStateProvider>();
        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var snapshots = await provider.GetAllSnapshotsAsync(ct);

        var enabledCount = snapshots.Values.Count(s => s.Status == Common.Modules.ModuleRuntimeStatus.Enabled);
        var items = snapshots
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new CachePreviewItem(
                kv.Key,
                kv.Key,
                $"Desired: {kv.Value.DesiredStatus}",
                kv.Value.Status.ToString()))
            .ToList();

        return new CacheRegionPreview(
            Descriptor.Key,
            clock.GetUtcNow().UtcDateTime,
            snapshots.Count,
            $"共 {snapshots.Count} 个模块，其中 {enabledCount} 个处于 Enabled 状态。",
            items);
    }
}
