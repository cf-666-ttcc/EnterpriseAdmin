using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Configuration;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Services;

public readonly record struct ModuleStateSnapshot(ModuleRuntimeStatus Status, ModuleRuntimeStatus DesiredStatus);

public sealed partial class ModuleStateProvider(
    IServiceScopeFactory scopeFactory,
    IOptions<ModulesOptions> modulesOptions,
    TimeProvider timeProvider,
    ILogger<ModuleStateProvider> logger,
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
            return await authCache.ReadAsync(CacheKey, [CacheTag], LoadSnapshotsAsync, ct);
        }

        return await LoadSnapshotsAsync(ct);
    }

    public async Task OnModuleJobFinishedAsync(string jobType, CancellationToken ct)
    {
        var ownerModule = ModuleCatalog.GetOwnerModuleKeyForJobType(jobType);
        if (ownerModule is null || !ManifestsByKey.TryGetValue(ownerModule, out var manifest) || manifest.IsRequired)
        {
            return;
        }

        // Fast path: only enter serializable DB check when the owning module is actively Draining.
        var currentStatus = await GetStatusAsync(ownerModule, ct);
        if (currentStatus != ModuleRuntimeStatus.Draining)
        {
            return;
        }

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditWriter>();
        var jobTypes = ModuleCatalog.GetJobTypesForModules([ownerModule]).ToArray();

        var transitionedTo = await PostgresRetry.ExecuteSerializableAsync<ModuleRuntimeStatus?>(db, async token =>
        {
            var state = await db.Set<ModuleState>()
                .FirstOrDefaultAsync(m => m.ModuleKey == ownerModule, token);
            if (state is null || state.Status != ModuleRuntimeStatus.Draining)
            {
                return null;
            }

            var remaining = jobTypes.Length == 0
                ? 0
                : await db.Jobs.AsNoTracking()
                    .CountAsync(j => jobTypes.Contains(j.JobType)
                        && (j.Status == BackgroundJobStatus.Pending || j.Status == BackgroundJobStatus.Running), token);

            if (remaining > 0)
            {
                return null;
            }

            var utcNow = timeProvider.GetUtcNow().UtcDateTime;
            var nextStatus = modulesOptions.Value.RequiresRestart(manifest)
                ? ModuleRuntimeStatus.PendingRestart
                : ModuleRuntimeStatus.Disabled;

            state.Status = nextStatus;
            state.DesiredStatus = ModuleRuntimeStatus.Disabled;
            state.UpdatedAtUtc = utcNow;
            state.RowVersion = Guid.NewGuid();

            audit.Stage(
                actorId: state.UpdatedById,
                actorName: state.UpdatedByName ?? "System",
                action: "modules.drain_completed",
                resourceType: "ModuleState",
                resourceId: ownerModule,
                outcome: "Success",
                traceId: $"module-drain:{ownerModule}:{utcNow:yyyyMMddHHmmss}",
                metadata: new Dictionary<string, object?>
                {
                    ["moduleKey"] = ownerModule,
                    ["fromStatus"] = nameof(ModuleRuntimeStatus.Draining),
                    ["toStatus"] = nextStatus.ToString(),
                    ["targetStatus"] = nameof(ModuleRuntimeStatus.Disabled)
                });

            await db.SaveChangesAsync(token);
            return nextStatus;
        }, ct);

        if (transitionedTo.HasValue)
        {
            LogModuleDrainCompleted(logger, ownerModule, transitionedTo.Value);
            if (authCache is not null)
            {
                await authCache.InvalidateAsync();
            }
        }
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Module '{ModuleKey}' completed draining in-flight jobs and transitioned to {NextStatus}.")]
    private static partial void LogModuleDrainCompleted(ILogger logger, string moduleKey, ModuleRuntimeStatus nextStatus);
}
