using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Configuration;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Dtos;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Services;

public sealed class ModuleStateService
{
    private static readonly Dictionary<string, ModuleManifest> ManifestsByKey =
        ModuleCatalog.All.ToDictionary(m => m.Key, StringComparer.Ordinal);

    private static readonly Dictionary<string, string[]> DependentsByKey =
        BuildDependentsLookup();

    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly ModulesOptions _modulesOptions;
    private readonly IReadOnlyList<IModulePreconditionCheck> _preconditionChecks;
    private readonly TimeProvider _timeProvider;
    private readonly IScheduleRunLifecycle? _scheduleLifecycle;
    private readonly IAuthCacheInvalidator? _authCacheInvalidator;

    public ModuleStateService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        IOptions<ModulesOptions> modulesOptions,
        IEnumerable<IModulePreconditionCheck>? preconditionChecks = null,
        TimeProvider? timeProvider = null,
        IScheduleRunLifecycle? scheduleLifecycle = null,
        IAuthCacheInvalidator? authCacheInvalidator = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _modulesOptions = modulesOptions.Value;
        _preconditionChecks = (preconditionChecks ?? []).ToList();
        _timeProvider = timeProvider ?? TimeProvider.System;
        _scheduleLifecycle = scheduleLifecycle;
        _authCacheInvalidator = authCacheInvalidator;
    }

    public async Task<IReadOnlyList<ModuleStatusDto>> ListAsync(Guid userId, CancellationToken ct)
    {
        await _authScope.RequirePermissionWithContextAsync(userId, SystemModule.ModulesRead, ct);

        var statesByKey = await _dbContext.Set<ModuleState>()
            .AsNoTracking()
            .ToDictionaryAsync(m => m.ModuleKey, StringComparer.Ordinal, ct);

        var inFlightByJobType = await LoadInFlightJobCountsByTypeAsync(ct);
        var globalPreconditions = await EvaluatePreconditionsForKeyAsync("*", ct);

        var orderedManifests = ModuleCatalog.All
            .OrderByDescending(m => m.IsRequired)
            .ToList();

        var result = new List<ModuleStatusDto>(orderedManifests.Count);
        foreach (var manifest in orderedManifests)
        {
            statesByKey.TryGetValue(manifest.Key, out var state);
            var inFlightCount = CountInFlightJobs(manifest, inFlightByJobType);
            var activeSchedules = await CountActiveSchedulesAsync(manifest.Key, ct);
            var specificChecks = manifest.IsRequired
                ? []
                : await EvaluatePreconditionsForKeyAsync(manifest.Key, ct);
            var allChecks = manifest.IsRequired
                ? []
                : globalPreconditions.Concat(specificChecks).ToList();

            result.Add(BuildStatusDto(manifest, state, inFlightCount, activeSchedules, allChecks));
        }

        return result;
    }

    public async Task<ModuleStateChangePreviewDto> PreviewAsync(
        Guid userId,
        string moduleKey,
        PreviewModuleStateRequest? request,
        CancellationToken ct)
    {
        await _authScope.RequirePermissionWithContextAsync(userId, SystemModule.ModulesManage, ct);

        var manifest = RequireManifest(moduleKey);
        var targetStatus = ParseDesiredStatus(request?.TargetState);

        var statesByKey = await _dbContext.Set<ModuleState>()
            .AsNoTracking()
            .ToDictionaryAsync(m => m.ModuleKey, StringComparer.Ordinal, ct);

        var inFlightByJobType = await LoadInFlightJobCountsByTypeAsync(ct);
        var inFlightCount = CountInFlightJobs(manifest, inFlightByJobType);
        var activeSchedules = await CountActiveSchedulesAsync(manifest.Key, ct);
        var evaluation = await EvaluateTransitionAsync(
            manifest,
            targetStatus,
            statesByKey,
            inFlightCount,
            activeSchedules,
            ct);

        statesByKey.TryGetValue(manifest.Key, out var currentRow);
        var currentStatus = ResolveEffectiveStatus(manifest, currentRow);

        return new ModuleStateChangePreviewDto(
            ModuleKey: manifest.Key,
            CurrentState: currentStatus.ToString(),
            TargetState: targetStatus.ToString(),
            CanExecute: evaluation.Blockers.Count == 0,
            Blockers: evaluation.Blockers,
            Warnings: evaluation.Warnings,
            InFlightJobCount: inFlightCount,
            ActiveScheduleCount: activeSchedules,
            WillDrain: evaluation.WillDrain,
            WillRequireRestart: evaluation.WillRequireRestart,
            AffectedMenus: GetAffectedMenuCodes(manifest),
            AffectedPermissions: manifest.Permissions.Select(p => p.Code).ToArray(),
            AffectedJobTypes: (manifest.JobTypes ?? []).ToArray(),
            AffectedCards: (manifest.WorkbenchCardKeys ?? []).ToArray(),
            RowVersion: currentRow?.RowVersion.ToString());
    }

    public async Task<ModuleStatusDto> UpdateStateAsync(
        Guid userId,
        string moduleKey,
        UpdateModuleStateRequest? request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(userId, SystemModule.ModulesManage, ct);

        var manifest = RequireManifest(moduleKey);
        if (request is null)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请求体不能为空");
        }

        var targetStatus = ParseDesiredStatus(request.TargetState);
        var reason = request.Reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请填写模块状态变更原因",
                new Dictionary<string, string[]> { ["reason"] = ["请填写变更原因"] });
        }
        if (reason.Length > 500)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "变更原因不能超过 500 个字符",
                new Dictionary<string, string[]> { ["reason"] = ["变更原因不能超过 500 个字符"] });
        }

        if (manifest.IsRequired)
        {
            throw ApiException.Conflict("MODULE_REQUIRED", $"核心必需模块 {manifest.DisplayName}（{manifest.Key}）不可停用或修改运行状态");
        }

        ModuleStatusDto updatedDto;
        try
        {
            updatedDto = await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
            {
                var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
                var statesByKey = await _dbContext.Set<ModuleState>()
                    .ToDictionaryAsync(m => m.ModuleKey, StringComparer.Ordinal, token);

                statesByKey.TryGetValue(manifest.Key, out var state);
                if (state is null)
                {
                    if (!string.IsNullOrWhiteSpace(request.RowVersion))
                    {
                        throw ApiException.Conflict("MODULE_VERSION_CONFLICT", "模块状态已变更，请重新预览后再操作");
                    }
                }
                else
                {
                    state.CheckVersion(request.RowVersion);
                }

                var previousStatus = ResolveEffectiveStatus(manifest, state);
                var inFlightByJobType = await LoadInFlightJobCountsByTypeAsync(token);
                var inFlightCount = CountInFlightJobs(manifest, inFlightByJobType);
                var activeSchedules = await CountActiveSchedulesAsync(manifest.Key, token);

                // Re-execute ALL dependency, precondition, and in-flight checks inside the Serializable transaction.
                var evaluation = await EvaluateTransitionAsync(
                    manifest,
                    targetStatus,
                    statesByKey,
                    inFlightCount,
                    activeSchedules,
                    token);

                if (evaluation.PrimaryError is not null)
                {
                    throw evaluation.PrimaryError;
                }

                ModuleRuntimeStatus nextStatus;
                if (targetStatus == ModuleRuntimeStatus.Disabled)
                {
                    if (_scheduleLifecycle is not null && activeSchedules > 0)
                    {
                        await _scheduleLifecycle.PauseSchedulesForModuleAsync(
                            _dbContext,
                            manifest.Key,
                            "MODULE_DISABLED",
                            utcNow,
                            token);
                    }

                    if (previousStatus == ModuleRuntimeStatus.PendingRestart && state?.DesiredStatus == ModuleRuntimeStatus.Enabled)
                    {
                        // Cancelling a pending enable that never took effect immediately restores Disabled.
                        nextStatus = ModuleRuntimeStatus.Disabled;
                    }
                    else if (inFlightCount > 0)
                    {
                        nextStatus = ModuleRuntimeStatus.Draining;
                    }
                    else if (_modulesOptions.RequiresRestart(manifest))
                    {
                        nextStatus = ModuleRuntimeStatus.PendingRestart;
                    }
                    else
                    {
                        nextStatus = ModuleRuntimeStatus.Disabled;
                    }
                }
                else
                {
                    // Re-enabling NEVER auto-resumes paused schedules and NEVER auto-grants permissions to roles.
                    nextStatus = _modulesOptions.RequiresRestart(manifest) && previousStatus != ModuleRuntimeStatus.Draining
                        ? ModuleRuntimeStatus.PendingRestart
                        : ModuleRuntimeStatus.Enabled;
                }

                var diagnosticsJson = evaluation.Diagnostics.Count > 0
                    ? JsonSerializer.Serialize(evaluation.Diagnostics)
                    : null;

                if (state is null)
                {
                    state = new ModuleState
                    {
                        ModuleKey = manifest.Key,
                        Status = nextStatus,
                        DesiredStatus = targetStatus,
                        Reason = reason,
                        DiagnosticsJson = diagnosticsJson,
                        UpdatedById = userId,
                        UpdatedByName = actor.DisplayName,
                        UpdatedAtUtc = utcNow,
                        RowVersion = Guid.NewGuid()
                    };
                    _dbContext.Set<ModuleState>().Add(state);
                }
                else
                {
                    state.Status = nextStatus;
                    state.DesiredStatus = targetStatus;
                    state.Reason = reason;
                    state.DiagnosticsJson = diagnosticsJson;
                    state.UpdatedById = userId;
                    state.UpdatedByName = actor.DisplayName;
                    state.UpdatedAtUtc = utcNow;
                }

                _auditWriter.Stage(
                    userId,
                    actor.DisplayName,
                    "modules.state_change",
                    "ModuleState",
                    manifest.Key,
                    "Success",
                    traceId,
                    new Dictionary<string, object?>
                    {
                        ["moduleKey"] = manifest.Key,
                        ["fromStatus"] = previousStatus.ToString(),
                        ["toStatus"] = nextStatus.ToString(),
                        ["targetStatus"] = targetStatus.ToString(),
                        ["reason"] = reason
                    });

                await _dbContext.SaveChangesAsync(token);

                var postActiveSchedules = targetStatus == ModuleRuntimeStatus.Disabled ? 0 : activeSchedules;
                return BuildStatusDto(manifest, state, inFlightCount, postActiveSchedules, evaluation.PreconditionResults);
            }, ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw ApiException.Conflict("MODULE_VERSION_CONFLICT", "模块状态存在并发写入冲突，请重新预览后再操作");
        }

        // Invalidate navigation, permission, and module-state cache strictly AFTER commit succeeds.
        if (_authCacheInvalidator is not null)
        {
            await _authCacheInvalidator.InvalidateAsync();
        }

        return updatedDto;
    }

    private sealed record TransitionEvaluation(
        List<string> Blockers,
        List<string> Warnings,
        List<string> Diagnostics,
        List<ModulePreconditionResult> PreconditionResults,
        bool WillDrain,
        bool WillRequireRestart,
        ApiException? PrimaryError);

    private async Task<TransitionEvaluation> EvaluateTransitionAsync(
        ModuleManifest manifest,
        ModuleRuntimeStatus targetStatus,
        Dictionary<string, ModuleState> statesByKey,
        int inFlightCount,
        int activeSchedules,
        CancellationToken ct)
    {
        var blockers = new List<string>();
        var warnings = new List<string>();
        var diagnostics = new List<string>();
        var preconditionResults = new List<ModulePreconditionResult>();
        ApiException? primaryError = null;

        statesByKey.TryGetValue(manifest.Key, out var currentRow);
        var currentStatus = ResolveEffectiveStatus(manifest, currentRow);

        if (manifest.IsRequired)
        {
            var msg = $"核心必需模块 {manifest.DisplayName}（{manifest.Key}）不可停用或修改运行状态";
            blockers.Add(msg);
            primaryError = ApiException.Conflict("MODULE_REQUIRED", msg);
            return new TransitionEvaluation(blockers, warnings, diagnostics, preconditionResults, false, false, primaryError);
        }

        var requiresRestart = _modulesOptions.RequiresRestart(manifest);
        var willDrain = false;
        var willRequireRestart = false;

        if (targetStatus == ModuleRuntimeStatus.Disabled)
        {
            if (currentStatus == ModuleRuntimeStatus.Disabled
                || (currentStatus == ModuleRuntimeStatus.PendingRestart && currentRow?.DesiredStatus == ModuleRuntimeStatus.Disabled))
            {
                var msg = "模块当前已处于停用或待重启停用状态";
                blockers.Add(msg);
                primaryError = ApiException.Conflict("MODULE_STATE_UNCHANGED", msg);
                return new TransitionEvaluation(blockers, warnings, diagnostics, preconditionResults, false, false, primaryError);
            }

            // Hard dependency check: cannot disable while any dependent module is active/draining/pending-enable.
            var dependents = DependentsByKey.GetValueOrDefault(manifest.Key) ?? [];
            var activeDependents = new List<string>();
            foreach (var depKey in dependents)
            {
                if (!ManifestsByKey.TryGetValue(depKey, out var depManifest))
                {
                    continue;
                }
                statesByKey.TryGetValue(depKey, out var depRow);
                var depStatus = ResolveEffectiveStatus(depManifest, depRow);
                var depActive = depStatus is ModuleRuntimeStatus.Enabled or ModuleRuntimeStatus.Draining
                    || (depStatus == ModuleRuntimeStatus.PendingRestart && depRow?.DesiredStatus == ModuleRuntimeStatus.Enabled);
                if (depActive)
                {
                    activeDependents.Add($"{depManifest.DisplayName}({depKey})");
                }
            }

            if (activeDependents.Count > 0)
            {
                var listText = string.Join("、", activeDependents);
                var msg = $"存在已启用的下游依赖模块：{listText}，请先停用这些模块";
                blockers.Add(msg);
                primaryError = ApiException.Conflict("MODULE_DEPENDENCY_BLOCKED", msg);
            }

            var cancellingPendingEnable = currentStatus == ModuleRuntimeStatus.PendingRestart
                && currentRow?.DesiredStatus == ModuleRuntimeStatus.Enabled;
            if (!cancellingPendingEnable)
            {
                willDrain = inFlightCount > 0;
                willRequireRestart = requiresRestart;
            }

            if (activeSchedules > 0)
            {
                warnings.Add($"停用时将同步暂停 {activeSchedules} 个活跃计划（标记为 MODULE_DISABLED），重新启用后不会自动恢复");
            }
        }
        else // TargetStatus == Enabled
        {
            if (currentStatus == ModuleRuntimeStatus.Enabled
                || (currentStatus == ModuleRuntimeStatus.PendingRestart && currentRow?.DesiredStatus == ModuleRuntimeStatus.Enabled))
            {
                var msg = "模块当前已处于启用或待重启启用状态";
                blockers.Add(msg);
                primaryError = ApiException.Conflict("MODULE_STATE_UNCHANGED", msg);
                return new TransitionEvaluation(blockers, warnings, diagnostics, preconditionResults, false, false, primaryError);
            }

            // Hard dependency check: all declared dependencies must be Enabled.
            var disabledDeps = new List<string>();
            foreach (var depKey in manifest.Dependencies ?? [])
            {
                if (!ManifestsByKey.TryGetValue(depKey, out var depManifest))
                {
                    disabledDeps.Add(depKey);
                    continue;
                }
                statesByKey.TryGetValue(depKey, out var depRow);
                var depStatus = ResolveEffectiveStatus(depManifest, depRow);
                if (depStatus != ModuleRuntimeStatus.Enabled)
                {
                    disabledDeps.Add($"{depManifest.DisplayName}({depKey})");
                }
            }

            if (disabledDeps.Count > 0)
            {
                var listText = string.Join("、", disabledDeps);
                var msg = $"前置依赖模块未处于启用状态：{listText}，请先启用依赖模块";
                blockers.Add(msg);
                primaryError ??= ApiException.Conflict("MODULE_DEPENDENCY_DISABLED", msg);
            }

            // Precondition checks (pending migrations, config, custom hooks)
            var globalChecks = await EvaluatePreconditionsForKeyAsync("*", ct);
            var moduleChecks = await EvaluatePreconditionsForKeyAsync(manifest.Key, ct);
            preconditionResults.AddRange(globalChecks);
            preconditionResults.AddRange(moduleChecks);

            var failedChecks = preconditionResults.Where(r => !r.Passed && !r.IsWarning).ToList();
            foreach (var check in failedChecks)
            {
                blockers.Add($"[{check.Code}] {check.Message}");
                diagnostics.Add($"[{check.Code}] {check.Message}");
            }
            foreach (var warn in preconditionResults.Where(r => r.IsWarning))
            {
                warnings.Add(warn.Message);
            }

            if (failedChecks.Count > 0)
            {
                primaryError ??= ApiException.Conflict(
                    "MODULE_PRECONDITION_FAILED",
                    $"模块 {manifest.DisplayName} 前置检查未通过：{string.Join("；", failedChecks.Select(c => c.Message))}");
            }

            willRequireRestart = requiresRestart && currentStatus != ModuleRuntimeStatus.Draining;
        }

        return new TransitionEvaluation(blockers, warnings, diagnostics, preconditionResults, willDrain, willRequireRestart, primaryError);
    }

    private async Task<List<ModulePreconditionResult>> EvaluatePreconditionsForKeyAsync(string moduleKey, CancellationToken ct)
    {
        var results = new List<ModulePreconditionResult>();
        foreach (var check in _preconditionChecks)
        {
            if (string.Equals(check.ModuleKey, moduleKey, StringComparison.Ordinal))
            {
                var checkResults = await check.EvaluateEnableAsync(ct);
                results.AddRange(checkResults);
            }
        }
        return results;
    }

    private async Task<Dictionary<string, int>> LoadInFlightJobCountsByTypeAsync(CancellationToken ct) =>
        await _dbContext.Jobs
            .AsNoTracking()
            .Where(j => j.Status == BackgroundJobStatus.Pending || j.Status == BackgroundJobStatus.Running)
            .GroupBy(j => j.JobType)
            .Select(g => new { JobType = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.JobType, x => x.Count, StringComparer.Ordinal, ct);

    private static int CountInFlightJobs(ModuleManifest manifest, Dictionary<string, int> countsByType)
    {
        if (manifest.JobTypes is not { Count: > 0 })
        {
            return 0;
        }
        var total = 0;
        foreach (var jobType in manifest.JobTypes)
        {
            if (countsByType.TryGetValue(jobType, out var c))
            {
                total += c;
            }
        }
        return total;
    }

    private Task<int> CountActiveSchedulesAsync(string moduleKey, CancellationToken ct) =>
        _scheduleLifecycle is null
            ? Task.FromResult(0)
            : _scheduleLifecycle.CountActiveSchedulesForModuleAsync(_dbContext, moduleKey, ct);

    private ModuleStatusDto BuildStatusDto(
        ModuleManifest manifest,
        ModuleState? state,
        int inFlightCount,
        int activeScheduleCount,
        IReadOnlyList<ModulePreconditionResult> preconditionResults)
    {
        var status = ResolveEffectiveStatus(manifest, state);
        var desired = manifest.IsRequired
            ? ModuleRuntimeStatus.Enabled
            : (state?.DesiredStatus ?? ModuleRuntimeStatus.Enabled);

        var diagnostics = new List<string>();
        if (!string.IsNullOrWhiteSpace(state?.DiagnosticsJson))
        {
            var stored = JsonSerializer.Deserialize<List<string>>(state.DiagnosticsJson);
            if (stored is not null)
            {
                diagnostics.AddRange(stored);
            }
        }
        foreach (var failure in preconditionResults.Where(r => !r.Passed && !r.IsWarning))
        {
            var formatted = $"[{failure.Code}] {failure.Message}";
            if (!diagnostics.Contains(formatted, StringComparer.Ordinal))
            {
                diagnostics.Add(formatted);
            }
        }

        var configHealthy = status != ModuleRuntimeStatus.ConfigError
            && !preconditionResults.Any(r => !r.Passed && !r.IsWarning);

        return new ModuleStatusDto(
            Key: manifest.Key,
            Name: manifest.DisplayName,
            Version: manifest.Version,
            Description: null,
            IsRequired: manifest.IsRequired,
            RequiresRestart: _modulesOptions.RequiresRestart(manifest),
            Status: status.ToString(),
            DesiredStatus: desired.ToString(),
            Dependencies: (manifest.Dependencies ?? []).ToArray(),
            Dependents: DependentsByKey.GetValueOrDefault(manifest.Key) ?? [],
            InFlightJobCount: inFlightCount,
            ActiveScheduleCount: activeScheduleCount,
            ConfigHealthy: configHealthy,
            Diagnostics: diagnostics,
            AffectedMenus: GetAffectedMenuCodes(manifest),
            AffectedJobTypes: (manifest.JobTypes ?? []).ToArray(),
            AffectedCards: (manifest.WorkbenchCardKeys ?? []).ToArray(),
            Reason: state?.Reason,
            UpdatedByName: state?.UpdatedByName,
            UpdatedAtUtc: state?.UpdatedAtUtc,
            RowVersion: state?.RowVersion.ToString());
    }

    private static ModuleManifest RequireManifest(string moduleKey)
    {
        var key = moduleKey?.Trim() ?? string.Empty;
        if (!ManifestsByKey.TryGetValue(key, out var manifest))
        {
            throw ApiException.NotFound("MODULE_NOT_FOUND", $"不存在的模块：{moduleKey}");
        }
        return manifest;
    }

    private static ModuleRuntimeStatus ParseDesiredStatus(string? raw)
    {
        if (string.Equals(raw?.Trim(), nameof(ModuleRuntimeStatus.Enabled), StringComparison.OrdinalIgnoreCase))
        {
            return ModuleRuntimeStatus.Enabled;
        }
        if (string.Equals(raw?.Trim(), nameof(ModuleRuntimeStatus.Disabled), StringComparison.OrdinalIgnoreCase))
        {
            return ModuleRuntimeStatus.Disabled;
        }

        throw ApiException.BadRequest(
            "VALIDATION_ERROR",
            "目标状态仅支持 Enabled 或 Disabled",
            new Dictionary<string, string[]> { ["targetState"] = ["目标状态仅支持 Enabled 或 Disabled"] });
    }

    private static ModuleRuntimeStatus ResolveEffectiveStatus(ModuleManifest manifest, ModuleState? state) =>
        manifest.IsRequired
            ? ModuleRuntimeStatus.Enabled
            : (state?.Status ?? ModuleRuntimeStatus.Enabled);

    private static string[] GetAffectedMenuCodes(ModuleManifest manifest) =>
        manifest.Menus
            .Where(m => m.Type != MenuType.Button)
            .Select(m => m.Code)
            .ToArray();

    private static Dictionary<string, string[]> BuildDependentsLookup()
    {
        var map = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var m in ModuleCatalog.All)
        {
            map[m.Key] = [];
        }
        foreach (var m in ModuleCatalog.All)
        {
            if (m.Dependencies is null) continue;
            foreach (var dep in m.Dependencies)
            {
                if (map.TryGetValue(dep, out var list))
                {
                    list.Add(m.Key);
                }
            }
        }
        return map.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
    }
}
