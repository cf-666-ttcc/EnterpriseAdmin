using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Dtos;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Services;

public sealed class ModuleAgentPolicyProvider(
    IServiceScopeFactory scopeFactory,
    AuthCache? authCache = null) : IModuleAgentPolicyProvider
{
    private const string CacheKey = "module-agent-policies:all";

    private static readonly Dictionary<string, ModuleManifest> ManifestsByKey =
        ModuleCatalog.All.ToDictionary(m => m.Key, StringComparer.Ordinal);

    public async Task<ModuleAgentPolicySnapshot> GetPolicyAsync(string moduleKey, CancellationToken ct)
    {
        var all = await GetAllPoliciesAsync(ct);
        if (all.TryGetValue(moduleKey, out var snapshot))
        {
            return snapshot;
        }

        return BuildDefaultSnapshot(moduleKey, ManifestsByKey.GetValueOrDefault(moduleKey));
    }

    public async Task<IReadOnlyDictionary<string, ModuleAgentPolicySnapshot>> GetAllPoliciesAsync(CancellationToken ct)
    {
        if (authCache is not null)
        {
            return await authCache.ReadAsync(
                CacheKey,
                [ModuleStateProvider.CacheTag],
                LoadPoliciesAsync,
                ct,
                AuthCache.ModulesRegionKey);
        }

        return await LoadPoliciesAsync(ct);
    }

    public async Task<ModuleAgentToolDecision> EvaluateToolAccessAsync(
        string moduleKey,
        string toolName,
        bool isWriteOperation,
        CancellationToken ct)
    {
        var policy = await GetPolicyAsync(moduleKey, ct);
        return EvaluateToolAccess(policy, toolName, isWriteOperation);
    }

    public static ModuleAgentToolDecision EvaluateToolAccess(
        ModuleAgentPolicySnapshot policy,
        string toolName,
        bool isWriteOperation)
    {
        if (!policy.IsAiEnabled)
        {
            return new ModuleAgentToolDecision(false, policy.ForceApprovalForWriteTools, "MODULE_AI_DISABLED");
        }

        if (isWriteOperation && !policy.AllowWriteTools)
        {
            return new ModuleAgentToolDecision(false, true, "MODULE_WRITE_TOOLS_DISABLED");
        }

        if (!isWriteOperation && !policy.AllowReadTools)
        {
            return new ModuleAgentToolDecision(false, policy.ForceApprovalForWriteTools, "MODULE_READ_TOOLS_DISABLED");
        }

        if (policy.DisabledToolNames.Contains(toolName, StringComparer.Ordinal))
        {
            return new ModuleAgentToolDecision(false, policy.ForceApprovalForWriteTools, "TOOL_DISABLED_BY_MODULE_POLICY");
        }

        return new ModuleAgentToolDecision(true, policy.ForceApprovalForWriteTools, null);
    }

    internal static ModuleAgentPolicySnapshot BuildDefaultSnapshot(string moduleKey, ModuleManifest? manifest)
    {
        var spec = manifest?.Agent;
        return new ModuleAgentPolicySnapshot(
            ModuleKey: moduleKey,
            IsAiEnabled: spec?.EnabledByDefault ?? true,
            AllowReadTools: spec?.AllowReadToolsByDefault ?? true,
            AllowWriteTools: spec?.AllowWriteToolsByDefault ?? false,
            ForceApprovalForWriteTools: false,
            EnableCopilotEntry: spec?.EnableCopilotEntryByDefault ?? true,
            DefaultAgentSlug: spec?.DefaultAgentSlug,
            DisabledToolNames: [],
            IsPersisted: false,
            PromptInstructions: null,
            PromptInjectionMode: ModuleAgentPromptInjectionModes.ActiveContextAndTools);
    }

    internal static string NormalizeInjectionMode(string? mode) =>
        ModuleAgentPromptInjectionModes.IsValid(mode)
            ? mode!
            : ModuleAgentPromptInjectionModes.ActiveContextAndTools;

    internal static IReadOnlyList<string> ParseDisabledToolNames(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        var list = JsonSerializer.Deserialize<List<string>>(json);
        if (list is null || list.Count == 0)
        {
            return [];
        }

        return list.Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private async Task<IReadOnlyDictionary<string, ModuleAgentPolicySnapshot>> LoadPoliciesAsync(CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var rows = await db.ModuleAgentPolicies.AsNoTracking()
            .ToDictionaryAsync(x => x.ModuleKey, StringComparer.Ordinal, ct);

        var result = new Dictionary<string, ModuleAgentPolicySnapshot>(ModuleCatalog.All.Count, StringComparer.Ordinal);
        foreach (var manifest in ModuleCatalog.All)
        {
            if (rows.TryGetValue(manifest.Key, out var row))
            {
                result[manifest.Key] = new ModuleAgentPolicySnapshot(
                    ModuleKey: row.ModuleKey,
                    IsAiEnabled: row.IsAiEnabled,
                    AllowReadTools: row.AllowReadTools,
                    AllowWriteTools: row.AllowWriteTools,
                    ForceApprovalForWriteTools: row.ForceApprovalForWriteTools,
                    EnableCopilotEntry: row.EnableCopilotEntry,
                    DefaultAgentSlug: string.IsNullOrWhiteSpace(row.DefaultAgentSlug) ? null : row.DefaultAgentSlug.Trim(),
                    DisabledToolNames: ParseDisabledToolNames(row.DisabledToolNamesJson),
                    IsPersisted: true,
                    UpdatedByName: row.UpdatedByName,
                    UpdatedAtUtc: row.UpdatedAtUtc,
                    RowVersion: row.RowVersion.ToString("D"),
                    PromptInstructions: string.IsNullOrWhiteSpace(row.PromptInstructions) ? null : row.PromptInstructions.Trim(),
                    PromptInjectionMode: NormalizeInjectionMode(row.PromptInjectionMode));
            }
            else
            {
                result[manifest.Key] = BuildDefaultSnapshot(manifest.Key, manifest);
            }
        }

        return result;
    }
}

public sealed class ModuleAgentPolicyService(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    IModuleStateProvider moduleStates,
    IEnumerable<AgentRegistration> builtInAgents,
    TimeProvider? clock = null,
    IAuthCacheInvalidator? authCacheInvalidator = null)
{
    private static readonly JsonSerializerOptions StorageJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly Dictionary<string, ModuleManifest> ManifestsByKey =
        ModuleCatalog.All.ToDictionary(m => m.Key, StringComparer.Ordinal);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<ModuleAgentPolicyDto> GetAsync(Guid userId, string moduleKey, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.ModulesRead), ct);
        var manifest = RequireManifest(moduleKey);

        var row = await db.ModuleAgentPolicies.AsNoTracking()
            .FirstOrDefaultAsync(x => x.ModuleKey == manifest.Key, ct);
        var policy = MapRowOrDefault(manifest, row);

        return await BuildPolicyDtoAsync(manifest, policy, ct);
    }

    public async Task<ModuleAgentPolicyDto> UpdateAsync(
        Guid userId,
        string moduleKey,
        UpdateModuleAgentPolicyRequest? request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, SystemModule.ModulesManage), ct);
        var manifest = RequireManifest(moduleKey);

        if (request is null)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请求体不能为空");
        }

        var declaredToolNames = (manifest.Agent?.Tools ?? [])
            .Select(t => t.Name)
            .ToHashSet(StringComparer.Ordinal);

        var normalizedDisabled = (request.DisabledToolNames ?? [])
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var invalidTools = normalizedDisabled.Where(name => !declaredToolNames.Contains(name)).ToList();
        if (invalidTools.Count > 0)
        {
            throw ApiException.BadRequest(
                "AGENT_TOOL_NOT_FOUND",
                $"模块 '{manifest.Key}' 未声明以下工具：{string.Join(", ", invalidTools)}");
        }

        var defaultSlug = string.IsNullOrWhiteSpace(request.DefaultAgentSlug)
            ? null
            : request.DefaultAgentSlug.Trim();
        if (defaultSlug is not null)
        {
            if (defaultSlug.Length > 64)
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "默认智能体标识长度不能超过 64 位");
            }

            var availableSlugs = await LoadKnownAgentSlugsAsync(ct);
            if (!availableSlugs.Contains(defaultSlug))
            {
                throw ApiException.BadRequest("AGENT_NOT_FOUND", $"指定的默认智能体 '{defaultSlug}' 不存在");
            }
        }

        var promptInstructions = string.IsNullOrWhiteSpace(request.PromptInstructions)
            ? null
            : request.PromptInstructions.Trim();
        if (promptInstructions is not null && promptInstructions.Length > 4000)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "业务模块提示词长度不能超过 4000 字符");
        }

        string? requestedInjectionMode = null;
        if (!string.IsNullOrWhiteSpace(request.PromptInjectionMode))
        {
            var trimmedMode = request.PromptInjectionMode.Trim();
            if (!ModuleAgentPromptInjectionModes.IsValid(trimmedMode))
            {
                throw ApiException.BadRequest(
                    "VALIDATION_ERROR",
                    $"不支持的提示词注入时机：{trimmedMode}");
            }

            requestedInjectionMode = trimmedMode;
        }

        ModuleAgentPolicy saved;
        try
        {
            saved = await PostgresRetry.ExecuteSerializableAsync(db, async token =>
            {
                var utcNow = _clock.GetUtcNow().UtcDateTime;
                var entity = await db.ModuleAgentPolicies
                    .FirstOrDefaultAsync(x => x.ModuleKey == manifest.Key, token);

                if (entity is null)
                {
                    if (!string.IsNullOrWhiteSpace(request.RowVersion))
                    {
                        throw ApiException.Conflict("MODULE_AGENT_POLICY_VERSION_CONFLICT", "该模块的 AI 能力配置已变更，请刷新后重试");
                    }

                    entity = new ModuleAgentPolicy
                    {
                        ModuleKey = manifest.Key,
                        IsAiEnabled = request.IsAiEnabled,
                        AllowReadTools = request.AllowReadTools,
                        AllowWriteTools = request.AllowWriteTools,
                        ForceApprovalForWriteTools = request.ForceApprovalForWriteTools,
                        EnableCopilotEntry = request.EnableCopilotEntry,
                        DefaultAgentSlug = defaultSlug,
                        DisabledToolNamesJson = JsonSerializer.Serialize(normalizedDisabled, StorageJsonOptions),
                        PromptInstructions = promptInstructions,
                        PromptInjectionMode = requestedInjectionMode ?? ModuleAgentPromptInjectionModes.ActiveContextAndTools,
                        UpdatedById = userId,
                        UpdatedByName = actor.DisplayName,
                        UpdatedAtUtc = utcNow,
                        RowVersion = Guid.NewGuid()
                    };
                    db.ModuleAgentPolicies.Add(entity);
                }
                else
                {
                    entity.CheckVersion(request.RowVersion);
                    entity.IsAiEnabled = request.IsAiEnabled;
                    entity.AllowReadTools = request.AllowReadTools;
                    entity.AllowWriteTools = request.AllowWriteTools;
                    entity.ForceApprovalForWriteTools = request.ForceApprovalForWriteTools;
                    entity.EnableCopilotEntry = request.EnableCopilotEntry;
                    entity.DefaultAgentSlug = defaultSlug;
                    entity.DisabledToolNamesJson = JsonSerializer.Serialize(normalizedDisabled, StorageJsonOptions);
                    entity.PromptInstructions = promptInstructions;
                    if (requestedInjectionMode is not null)
                    {
                        entity.PromptInjectionMode = requestedInjectionMode;
                    }
                    entity.UpdatedById = userId;
                    entity.UpdatedByName = actor.DisplayName;
                    entity.UpdatedAtUtc = utcNow;
                }

                _ = traceId;

                await db.SaveChangesAsync(token);
                return entity;
            }, ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw ApiException.Conflict("MODULE_AGENT_POLICY_VERSION_CONFLICT", "模块 AI 能力配置存在并发写入冲突，请刷新后重试");
        }

        if (authCacheInvalidator is not null)
        {
            await authCacheInvalidator.InvalidateAsync();
        }

        var snapshot = MapRowOrDefault(manifest, saved);
        return await BuildPolicyDtoAsync(manifest, snapshot, ct);
    }

    public static string? ResolveEffectivePromptGuidance(
        ModuleManifest? manifest,
        ModuleAgentPolicySnapshot policy)
    {
        if (!policy.IsAiEnabled
            || string.Equals(policy.PromptInjectionMode, ModuleAgentPromptInjectionModes.Disabled, StringComparison.Ordinal))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(policy.PromptInstructions))
        {
            return policy.PromptInstructions.Trim();
        }

        return string.IsNullOrWhiteSpace(manifest?.Agent?.DefaultPromptGuidance)
            ? null
            : manifest.Agent.DefaultPromptGuidance.Trim();
    }

    public static ModuleAgentCapabilitySummaryDto BuildSummary(
        ModuleManifest manifest,
        ModuleAgentPolicySnapshot policy)
    {
        var tools = manifest.Agent?.Tools ?? [];
        var builtInSlugs = manifest.Agent?.BuiltInAgentSlugs ?? [];
        var quickActions = manifest.Agent?.QuickActions ?? [];

        var readCount = tools.Count(t => !t.IsWriteOperation);
        var writeCount = tools.Count(t => t.IsWriteOperation);
        var activeCount = tools.Count(t =>
            ModuleAgentPolicyProvider.EvaluateToolAccess(policy, t.Name, t.IsWriteOperation).Allowed);
        var disabledCount = tools.Count(t => policy.DisabledToolNames.Contains(t.Name, StringComparer.Ordinal));

        var effectivePrompt = ResolveEffectivePromptGuidance(manifest, policy);
        var hasCustomPrompt = !string.IsNullOrWhiteSpace(policy.PromptInstructions);
        var hasCapabilities = tools.Count > 0 || builtInSlugs.Count > 0 || quickActions.Count > 0 || effectivePrompt is not null;
        return new ModuleAgentCapabilitySummaryDto(
            HasDeclaredCapabilities: hasCapabilities,
            IsAiEnabled: policy.IsAiEnabled,
            AllowReadTools: policy.AllowReadTools,
            AllowWriteTools: policy.AllowWriteTools,
            ForceApprovalForWriteTools: policy.ForceApprovalForWriteTools,
            EnableCopilotEntry: policy.EnableCopilotEntry,
            DefaultAgentSlug: policy.DefaultAgentSlug,
            ReadToolCount: readCount,
            WriteToolCount: writeCount,
            ActiveToolCount: activeCount,
            DisabledToolCount: disabledCount,
            QuickActionCount: quickActions.Count,
            BuiltInAgentSlugs: builtInSlugs.ToArray(),
            HasPromptGuidance: effectivePrompt is not null,
            HasCustomPrompt: hasCustomPrompt,
            PromptInjectionMode: policy.PromptInjectionMode);
    }

    private async Task<ModuleAgentPolicyDto> BuildPolicyDtoAsync(
        ModuleManifest manifest,
        ModuleAgentPolicySnapshot policy,
        CancellationToken ct)
    {
        var isModuleEnabled = await moduleStates.IsEnabledAsync(manifest.Key, ct);
        var isAgentsEnabled = await moduleStates.IsEnabledAsync("agents", ct);
        var tools = (manifest.Agent?.Tools ?? [])
            .Select(t =>
            {
                var decision = ModuleAgentPolicyProvider.EvaluateToolAccess(policy, t.Name, t.IsWriteOperation);
                return new ModuleAgentToolPolicyItemDto(
                    Name: t.Name,
                    Category: t.Category,
                    RequiredPermission: t.RequiredPermission,
                    IsWriteOperation: t.IsWriteOperation,
                    Description: t.Description,
                    IsDisabledByPolicy: policy.DisabledToolNames.Contains(t.Name, StringComparer.Ordinal),
                    IsEffectiveEnabled: isModuleEnabled && isAgentsEnabled && decision.Allowed);
            })
            .ToList();

        var availableAgents = await LoadAvailableAgentsAsync(ct);
        var builtInSlugs = manifest.Agent?.BuiltInAgentSlugs ?? [];
        var quickActions = manifest.Agent?.QuickActions ?? [];
        var hasCapabilities = tools.Count > 0 || builtInSlugs.Count > 0 || quickActions.Count > 0;

        return new ModuleAgentPolicyDto(
            ModuleKey: manifest.Key,
            ModuleName: manifest.DisplayName,
            IsModuleEnabled: isModuleEnabled,
            IsAgentsModuleEnabled: isAgentsEnabled,
            HasDeclaredCapabilities: hasCapabilities,
            IsAiEnabled: policy.IsAiEnabled,
            AllowReadTools: policy.AllowReadTools,
            AllowWriteTools: policy.AllowWriteTools,
            ForceApprovalForWriteTools: policy.ForceApprovalForWriteTools,
            EnableCopilotEntry: policy.EnableCopilotEntry,
            DefaultAgentSlug: policy.DefaultAgentSlug,
            DisabledToolNames: policy.DisabledToolNames.Order(StringComparer.Ordinal).ToArray(),
            Tools: tools,
            BuiltInAgentSlugs: builtInSlugs.ToArray(),
            AvailableAgents: availableAgents,
            UpdatedByName: policy.UpdatedByName,
            UpdatedAtUtc: policy.UpdatedAtUtc,
            RowVersion: policy.RowVersion,
            PromptInstructions: policy.PromptInstructions,
            DefaultPromptGuidance: manifest.Agent?.DefaultPromptGuidance,
            PromptInjectionMode: policy.PromptInjectionMode);
    }

    private async Task<List<ModuleAgentOptionDto>> LoadAvailableAgentsAsync(CancellationToken ct)
    {
        var dbRows = await db.AgentDefinitions.AsNoTracking()
            .Where(x => x.IsEnabled)
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.DisplayName)
            .Select(x => new ModuleAgentOptionDto(x.Slug, x.DisplayName, x.IsBuiltIn))
            .ToListAsync(ct);

        var seen = dbRows.Select(x => x.Slug).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var reg in builtInAgents)
        {
            if (seen.Add(reg.Definition.Name))
            {
                dbRows.Add(new ModuleAgentOptionDto(reg.Definition.Name, reg.Definition.DisplayName, IsBuiltIn: true));
            }
        }

        return dbRows;
    }

    private async Task<HashSet<string>> LoadKnownAgentSlugsAsync(CancellationToken ct)
    {
        var dbSlugs = await db.AgentDefinitions.AsNoTracking()
            .Select(x => x.Slug)
            .ToListAsync(ct);
        var set = new HashSet<string>(dbSlugs, StringComparer.OrdinalIgnoreCase);
        foreach (var reg in builtInAgents)
        {
            set.Add(reg.Definition.Name);
        }

        return set;
    }

    private static ModuleAgentPolicySnapshot MapRowOrDefault(ModuleManifest manifest, ModuleAgentPolicy? row) =>
        row is null
            ? ModuleAgentPolicyProvider.BuildDefaultSnapshot(manifest.Key, manifest)
            : new ModuleAgentPolicySnapshot(
                ModuleKey: row.ModuleKey,
                IsAiEnabled: row.IsAiEnabled,
                AllowReadTools: row.AllowReadTools,
                AllowWriteTools: row.AllowWriteTools,
                ForceApprovalForWriteTools: row.ForceApprovalForWriteTools,
                EnableCopilotEntry: row.EnableCopilotEntry,
                DefaultAgentSlug: string.IsNullOrWhiteSpace(row.DefaultAgentSlug) ? null : row.DefaultAgentSlug.Trim(),
                DisabledToolNames: ModuleAgentPolicyProvider.ParseDisabledToolNames(row.DisabledToolNamesJson),
                IsPersisted: true,
                UpdatedByName: row.UpdatedByName,
                UpdatedAtUtc: row.UpdatedAtUtc,
                RowVersion: row.RowVersion.ToString("D"),
                PromptInstructions: string.IsNullOrWhiteSpace(row.PromptInstructions) ? null : row.PromptInstructions.Trim(),
                PromptInjectionMode: ModuleAgentPolicyProvider.NormalizeInjectionMode(row.PromptInjectionMode));

    private static ModuleManifest RequireManifest(string moduleKey)
    {
        var key = moduleKey?.Trim() ?? string.Empty;
        if (!ManifestsByKey.TryGetValue(key, out var manifest))
        {
            throw ApiException.NotFound("MODULE_NOT_FOUND", $"不存在的模块：{moduleKey}");
        }

        return manifest;
    }
}
