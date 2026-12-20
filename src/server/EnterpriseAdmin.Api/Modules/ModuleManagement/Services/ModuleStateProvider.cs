using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Configuration;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Services;

public readonly record struct ModuleStateSnapshot(ModuleRuntimeStatus Status, ModuleRuntimeStatus DesiredStatus);

public sealed partial class ModuleStateProvider(
    IServiceScopeFactory scopeFactory,
    AuthCache? authCache = null) : IModuleStateProvider
{
    internal const string CacheTag = "auth:modules";
    private const string CacheKey = "module-states:all";

    private static readonly Dictionary<string, ModuleManifest> ManifestsByKey =
        ModuleCatalog.All.ToDictionary(m => m.Key, StringComparer.Ordinal);

    public async Task<ModuleRuntimeStatus> GetStatusAsync(string moduleKey, CancellationToken ct)
    {
        var snapshots = await GetAllSnapshotsAsync(ct);
        return snapshots.TryGetValue(moduleKey, out var snapshot)
            ? snapshot.Status
            : ModuleRuntimeStatus.Disabled;
    }

    public async Task<IReadOnlyDictionary<string, ModuleRuntimeStatus>> GetAllStatusesAsync(CancellationToken ct)
    {
        var snapshots = await GetAllSnapshotsAsync(ct);
        return snapshots.ToDictionary(kv => kv.Key, kv => kv.Value.Status, StringComparer.Ordinal);
    }

    public async Task<IReadOnlyDictionary<string, ModuleRuntimeSnapshot>> GetAllRuntimeSnapshotsAsync(CancellationToken ct)
    {
        var snapshots = await GetAllSnapshotsAsync(ct);
        return snapshots.ToDictionary(
            kv => kv.Key,
            kv => new ModuleRuntimeSnapshot(kv.Value.Status, kv.Value.DesiredStatus),
            StringComparer.Ordinal);
    }

    public async Task<bool> IsEnabledAsync(string moduleKey, CancellationToken ct) =>
        await GetStatusAsync(moduleKey, ct) == ModuleRuntimeStatus.Enabled;

    internal async Task<ModuleStateSnapshot?> GetSnapshotAsync(string moduleKey, CancellationToken ct)
    {
        var snapshots = await GetAllSnapshotsAsync(ct);
        return snapshots.TryGetValue(moduleKey, out var snapshot) ? snapshot : null;
    }

    internal async Task<IReadOnlyDictionary<string, ModuleStateSnapshot>> GetAllSnapshotsAsync(CancellationToken ct)
    {
        if (authCache is not null)
        {
            return await authCache.ReadAsync(CacheKey, [CacheTag], LoadSnapshotsAsync, ct, AuthCache.ModulesRegionKey);
        }

        return await LoadSnapshotsAsync(ct);
    }

    private async Task<IReadOnlyDictionary<string, ModuleStateSnapshot>> LoadSnapshotsAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var rows = await db.Set<ModuleState>()
            .AsNoTracking()
            .ToDictionaryAsync(m => m.ModuleKey, StringComparer.Ordinal, ct);

        var result = new Dictionary<string, ModuleStateSnapshot>(ModuleCatalog.All.Count, StringComparer.Ordinal);
        foreach (var manifest in ModuleCatalog.All)
        {
            if (manifest.IsRequired)
            {
                result[manifest.Key] = new ModuleStateSnapshot(ModuleRuntimeStatus.Enabled, ModuleRuntimeStatus.Enabled);
                continue;
            }

            if (rows.TryGetValue(manifest.Key, out var row))
            {
                result[manifest.Key] = new ModuleStateSnapshot(row.Status, row.DesiredStatus);
            }
            else
            {
                result[manifest.Key] = new ModuleStateSnapshot(ModuleRuntimeStatus.Enabled, ModuleRuntimeStatus.Enabled);
            }
        }

        return result;
    }
}
