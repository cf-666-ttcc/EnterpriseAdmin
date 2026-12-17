using System.Text.Json;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Services;

/// <summary>
/// Reconciles persisted module_states on host startup: seeds missing rows, completes PendingRestart transitions,
/// finishes any Draining modules with zero remaining in-flight jobs, and marks failed optional module preconditions as ConfigError.
/// </summary>
public sealed partial class ModuleStartupReconciler(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<ModuleStartupReconciler> logger,
    IAuthCacheInvalidator? authCacheInvalidator = null) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (db.Database.IsRelational())
        {
            var tableExists = await db.Database
                .SqlQuery<bool>($"""SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = current_schema() AND table_name = 'module_states') AS "Value" """)
                .SingleAsync(cancellationToken);
            if (!tableExists)
            {
                LogSkippedTableNotReady(logger);
                return;
            }
        }

        await ReconcileAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task ReconcileAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var checks = scope.ServiceProvider.GetServices<IModulePreconditionCheck>().ToList();
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;

        var statesByKey = await db.Set<ModuleState>()
            .ToDictionaryAsync(m => m.ModuleKey, StringComparer.Ordinal, ct);

        var inFlightByJobType = await db.Jobs
            .AsNoTracking()
            .Where(j => j.Status == BackgroundJobStatus.Pending || j.Status == BackgroundJobStatus.Running)
            .GroupBy(j => j.JobType)
            .Select(g => new { JobType = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.JobType, x => x.Count, StringComparer.Ordinal, ct);

        var changed = false;

        // 1. Ensure every manifest in ModuleCatalog has a persisted module_states row.
        foreach (var manifest in ModuleCatalog.All)
        {
            if (!statesByKey.TryGetValue(manifest.Key, out var state))
            {
                state = new ModuleState
                {
                    ModuleKey = manifest.Key,
                    Status = ModuleRuntimeStatus.Enabled,
                    DesiredStatus = ModuleRuntimeStatus.Enabled,
                    UpdatedAtUtc = utcNow,
                    RowVersion = Guid.NewGuid()
                };
                db.Set<ModuleState>().Add(state);
                statesByKey[manifest.Key] = state;
                changed = true;
            }
            else if (manifest.IsRequired
                && (state.Status != ModuleRuntimeStatus.Enabled || state.DesiredStatus != ModuleRuntimeStatus.Enabled))
            {
                state.Status = ModuleRuntimeStatus.Enabled;
                state.DesiredStatus = ModuleRuntimeStatus.Enabled;
                state.DiagnosticsJson = null;
                state.UpdatedAtUtc = utcNow;
                changed = true;
            }
        }

        // 2. Reconcile optional modules (PendingRestart, Draining, and ConfigError checks).
        foreach (var manifest in ModuleCatalog.All.Where(m => !m.IsRequired))
        {
            var state = statesByKey[manifest.Key];
            var inFlight = (manifest.JobTypes ?? []).Sum(jt => inFlightByJobType.GetValueOrDefault(jt));

            if (state.Status == ModuleRuntimeStatus.PendingRestart)
            {
                if (state.DesiredStatus == ModuleRuntimeStatus.Disabled)
                {
                    state.Status = inFlight > 0 ? ModuleRuntimeStatus.Draining : ModuleRuntimeStatus.Disabled;
                    state.DiagnosticsJson = null;
                    state.UpdatedAtUtc = utcNow;
                    changed = true;
                    LogReconciledTransition(logger, manifest.Key, ModuleRuntimeStatus.PendingRestart, state.Status);
                }
                else
                {
                    var failures = await EvaluateEnableFailuresAsync(manifest, statesByKey, checks, ct);
                    if (failures.Count == 0)
                    {
                        state.Status = ModuleRuntimeStatus.Enabled;
                        state.DiagnosticsJson = null;
                    }
                    else
                    {
                        state.Status = ModuleRuntimeStatus.ConfigError;
                        state.DiagnosticsJson = JsonSerializer.Serialize(failures);
                    }
                    state.UpdatedAtUtc = utcNow;
                    changed = true;
                    LogReconciledTransition(logger, manifest.Key, ModuleRuntimeStatus.PendingRestart, state.Status);
                }
            }
            else if (state.Status == ModuleRuntimeStatus.Draining && inFlight == 0)
            {
                state.Status = ModuleRuntimeStatus.Disabled;
                state.DesiredStatus = ModuleRuntimeStatus.Disabled;
                state.UpdatedAtUtc = utcNow;
                changed = true;
                LogReconciledTransition(logger, manifest.Key, ModuleRuntimeStatus.Draining, state.Status);
            }
            else if (state.Status == ModuleRuntimeStatus.Enabled)
            {
                var moduleFailures = await EvaluateModuleSpecificFailuresAsync(manifest.Key, checks, ct);
                if (moduleFailures.Count > 0)
                {
                    state.Status = ModuleRuntimeStatus.ConfigError;
                    state.DiagnosticsJson = JsonSerializer.Serialize(moduleFailures);
                    state.UpdatedAtUtc = utcNow;
                    changed = true;
                    LogReconciledTransition(logger, manifest.Key, ModuleRuntimeStatus.Enabled, ModuleRuntimeStatus.ConfigError);
                }
            }
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
            if (authCacheInvalidator is not null)
            {
                await authCacheInvalidator.InvalidateAsync();
            }
        }
    }

    private static async Task<List<string>> EvaluateEnableFailuresAsync(
        ModuleManifest manifest,
        Dictionary<string, ModuleState> statesByKey,
        List<IModulePreconditionCheck> checks,
        CancellationToken ct)
    {
        var failures = new List<string>();
        foreach (var depKey in manifest.Dependencies ?? [])
        {
            if (!statesByKey.TryGetValue(depKey, out var depState) || depState.Status != ModuleRuntimeStatus.Enabled)
            {
                failures.Add($"[DEPENDENCY_DISABLED] 前置依赖模块 {depKey} 未启用");
            }
        }

        foreach (var check in checks.Where(c => c.ModuleKey == "*" || string.Equals(c.ModuleKey, manifest.Key, StringComparison.Ordinal)))
        {
            foreach (var r in await check.EvaluateEnableAsync(ct))
            {
                if (!r.Passed && !r.IsWarning)
                {
                    failures.Add($"[{r.Code}] {r.Message}");
                }
            }
        }

        return failures;
    }

    private static async Task<List<string>> EvaluateModuleSpecificFailuresAsync(
        string moduleKey,
        List<IModulePreconditionCheck> checks,
        CancellationToken ct)
    {
        var failures = new List<string>();
        foreach (var check in checks.Where(c => string.Equals(c.ModuleKey, moduleKey, StringComparison.Ordinal)))
        {
            foreach (var r in await check.EvaluateEnableAsync(ct))
            {
                if (!r.Passed && !r.IsWarning)
                {
                    failures.Add($"[{r.Code}] {r.Message}");
                }
            }
        }
        return failures;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Skipping startup module state reconciliation because table 'module_states' is not yet present in current schema.")]
    private static partial void LogSkippedTableNotReady(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Startup reconciliation transitioned module '{ModuleKey}' from {FromStatus} to {ToStatus}.")]
    private static partial void LogReconciledTransition(ILogger logger, string moduleKey, ModuleRuntimeStatus fromStatus, ModuleRuntimeStatus toStatus);
}
