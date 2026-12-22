using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

public sealed partial class AgentDefinitionService(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    AgentProviderService providerService,
    IEnumerable<AgentRegistration> builtInRegistrations,
    IEnumerable<IAgentToolCatalogProvider> toolCatalogProviders,
    TimeProvider clock,
    IModuleStateProvider? moduleStates = null,
    IModuleAgentPolicyProvider? moduleAgentPolicies = null,
    AgentKnowledgeService? knowledgeService = null)
{
    public const string ExportSchemaVersion = "1.0";

    private static readonly JsonSerializerOptions StorageJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly HashSet<string> ValidBuiltinToolModes = new(StringComparer.OrdinalIgnoreCase)
    {
        AgentToolBindingModes.Selected,
        AgentToolBindingModes.All
    };

    private static readonly HashSet<string> ValidResourceBindingModes = new(StringComparer.OrdinalIgnoreCase)
    {
        AgentToolBindingModes.None,
        AgentToolBindingModes.Selected,
        AgentToolBindingModes.All
    };

    private static readonly HashSet<string> ValidKnowledgeSearchModes = new(StringComparer.OrdinalIgnoreCase)
    {
        AgentKnowledgeSearchModes.BeforeAIInvoke,
        AgentKnowledgeSearchModes.OnDemandFunctionCalling
    };

    private readonly Dictionary<string, AgentRegistration> _builtInBySlug =
        builtInRegistrations.ToDictionary(r => r.Definition.Name, StringComparer.OrdinalIgnoreCase);

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{1,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugRegex();

    public IReadOnlyList<AgentToolCatalogItem> GetAllBuiltinTools()
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var items = new List<AgentToolCatalogItem>();
        foreach (var provider in toolCatalogProviders)
        {
            foreach (var item in provider.DescribeTools())
            {
                if (seen.Add(item.Name))
                {
                    items.Add(item);
                }
            }
        }

        return items;
    }

    public async Task EnsureBuiltInDefinitionsSeededAsync(CancellationToken ct)
    {
        if (_builtInBySlug.Count == 0)
        {
            return;
        }

        var existingSlugs = await db.AgentDefinitions.AsNoTracking()
            .Select(x => x.Slug)
            .ToListAsync(ct);
        var existingSet = new HashSet<string>(existingSlugs, StringComparer.OrdinalIgnoreCase);

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var addedAny = false;
        var sortIndex = 10;

        foreach (var reg in builtInRegistrations)
        {
            var slug = reg.Definition.Name;
            if (existingSet.Contains(slug))
            {
                sortIndex += 10;
                continue;
            }

            var entity = BuildBuiltInEntity(reg, sortIndex, nowUtc);
            db.AgentDefinitions.Add(entity);
            db.AgentDefinitionRevisions.Add(CreateRevision(
                entity,
                version: 1,
                changeSummary: "系统初始化内置智能体模板",
                operatorUserId: null,
                operatorName: "system",
                createdAtUtc: nowUtc));
            addedAny = true;
            sortIndex += 10;
        }

        if (addedAny)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    public async Task<IReadOnlyList<AgentDefinitionRecord>> LoadEnabledForRuntimeAsync(CancellationToken ct)
    {
        await EnsureBuiltInDefinitionsSeededAsync(ct);
        return await db.AgentDefinitions.AsNoTracking()
            .Where(x => x.IsEnabled)
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.DisplayName)
            .ToListAsync(ct);
    }

    public async Task<AgentDefinitionRecord?> FindBySlugForRuntimeAsync(string slug, CancellationToken ct)
    {
        await EnsureBuiltInDefinitionsSeededAsync(ct);
        var normalized = slug.Trim();
        return await db.AgentDefinitions.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Slug == normalized, ct);
    }

    public async Task<Dictionary<string, AgentDefinitionRecord>> LoadBySlugsForRuntimeAsync(
        IReadOnlyCollection<string> slugs,
        CancellationToken ct)
    {
        await EnsureBuiltInDefinitionsSeededAsync(ct);
        if (slugs.Count == 0)
        {
            return new Dictionary<string, AgentDefinitionRecord>(StringComparer.Ordinal);
        }

        var distinct = slugs.Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.Ordinal).ToList();
        var rows = await db.AgentDefinitions.AsNoTracking()
            .Where(x => distinct.Contains(x.Slug))
            .ToListAsync(ct);

        return rows.ToDictionary(x => x.Slug, StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<AgentDefinitionSummaryDto>> ListAsync(Guid userId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        await EnsureBuiltInDefinitionsSeededAsync(ct);

        var rows = await db.AgentDefinitions.AsNoTracking()
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.DisplayName)
            .ToListAsync(ct);

        var providerNames = await db.AgentProviders.AsNoTracking()
            .ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        var sessionCounts = await db.AgentSessions.AsNoTracking()
            .GroupBy(s => s.AgentName)
            .Select(g => new { AgentName = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.AgentName, x => x.Count, StringComparer.Ordinal, ct);

        var totalBuiltinToolCount = GetAllBuiltinTools().Count;

        return rows.Select(x =>
        {
            var builtinTools = ParseStringList(x.AllowedBuiltinToolsJson);
            var mcpIds = ParseGuidList(x.AllowedMcpServerIdsJson);
            var skillIds = ParseGuidList(x.AllowedSkillIdsJson);
            var kbIds = ParseGuidList(x.AllowedKnowledgeCollectionIdsJson);
            var subAgents = ParseStringList(x.SubAgentSlugsJson);

            return new AgentDefinitionSummaryDto(
                Id: x.Id,
                Slug: x.Slug,
                DisplayName: x.DisplayName,
                Description: x.Description,
                Icon: x.Icon,
                Category: x.Category,
                OwnerModuleKey: x.OwnerModuleKey,
                IsBuiltIn: x.IsBuiltIn,
                IsEnabled: x.IsEnabled,
                SortOrder: x.SortOrder,
                RequiredPermission: x.RequiredPermission,
                DefaultProviderId: x.DefaultProviderId,
                DefaultProviderName: x.DefaultProviderId.HasValue && providerNames.TryGetValue(x.DefaultProviderId.Value, out var pn) ? pn : null,
                DefaultModel: x.DefaultModel,
                DefaultReasoningEffort: x.DefaultReasoningEffort,
                BuiltinToolMode: x.BuiltinToolMode,
                AllowedBuiltinToolCount: string.Equals(x.BuiltinToolMode, AgentToolBindingModes.All, StringComparison.OrdinalIgnoreCase)
                    ? totalBuiltinToolCount
                    : builtinTools.Count,
                McpBindingMode: x.McpBindingMode,
                AllowedMcpServerCount: mcpIds.Count,
                SkillBindingMode: x.SkillBindingMode,
                AllowedSkillCount: skillIds.Count,
                SubAgentCount: subAgents.Count,
                SessionCount: sessionCounts.TryGetValue(x.Slug, out var count) ? count : 0,
                CurrentVersion: x.CurrentVersion,
                CreatedAtUtc: x.CreatedAtUtc,
                UpdatedAtUtc: x.UpdatedAtUtc,
                RowVersion: x.RowVersion.ToString("D"),
                KnowledgeBindingMode: x.KnowledgeBindingMode,
                AllowedKnowledgeCollectionCount: kbIds.Count,
                AllowLongTermMemory: x.AllowLongTermMemory);
        }).ToList();
    }

    public async Task<AgentDefinitionDetailDto> GetByIdAsync(Guid userId, Guid id, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        await EnsureBuiltInDefinitionsSeededAsync(ct);

        var entity = await db.AgentDefinitions.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_DEFINITION_NOT_FOUND", "智能体定义不存在");

        return await MapDetailAsync(entity, ct);
    }

    public async Task<AgentToolingCatalogResponseDto> GetToolingCatalogAsync(Guid userId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        await EnsureBuiltInDefinitionsSeededAsync(ct);

        var moduleStatuses = moduleStates is not null
            ? await moduleStates.GetAllStatusesAsync(ct)
            : null;
        var policiesByModule = moduleAgentPolicies is not null
            ? await moduleAgentPolicies.GetAllPoliciesAsync(ct)
            : null;

        var builtinTools = GetAllBuiltinTools()
            .Select(t =>
            {
                var isModEnabled = moduleStatuses is null
                    || !moduleStatuses.TryGetValue(t.OwnerModuleKey, out var status)
                    || status == ModuleRuntimeStatus.Enabled;
                var isBlockedByPolicy = false;
                if (policiesByModule is not null && policiesByModule.TryGetValue(t.OwnerModuleKey, out var policy))
                {
                    isBlockedByPolicy = !ModuleAgentPolicyProvider.EvaluateToolAccess(policy, t.Name, t.IsWriteOperation).Allowed;
                }

                return new AgentToolCatalogEntryDto(
                    t.Name,
                    t.Description,
                    t.RequiredPermission,
                    t.IsWriteOperation,
                    t.Category,
                    t.OwnerModuleKey,
                    IsModuleEnabled: isModEnabled,
                    IsBlockedByModulePolicy: isBlockedByPolicy);
            })
            .ToList();

        var mcpRows = await db.AgentMcpServers.AsNoTracking()
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);

        var mcpOptions = mcpRows.Select(x => new AgentMcpOptionDto(
            x.Id,
            x.Name,
            x.Slug,
            x.IsEnabled,
            CountJsonArray(x.LastDiscoveredToolsJson),
            x.RequiredPermission)).ToList();

        var skillOptions = await db.AgentSkills.AsNoTracking()
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Name)
            .Select(x => new AgentSkillOptionDto(
                x.Id,
                x.Name,
                x.Slug,
                x.Category,
                x.IsEnabled,
                x.RequiredPermission))
            .ToListAsync(ct);

        var providerSummary = await providerService.ResolveCatalogSummaryAsync(ct);

        var subAgentCandidates = await db.AgentDefinitions.AsNoTracking()
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.DisplayName)
            .Select(x => new AgentSubAgentOptionDto(
                x.Id,
                x.Slug,
                x.DisplayName,
                x.Description,
                x.Icon,
                x.IsEnabled,
                x.IsBuiltIn))
            .ToListAsync(ct);

        var permissions = ModuleCatalog.All
            .SelectMany(m => m.Permissions.Select(p => new AgentPermissionOptionDto(p.Code, p.DisplayName, m.Key)))
            .OrderBy(p => p.Module, StringComparer.Ordinal)
            .ThenBy(p => p.Code, StringComparer.Ordinal)
            .ToList();

        var knowledgeOptions = knowledgeService is not null
            ? await knowledgeService.ListOptionsForToolingAsync(ct)
            : [];

        return new AgentToolingCatalogResponseDto(
            BuiltinTools: builtinTools,
            McpServers: mcpOptions,
            Skills: skillOptions,
            Providers: providerSummary.Providers,
            SubAgentCandidates: subAgentCandidates,
            Permissions: permissions,
            KnowledgeCollections: knowledgeOptions);
    }

    public async Task<AgentDefinitionDetailDto> CreateAsync(
        Guid userId,
        CreateAgentDefinitionRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureBuiltInDefinitionsSeededAsync(ct);

        var slug = NormalizeAndValidateSlug(request.Slug);
        var displayName = request.DisplayName.Trim();
        await EnsureUniqueAsync(slug, displayName, excludeId: null, ct);

        var normalized = await ValidateAndNormalizeConfigAsync(
            slug: slug,
            displayName: displayName,
            description: request.Description,
            systemInstructions: request.SystemInstructions,
            icon: request.Icon,
            category: request.Category,
            requiredPermission: request.RequiredPermission,
            suggestedPrompts: request.SuggestedPrompts,
            defaultProviderId: request.DefaultProviderId,
            defaultModel: request.DefaultModel,
            defaultReasoningEffort: request.DefaultReasoningEffort,
            temperatureOverride: request.TemperatureOverride,
            maxOutputTokensOverride: request.MaxOutputTokensOverride,
            maxToolRoundsOverride: request.MaxToolRoundsOverride,
            builtinToolMode: request.BuiltinToolMode,
            allowedBuiltinTools: request.AllowedBuiltinTools,
            mcpBindingMode: request.McpBindingMode,
            allowedMcpServerIds: request.AllowedMcpServerIds,
            skillBindingMode: request.SkillBindingMode,
            allowedSkillIds: request.AllowedSkillIds,
            subAgentSlugs: request.SubAgentSlugs,
            allowHistoricalKnowledgeRag: request.AllowHistoricalKnowledgeRag,
            allowTodoTracking: request.AllowTodoTracking,
            allowContextCompaction: request.AllowContextCompaction,
            forceApprovalForWriteTools: request.ForceApprovalForWriteTools,
            isEnabled: request.IsEnabled,
            sortOrder: request.SortOrder,
            knowledgeBindingMode: request.KnowledgeBindingMode,
            allowedKnowledgeCollectionIds: request.AllowedKnowledgeCollectionIds,
            knowledgeSearchMode: request.KnowledgeSearchMode,
            allowLongTermMemory: request.AllowLongTermMemory,
            ct: ct);

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var entity = new AgentDefinitionRecord
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
            Slug = slug,
            IsBuiltIn = false,
            OwnerModuleKey = null,
            CurrentVersion = 1,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            RowVersion = Guid.NewGuid()
        };
        ApplyNormalizedConfig(entity, normalized);

        var summary = string.IsNullOrWhiteSpace(request.ChangeSummary)
            ? "创建自定义智能体"
            : request.ChangeSummary.Trim();

        db.AgentDefinitions.Add(entity);
        db.AgentDefinitionRevisions.Add(CreateRevision(
            entity,
            version: 1,
            changeSummary: summary,
            operatorUserId: actor.UserId,
            operatorName: actor.DisplayName,
            createdAtUtc: nowUtc));

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(entity, ct);
    }

    public async Task<AgentDefinitionDetailDto> UpdateAsync(
        Guid userId,
        Guid id,
        UpdateAgentDefinitionRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureBuiltInDefinitionsSeededAsync(ct);

        var entity = await db.AgentDefinitions.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_DEFINITION_NOT_FOUND", "智能体定义不存在");

        entity.CheckVersion(request.RowVersion);

        var displayName = request.DisplayName.Trim();
        await EnsureUniqueAsync(entity.Slug, displayName, excludeId: id, ct);

        var normalized = await ValidateAndNormalizeConfigAsync(
            slug: entity.Slug,
            displayName: displayName,
            description: request.Description,
            systemInstructions: request.SystemInstructions,
            icon: request.Icon,
            category: request.Category,
            requiredPermission: request.RequiredPermission,
            suggestedPrompts: request.SuggestedPrompts,
            defaultProviderId: request.DefaultProviderId,
            defaultModel: request.DefaultModel,
            defaultReasoningEffort: request.DefaultReasoningEffort,
            temperatureOverride: request.TemperatureOverride,
            maxOutputTokensOverride: request.MaxOutputTokensOverride,
            maxToolRoundsOverride: request.MaxToolRoundsOverride,
            builtinToolMode: request.BuiltinToolMode,
            allowedBuiltinTools: request.AllowedBuiltinTools,
            mcpBindingMode: request.McpBindingMode,
            allowedMcpServerIds: request.AllowedMcpServerIds,
            skillBindingMode: request.SkillBindingMode,
            allowedSkillIds: request.AllowedSkillIds,
            subAgentSlugs: request.SubAgentSlugs,
            allowHistoricalKnowledgeRag: request.AllowHistoricalKnowledgeRag,
            allowTodoTracking: request.AllowTodoTracking,
            allowContextCompaction: request.AllowContextCompaction,
            forceApprovalForWriteTools: request.ForceApprovalForWriteTools,
            isEnabled: request.IsEnabled,
            sortOrder: request.SortOrder,
            knowledgeBindingMode: request.KnowledgeBindingMode,
            allowedKnowledgeCollectionIds: request.AllowedKnowledgeCollectionIds,
            knowledgeSearchMode: request.KnowledgeSearchMode,
            allowLongTermMemory: request.AllowLongTermMemory,
            ct: ct);

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        ApplyNormalizedConfig(entity, normalized);
        entity.CurrentVersion += 1;
        entity.UpdatedAtUtc = nowUtc;
        entity.RowVersion = Guid.NewGuid();

        var summary = string.IsNullOrWhiteSpace(request.ChangeSummary)
            ? $"更新智能体配置（v{entity.CurrentVersion}）"
            : request.ChangeSummary.Trim();

        db.AgentDefinitionRevisions.Add(CreateRevision(
            entity,
            version: entity.CurrentVersion,
            changeSummary: summary,
            operatorUserId: actor.UserId,
            operatorName: actor.DisplayName,
            createdAtUtc: nowUtc));

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(entity, ct);
    }

    public async Task<AgentDefinitionDetailDto> CloneAsync(
        Guid userId,
        Guid sourceId,
        CloneAgentDefinitionRequest? request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureBuiltInDefinitionsSeededAsync(ct);

        var source = await db.AgentDefinitions.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == sourceId, ct)
            ?? throw ApiException.NotFound("AGENT_DEFINITION_NOT_FOUND", "源智能体定义不存在");

        var existingSlugs = new HashSet<string>(
            await db.AgentDefinitions.AsNoTracking().Select(x => x.Slug).ToListAsync(ct),
            StringComparer.OrdinalIgnoreCase);
        var existingNames = new HashSet<string>(
            await db.AgentDefinitions.AsNoTracking().Select(x => x.DisplayName).ToListAsync(ct),
            StringComparer.OrdinalIgnoreCase);

        string targetSlug;
        if (!string.IsNullOrWhiteSpace(request?.Slug))
        {
            targetSlug = NormalizeAndValidateSlug(request.Slug);
        }
        else
        {
            var baseSlug = source.Slug.Length > 52 ? source.Slug[..52] : source.Slug;
            targetSlug = $"{baseSlug}-copy";
            var suffix = 2;
            while (existingSlugs.Contains(targetSlug))
            {
                targetSlug = $"{baseSlug}-copy-{suffix++}";
            }
        }

        string targetName;
        if (!string.IsNullOrWhiteSpace(request?.DisplayName))
        {
            targetName = request.DisplayName.Trim();
        }
        else
        {
            targetName = $"{source.DisplayName}（副本）";
            var suffix = 2;
            while (existingNames.Contains(targetName))
            {
                targetName = $"{source.DisplayName}（副本 {suffix++}）";
            }
        }

        await EnsureUniqueAsync(targetSlug, targetName, excludeId: null, ct);

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var clone = new AgentDefinitionRecord
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
            Slug = targetSlug,
            DisplayName = targetName,
            Description = source.Description,
            Icon = source.Icon,
            Category = source.Category,
            OwnerModuleKey = null,
            IsBuiltIn = false,
            IsEnabled = source.IsEnabled,
            SortOrder = source.SortOrder + 5,
            RequiredPermission = source.RequiredPermission,
            SystemInstructions = source.SystemInstructions,
            SuggestedPromptsJson = source.SuggestedPromptsJson,
            DefaultProviderId = source.DefaultProviderId,
            DefaultModel = source.DefaultModel,
            DefaultReasoningEffort = source.DefaultReasoningEffort,
            TemperatureOverride = source.TemperatureOverride,
            MaxOutputTokensOverride = source.MaxOutputTokensOverride,
            MaxToolRoundsOverride = source.MaxToolRoundsOverride,
            BuiltinToolMode = source.BuiltinToolMode,
            AllowedBuiltinToolsJson = source.AllowedBuiltinToolsJson,
            McpBindingMode = source.McpBindingMode,
            AllowedMcpServerIdsJson = source.AllowedMcpServerIdsJson,
            SkillBindingMode = source.SkillBindingMode,
            AllowedSkillIdsJson = source.AllowedSkillIdsJson,
            KnowledgeBindingMode = source.KnowledgeBindingMode,
            AllowedKnowledgeCollectionIdsJson = source.AllowedKnowledgeCollectionIdsJson,
            KnowledgeSearchMode = source.KnowledgeSearchMode,
            SubAgentSlugsJson = source.SubAgentSlugsJson,
            AllowHistoricalKnowledgeRag = source.AllowHistoricalKnowledgeRag,
            AllowLongTermMemory = source.AllowLongTermMemory,
            AllowTodoTracking = source.AllowTodoTracking,
            AllowContextCompaction = source.AllowContextCompaction,
            ForceApprovalForWriteTools = source.ForceApprovalForWriteTools,
            CurrentVersion = 1,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            RowVersion = Guid.NewGuid()
        };

        db.AgentDefinitions.Add(clone);
        db.AgentDefinitionRevisions.Add(CreateRevision(
            clone,
            version: 1,
            changeSummary: $"从“{source.DisplayName}”（{source.Slug}）克隆创建",
            operatorUserId: actor.UserId,
            operatorName: actor.DisplayName,
            createdAtUtc: nowUtc));

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(clone, ct);
    }

    public async Task<AgentDefinitionDetailDto> ResetBuiltInAsync(
        Guid userId,
        Guid id,
        ResetAgentDefinitionRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureBuiltInDefinitionsSeededAsync(ct);

        var entity = await db.AgentDefinitions.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_DEFINITION_NOT_FOUND", "智能体定义不存在");

        if (!entity.IsBuiltIn || !_builtInBySlug.TryGetValue(entity.Slug, out var builtInReg))
        {
            throw ApiException.Conflict("AGENT_DEFINITION_NOT_BUILTIN", "仅系统内置智能体模板支持还原默认配置");
        }

        entity.CheckVersion(request.RowVersion);

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var template = BuildBuiltInEntity(builtInReg, entity.SortOrder, nowUtc);

        await EnsureUniqueAsync(entity.Slug, template.DisplayName, excludeId: entity.Id, ct);

        entity.DisplayName = template.DisplayName;
        entity.Description = template.Description;
        entity.Icon = template.Icon;
        entity.Category = template.Category;
        entity.RequiredPermission = template.RequiredPermission;
        entity.SystemInstructions = template.SystemInstructions;
        entity.SuggestedPromptsJson = template.SuggestedPromptsJson;
        entity.DefaultProviderId = null;
        entity.DefaultModel = null;
        entity.DefaultReasoningEffort = null;
        entity.TemperatureOverride = null;
        entity.MaxOutputTokensOverride = null;
        entity.MaxToolRoundsOverride = null;
        entity.BuiltinToolMode = template.BuiltinToolMode;
        entity.AllowedBuiltinToolsJson = template.AllowedBuiltinToolsJson;
        entity.McpBindingMode = template.McpBindingMode;
        entity.AllowedMcpServerIdsJson = template.AllowedMcpServerIdsJson;
        entity.SkillBindingMode = template.SkillBindingMode;
        entity.AllowedSkillIdsJson = template.AllowedSkillIdsJson;
        entity.KnowledgeBindingMode = template.KnowledgeBindingMode;
        entity.AllowedKnowledgeCollectionIdsJson = template.AllowedKnowledgeCollectionIdsJson;
        entity.KnowledgeSearchMode = template.KnowledgeSearchMode;
        entity.SubAgentSlugsJson = template.SubAgentSlugsJson;
        entity.AllowHistoricalKnowledgeRag = template.AllowHistoricalKnowledgeRag;
        entity.AllowLongTermMemory = template.AllowLongTermMemory;
        entity.AllowTodoTracking = template.AllowTodoTracking;
        entity.AllowContextCompaction = template.AllowContextCompaction;
        entity.ForceApprovalForWriteTools = template.ForceApprovalForWriteTools;
        entity.IsEnabled = true;
        entity.CurrentVersion += 1;
        entity.UpdatedAtUtc = nowUtc;
        entity.RowVersion = Guid.NewGuid();

        db.AgentDefinitionRevisions.Add(CreateRevision(
            entity,
            version: entity.CurrentVersion,
            changeSummary: "还原为系统内置默认配置",
            operatorUserId: actor.UserId,
            operatorName: actor.DisplayName,
            createdAtUtc: nowUtc));

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(entity, ct);
    }

    public async Task DeleteAsync(Guid userId, Guid id, string traceId, CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureBuiltInDefinitionsSeededAsync(ct);

        var entity = await db.AgentDefinitions.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_DEFINITION_NOT_FOUND", "智能体定义不存在");

        if (entity.IsBuiltIn)
        {
            throw ApiException.Conflict("AGENT_DEFINITION_BUILTIN_PROTECTED", "系统内置智能体模板禁止删除，如需隐藏请将其停用");
        }

        // Remove stale sub-agent references from other definitions cleanly
        var others = await db.AgentDefinitions.Where(x => x.Id != id).ToListAsync(ct);
        foreach (var other in others)
        {
            var subs = ParseStringList(other.SubAgentSlugsJson);
            if (subs.RemoveAll(s => string.Equals(s, entity.Slug, StringComparison.OrdinalIgnoreCase)) > 0)
            {
                other.SubAgentSlugsJson = JsonSerializer.Serialize(subs, StorageJsonOptions);
                other.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
                other.RowVersion = Guid.NewGuid();
            }
        }

        db.AgentDefinitions.Remove(entity);

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AgentDefinitionRevisionDto>> ListRevisionsAsync(
        Guid userId,
        Guid id,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        await EnsureBuiltInDefinitionsSeededAsync(ct);

        var exists = await db.AgentDefinitions.AsNoTracking().AnyAsync(x => x.Id == id, ct);
        if (!exists)
        {
            throw ApiException.NotFound("AGENT_DEFINITION_NOT_FOUND", "智能体定义不存在");
        }

        var rows = await db.AgentDefinitionRevisions.AsNoTracking()
            .Where(x => x.AgentDefinitionId == id)
            .OrderByDescending(x => x.Version)
            .Take(50)
            .ToListAsync(ct);

        return rows.Select(r => new AgentDefinitionRevisionDto(
            Id: r.Id,
            Version: r.Version,
            ChangeSummary: r.ChangeSummary,
            OperatorUserId: r.OperatorUserId,
            OperatorName: r.OperatorName,
            CreatedAtUtc: r.CreatedAtUtc,
            Snapshot: DeserializeSnapshot(r.SnapshotJson))).ToList();
    }

    public async Task<AgentDefinitionDetailDto> RollbackAsync(
        Guid userId,
        Guid id,
        int targetVersion,
        RollbackAgentDefinitionRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureBuiltInDefinitionsSeededAsync(ct);

        var entity = await db.AgentDefinitions.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_DEFINITION_NOT_FOUND", "智能体定义不存在");

        entity.CheckVersion(request.RowVersion);

        var revision = await db.AgentDefinitionRevisions.AsNoTracking()
            .FirstOrDefaultAsync(x => x.AgentDefinitionId == id && x.Version == targetVersion, ct)
            ?? throw ApiException.NotFound("AGENT_DEFINITION_REVISION_NOT_FOUND", $"修订版本 v{targetVersion} 不存在");

        var snapshot = DeserializeSnapshot(revision.SnapshotJson);
        await EnsureUniqueAsync(entity.Slug, snapshot.DisplayName, excludeId: entity.Id, ct);

        // Validate sub-agents still exist and do not introduce cycles; gracefully drop deleted provider/MCP/skill IDs
        var validProviderId = snapshot.DefaultProviderId.HasValue
            && await db.AgentProviders.AsNoTracking().AnyAsync(p => p.Id == snapshot.DefaultProviderId.Value, ct)
                ? snapshot.DefaultProviderId
                : null;
        var validModel = validProviderId.HasValue ? snapshot.DefaultModel : null;

        var existingMcpIds = (await db.AgentMcpServers.AsNoTracking().Select(m => m.Id).ToListAsync(ct)).ToHashSet();
        var validMcpIds = snapshot.AllowedMcpServerIds.Where(existingMcpIds.Contains).Distinct().ToList();

        var existingSkillIds = (await db.AgentSkills.AsNoTracking().Select(s => s.Id).ToListAsync(ct)).ToHashSet();
        var validSkillIds = snapshot.AllowedSkillIds.Where(existingSkillIds.Contains).Distinct().ToList();

        var existingSlugs = (await db.AgentDefinitions.AsNoTracking().Select(a => a.Slug).ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var validSubAgents = snapshot.SubAgentSlugs
            .Where(s => !string.Equals(s, entity.Slug, StringComparison.OrdinalIgnoreCase) && existingSlugs.Contains(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var normalized = await ValidateAndNormalizeConfigAsync(
            slug: entity.Slug,
            displayName: snapshot.DisplayName,
            description: snapshot.Description,
            systemInstructions: snapshot.SystemInstructions,
            icon: snapshot.Icon,
            category: snapshot.Category,
            requiredPermission: snapshot.RequiredPermission,
            suggestedPrompts: snapshot.SuggestedPrompts,
            defaultProviderId: validProviderId,
            defaultModel: validModel,
            defaultReasoningEffort: snapshot.DefaultReasoningEffort,
            temperatureOverride: snapshot.TemperatureOverride,
            maxOutputTokensOverride: snapshot.MaxOutputTokensOverride,
            maxToolRoundsOverride: snapshot.MaxToolRoundsOverride,
            builtinToolMode: snapshot.BuiltinToolMode,
            allowedBuiltinTools: snapshot.AllowedBuiltinTools,
            mcpBindingMode: snapshot.McpBindingMode,
            allowedMcpServerIds: validMcpIds,
            skillBindingMode: snapshot.SkillBindingMode,
            allowedSkillIds: validSkillIds,
            subAgentSlugs: validSubAgents,
            allowHistoricalKnowledgeRag: snapshot.AllowHistoricalKnowledgeRag,
            allowTodoTracking: snapshot.AllowTodoTracking,
            allowContextCompaction: snapshot.AllowContextCompaction,
            forceApprovalForWriteTools: snapshot.ForceApprovalForWriteTools,
            isEnabled: snapshot.IsEnabled,
            sortOrder: snapshot.SortOrder,
            knowledgeBindingMode: snapshot.KnowledgeBindingMode,
            allowedKnowledgeCollectionIds: snapshot.AllowedKnowledgeCollectionIds,
            knowledgeSearchMode: snapshot.KnowledgeSearchMode,
            allowLongTermMemory: snapshot.AllowLongTermMemory,
            ct: ct);

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        ApplyNormalizedConfig(entity, normalized);
        entity.CurrentVersion += 1;
        entity.UpdatedAtUtc = nowUtc;
        entity.RowVersion = Guid.NewGuid();

        var summary = string.IsNullOrWhiteSpace(request.ChangeSummary)
            ? $"回滚至历史版本 v{targetVersion}"
            : request.ChangeSummary.Trim();

        db.AgentDefinitionRevisions.Add(CreateRevision(
            entity,
            version: entity.CurrentVersion,
            changeSummary: summary,
            operatorUserId: actor.UserId,
            operatorName: actor.DisplayName,
            createdAtUtc: nowUtc));

        await db.SaveChangesAsync(ct);
        return await MapDetailAsync(entity, ct);
    }

    public async Task<AgentDefinitionExportDto> ExportAsync(Guid userId, Guid id, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        await EnsureBuiltInDefinitionsSeededAsync(ct);

        var entity = await db.AgentDefinitions.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_DEFINITION_NOT_FOUND", "智能体定义不存在");

        string? providerName = null;
        if (entity.DefaultProviderId.HasValue)
        {
            providerName = await db.AgentProviders.AsNoTracking()
                .Where(p => p.Id == entity.DefaultProviderId.Value)
                .Select(p => p.Name)
                .FirstOrDefaultAsync(ct);
        }

        var mcpIds = ParseGuidList(entity.AllowedMcpServerIdsJson);
        var mcpSlugs = mcpIds.Count == 0
            ? []
            : await db.AgentMcpServers.AsNoTracking()
                .Where(m => mcpIds.Contains(m.Id))
                .OrderBy(m => m.Slug)
                .Select(m => m.Slug)
                .ToListAsync(ct);

        var skillIds = ParseGuidList(entity.AllowedSkillIdsJson);
        var skillSlugs = skillIds.Count == 0
            ? []
            : await db.AgentSkills.AsNoTracking()
                .Where(s => skillIds.Contains(s.Id))
                .OrderBy(s => s.Slug)
                .Select(s => s.Slug)
                .ToListAsync(ct);

        var kbIds = ParseGuidList(entity.AllowedKnowledgeCollectionIdsJson);
        List<string> kbSlugs = [];
        if (kbIds.Count > 0 && knowledgeService is not null)
        {
            var kbOptions = await knowledgeService.ListOptionsForToolingAsync(ct);
            kbSlugs = kbOptions.Where(k => kbIds.Contains(k.Id)).OrderBy(k => k.Slug).Select(k => k.Slug).ToList();
        }

        return new AgentDefinitionExportDto(
            SchemaVersion: ExportSchemaVersion,
            ExportedAtUtc: clock.GetUtcNow().UtcDateTime,
            Slug: entity.Slug,
            DisplayName: entity.DisplayName,
            Description: entity.Description,
            Icon: entity.Icon,
            Category: entity.Category,
            RequiredPermission: entity.RequiredPermission,
            SystemInstructions: entity.SystemInstructions,
            SuggestedPrompts: ParseStringList(entity.SuggestedPromptsJson),
            DefaultProviderName: providerName,
            DefaultModel: entity.DefaultModel,
            DefaultReasoningEffort: entity.DefaultReasoningEffort,
            TemperatureOverride: entity.TemperatureOverride,
            MaxOutputTokensOverride: entity.MaxOutputTokensOverride,
            MaxToolRoundsOverride: entity.MaxToolRoundsOverride,
            BuiltinToolMode: entity.BuiltinToolMode,
            AllowedBuiltinTools: ParseStringList(entity.AllowedBuiltinToolsJson),
            McpBindingMode: entity.McpBindingMode,
            AllowedMcpServerSlugs: mcpSlugs,
            SkillBindingMode: entity.SkillBindingMode,
            AllowedSkillSlugs: skillSlugs,
            SubAgentSlugs: ParseStringList(entity.SubAgentSlugsJson),
            AllowHistoricalKnowledgeRag: entity.AllowHistoricalKnowledgeRag,
            AllowTodoTracking: entity.AllowTodoTracking,
            AllowContextCompaction: entity.AllowContextCompaction,
            ForceApprovalForWriteTools: entity.ForceApprovalForWriteTools,
            IsEnabled: entity.IsEnabled,
            SortOrder: entity.SortOrder,
            KnowledgeBindingMode: entity.KnowledgeBindingMode,
            AllowedKnowledgeCollectionSlugs: kbSlugs,
            KnowledgeSearchMode: entity.KnowledgeSearchMode,
            AllowLongTermMemory: entity.AllowLongTermMemory);
    }

    public async Task<ImportAgentDefinitionResponseDto> ImportAsync(
        Guid userId,
        ImportAgentDefinitionRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureBuiltInDefinitionsSeededAsync(ct);

        var payload = request.Definition
            ?? throw ApiException.BadRequest("VALIDATION_ERROR", "导入定义不能为空");

        if (!string.Equals(payload.SchemaVersion?.Trim(), ExportSchemaVersion, StringComparison.Ordinal))
        {
            throw ApiException.BadRequest("AGENT_DEFINITION_UNSUPPORTED_SCHEMA", $"不支持的导入协议版本：{payload.SchemaVersion ?? "(empty)"}（当前仅支持 {ExportSchemaVersion}）");
        }

        var mode = (request.Mode?.Trim() ?? "create").ToLowerInvariant();
        if (mode is not ("create" or "overwrite"))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "导入模式仅支持 create 或 overwrite");
        }

        var slug = NormalizeAndValidateSlug(string.IsNullOrWhiteSpace(request.OverrideSlug) ? payload.Slug : request.OverrideSlug);
        var displayName = (string.IsNullOrWhiteSpace(request.OverrideDisplayName) ? payload.DisplayName : request.OverrideDisplayName).Trim();
        var warnings = new List<string>();

        var existing = await db.AgentDefinitions.FirstOrDefaultAsync(x => x.Slug == slug, ct);
        if (existing is not null && mode == "create")
        {
            throw ApiException.Conflict("AGENT_DEFINITION_SLUG_EXISTS", $"标识“{slug}”已存在，请选择覆盖模式或指定新的 Slug");
        }

        await EnsureUniqueAsync(slug, displayName, excludeId: existing?.Id, ct);

        // Resolve portable references by name/slug
        Guid? resolvedProviderId = null;
        string? resolvedModel = null;
        if (!string.IsNullOrWhiteSpace(payload.DefaultProviderName))
        {
            var matchedProvider = await db.AgentProviders.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Name == payload.DefaultProviderName.Trim(), ct);
            if (matchedProvider is null)
            {
                warnings.Add($"未找到模型供应商“{payload.DefaultProviderName}”，已自动清除默认模型绑定。");
            }
            else
            {
                resolvedProviderId = matchedProvider.Id;
                var providerModels = ParseStringList(matchedProvider.ModelsJson);
                if (!string.IsNullOrWhiteSpace(payload.DefaultModel)
                    && providerModels.Contains(payload.DefaultModel.Trim(), StringComparer.Ordinal))
                {
                    resolvedModel = payload.DefaultModel.Trim();
                }
                else if (!string.IsNullOrWhiteSpace(payload.DefaultModel))
                {
                    warnings.Add($"供应商“{matchedProvider.Name}”未包含模型“{payload.DefaultModel}”，已回退为默认模型。");
                    resolvedModel = matchedProvider.DefaultModel;
                }
            }
        }

        var allToolNames = GetAllBuiltinTools().Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var validBuiltinTools = new List<string>();
        foreach (var tool in payload.AllowedBuiltinTools ?? [])
        {
            var trimmed = tool?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) continue;
            if (allToolNames.Contains(trimmed))
            {
                validBuiltinTools.Add(trimmed);
            }
            else
            {
                warnings.Add($"当前环境未注册内置工具“{trimmed}”，已跳过。");
            }
        }

        var mcpSlugToId = await db.AgentMcpServers.AsNoTracking()
            .ToDictionaryAsync(m => m.Slug, m => m.Id, StringComparer.OrdinalIgnoreCase, ct);
        var resolvedMcpIds = new List<Guid>();
        foreach (var mcpSlug in payload.AllowedMcpServerSlugs ?? [])
        {
            var trimmed = mcpSlug?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) continue;
            if (mcpSlugToId.TryGetValue(trimmed, out var mcpId))
            {
                resolvedMcpIds.Add(mcpId);
            }
            else
            {
                warnings.Add($"未找到 MCP 服务“{trimmed}”，已跳过绑定。");
            }
        }

        var skillSlugToId = await db.AgentSkills.AsNoTracking()
            .ToDictionaryAsync(s => s.Slug, s => s.Id, StringComparer.OrdinalIgnoreCase, ct);
        var resolvedSkillIds = new List<Guid>();
        foreach (var skillSlug in payload.AllowedSkillSlugs ?? [])
        {
            var trimmed = skillSlug?.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) continue;
            if (skillSlugToId.TryGetValue(trimmed, out var skillId))
            {
                resolvedSkillIds.Add(skillId);
            }
            else
            {
                warnings.Add($"未找到运维手册“{trimmed}”，已跳过绑定。");
            }
        }

        var existingAgentSlugs = (await db.AgentDefinitions.AsNoTracking().Select(a => a.Slug).ToListAsync(ct))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var resolvedSubAgents = new List<string>();
        foreach (var subSlug in payload.SubAgentSlugs ?? [])
        {
            var trimmed = subSlug?.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(trimmed)) continue;
            if (string.Equals(trimmed, slug, StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add($"子智能体不能引用自身“{trimmed}”，已跳过。");
                continue;
            }
            if (existingAgentSlugs.Contains(trimmed))
            {
                resolvedSubAgents.Add(trimmed);
            }
            else
            {
                warnings.Add($"未找到子智能体“{trimmed}”，已跳过委托绑定。");
            }
        }

        var resolvedKbIds = new List<Guid>();
        if (payload.AllowedKnowledgeCollectionSlugs is { Count: > 0 } && knowledgeService is not null)
        {
            var kbSlugToId = (await knowledgeService.ListOptionsForToolingAsync(ct))
                .ToDictionary(k => k.Slug, k => k.Id, StringComparer.OrdinalIgnoreCase);
            foreach (var kbSlug in payload.AllowedKnowledgeCollectionSlugs)
            {
                var trimmed = kbSlug?.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;
                if (kbSlugToId.TryGetValue(trimmed, out var kbId))
                {
                    resolvedKbIds.Add(kbId);
                }
                else
                {
                    warnings.Add($"未找到向量知识库集合“{trimmed}”，已跳过绑定。");
                }
            }
        }

        var normalized = await ValidateAndNormalizeConfigAsync(
            slug: slug,
            displayName: displayName,
            description: payload.Description,
            systemInstructions: payload.SystemInstructions,
            icon: payload.Icon,
            category: payload.Category,
            requiredPermission: payload.RequiredPermission,
            suggestedPrompts: payload.SuggestedPrompts,
            defaultProviderId: resolvedProviderId,
            defaultModel: resolvedModel,
            defaultReasoningEffort: payload.DefaultReasoningEffort,
            temperatureOverride: payload.TemperatureOverride,
            maxOutputTokensOverride: payload.MaxOutputTokensOverride,
            maxToolRoundsOverride: payload.MaxToolRoundsOverride,
            builtinToolMode: payload.BuiltinToolMode,
            allowedBuiltinTools: validBuiltinTools,
            mcpBindingMode: payload.McpBindingMode,
            allowedMcpServerIds: resolvedMcpIds,
            skillBindingMode: payload.SkillBindingMode,
            allowedSkillIds: resolvedSkillIds,
            subAgentSlugs: resolvedSubAgents,
            allowHistoricalKnowledgeRag: payload.AllowHistoricalKnowledgeRag,
            allowTodoTracking: payload.AllowTodoTracking,
            allowContextCompaction: payload.AllowContextCompaction,
            forceApprovalForWriteTools: payload.ForceApprovalForWriteTools,
            isEnabled: payload.IsEnabled,
            sortOrder: payload.SortOrder,
            knowledgeBindingMode: payload.KnowledgeBindingMode,
            allowedKnowledgeCollectionIds: resolvedKbIds,
            knowledgeSearchMode: payload.KnowledgeSearchMode,
            allowLongTermMemory: payload.AllowLongTermMemory,
            ct: ct);

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        bool overwritten;
        AgentDefinitionRecord target;

        if (existing is not null)
        {
            overwritten = true;
            target = existing;
            ApplyNormalizedConfig(target, normalized);
            target.CurrentVersion += 1;
            target.UpdatedAtUtc = nowUtc;
            target.RowVersion = Guid.NewGuid();
        }
        else
        {
            overwritten = false;
            target = new AgentDefinitionRecord
            {
                Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
                Slug = slug,
                IsBuiltIn = false,
                OwnerModuleKey = null,
                CurrentVersion = 1,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc,
                RowVersion = Guid.NewGuid()
            };
            ApplyNormalizedConfig(target, normalized);
            db.AgentDefinitions.Add(target);
        }

        db.AgentDefinitionRevisions.Add(CreateRevision(
            target,
            version: target.CurrentVersion,
            changeSummary: overwritten ? "通过 JSON 声明式导入覆盖更新" : "通过 JSON 声明式导入创建",
            operatorUserId: actor.UserId,
            operatorName: actor.DisplayName,
            createdAtUtc: nowUtc));

        await db.SaveChangesAsync(ct);
        return new ImportAgentDefinitionResponseDto(
            Definition: await MapDetailAsync(target, ct),
            Overwritten: overwritten,
            Warnings: warnings);
    }

    public async Task<bool> IsModuleAvailableAsync(AgentDefinitionRecord definition, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(definition.OwnerModuleKey))
        {
            return true;
        }

        if (moduleStates is not null && !await moduleStates.IsEnabledAsync(definition.OwnerModuleKey, ct))
        {
            return false;
        }

        if (moduleAgentPolicies is not null
            && !string.Equals(definition.OwnerModuleKey, AgentsModule.ModuleKey, StringComparison.OrdinalIgnoreCase))
        {
            var policy = await moduleAgentPolicies.GetPolicyAsync(definition.OwnerModuleKey, ct);
            if (!policy.IsAiEnabled)
            {
                return false;
            }
        }

        return true;
    }

    public static List<string> ParseStringList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<string>>(json, StorageJsonOptions) ?? [];
    }

    public static List<Guid> ParseGuidList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<Guid>>(json, StorageJsonOptions) ?? [];
    }

    private static AgentDefinitionRecord BuildBuiltInEntity(AgentRegistration reg, int sortOrder, DateTime nowUtc)
    {
        var def = reg.Definition;
        var cap = reg.Capabilities;
        var defaultTools = def.DefaultAllowedTools ?? [];

        return new AgentDefinitionRecord
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
            Slug = def.Name,
            DisplayName = def.DisplayName,
            Description = def.Description,
            Icon = string.IsNullOrWhiteSpace(def.Icon) ? "RobotOutlined" : def.Icon,
            Category = string.IsNullOrWhiteSpace(def.Category) ? "operations" : def.Category,
            OwnerModuleKey = reg.OwnerModuleKey,
            IsBuiltIn = true,
            IsEnabled = true,
            SortOrder = sortOrder,
            RequiredPermission = def.RequiredPermission,
            SystemInstructions = def.SystemInstructions,
            SuggestedPromptsJson = JsonSerializer.Serialize(def.SuggestedPrompts, StorageJsonOptions),
            DefaultProviderId = null,
            DefaultModel = null,
            DefaultReasoningEffort = null,
            TemperatureOverride = null,
            MaxOutputTokensOverride = null,
            MaxToolRoundsOverride = null,
            BuiltinToolMode = defaultTools.Count > 0 ? AgentToolBindingModes.Selected : AgentToolBindingModes.All,
            AllowedBuiltinToolsJson = JsonSerializer.Serialize(defaultTools, StorageJsonOptions),
            McpBindingMode = cap.AllowMcpTools ? AgentToolBindingModes.All : AgentToolBindingModes.None,
            AllowedMcpServerIdsJson = "[]",
            SkillBindingMode = cap.AllowDatabaseSkills ? AgentToolBindingModes.All : AgentToolBindingModes.None,
            AllowedSkillIdsJson = "[]",
            KnowledgeBindingMode = cap.AllowHistoricalKnowledgeRag ? AgentToolBindingModes.All : AgentToolBindingModes.None,
            AllowedKnowledgeCollectionIdsJson = "[]",
            KnowledgeSearchMode = AgentKnowledgeSearchModes.BeforeAIInvoke,
            SubAgentSlugsJson = "[]",
            AllowHistoricalKnowledgeRag = cap.AllowHistoricalKnowledgeRag,
            AllowLongTermMemory = true,
            AllowTodoTracking = cap.AllowTodoTracking,
            AllowContextCompaction = cap.AllowContextCompaction,
            ForceApprovalForWriteTools = false,
            CurrentVersion = 1,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            RowVersion = Guid.NewGuid()
        };
    }

    private sealed record NormalizedConfig(
        string DisplayName,
        string Description,
        string Icon,
        string Category,
        string? RequiredPermission,
        string SystemInstructions,
        List<string> SuggestedPrompts,
        Guid? DefaultProviderId,
        string? DefaultModel,
        string? DefaultReasoningEffort,
        double? TemperatureOverride,
        int? MaxOutputTokensOverride,
        int? MaxToolRoundsOverride,
        string BuiltinToolMode,
        List<string> AllowedBuiltinTools,
        string McpBindingMode,
        List<Guid> AllowedMcpServerIds,
        string SkillBindingMode,
        List<Guid> AllowedSkillIds,
        string KnowledgeBindingMode,
        List<Guid> AllowedKnowledgeCollectionIds,
        string KnowledgeSearchMode,
        List<string> SubAgentSlugs,
        bool AllowHistoricalKnowledgeRag,
        bool AllowLongTermMemory,
        bool AllowTodoTracking,
        bool AllowContextCompaction,
        bool ForceApprovalForWriteTools,
        bool IsEnabled,
        int SortOrder);

    private async Task<NormalizedConfig> ValidateAndNormalizeConfigAsync(
        string slug,
        string displayName,
        string description,
        string systemInstructions,
        string? icon,
        string? category,
        string? requiredPermission,
        IReadOnlyList<string>? suggestedPrompts,
        Guid? defaultProviderId,
        string? defaultModel,
        string? defaultReasoningEffort,
        double? temperatureOverride,
        int? maxOutputTokensOverride,
        int? maxToolRoundsOverride,
        string? builtinToolMode,
        IReadOnlyList<string>? allowedBuiltinTools,
        string? mcpBindingMode,
        IReadOnlyList<Guid>? allowedMcpServerIds,
        string? skillBindingMode,
        IReadOnlyList<Guid>? allowedSkillIds,
        IReadOnlyList<string>? subAgentSlugs,
        bool allowHistoricalKnowledgeRag,
        bool allowTodoTracking,
        bool allowContextCompaction,
        bool forceApprovalForWriteTools,
        bool isEnabled,
        int sortOrder,
        string? knowledgeBindingMode = null,
        IReadOnlyList<Guid>? allowedKnowledgeCollectionIds = null,
        string? knowledgeSearchMode = null,
        bool allowLongTermMemory = true,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > 100)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "智能体名称长度需在 1 到 100 个字符之间",
                new Dictionary<string, string[]> { ["displayName"] = ["请输入有效的智能体名称"] });
        }

        var desc = description?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(desc) || desc.Length > 500)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "智能体简介长度需在 1 到 500 个字符之间",
                new Dictionary<string, string[]> { ["description"] = ["请输入有效的智能体简介"] });
        }

        var prompt = systemInstructions?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length > 32000)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "系统提示词（System Instructions）长度需在 1 到 32000 个字符之间",
                new Dictionary<string, string[]> { ["systemInstructions"] = ["请输入有效的系统提示词"] });
        }

        if (temperatureOverride is < 0.0 or > 2.0)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "采样温度覆盖必须在 0.0 到 2.0 之间",
                new Dictionary<string, string[]> { ["temperatureOverride"] = ["采样温度必须在 0.0 到 2.0 之间"] });
        }

        if (maxOutputTokensOverride is < 128 or > 32768)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "最大输出 Token 必须在 128 到 32768 之间",
                new Dictionary<string, string[]> { ["maxOutputTokensOverride"] = ["最大输出 Token 必须在 128 到 32768 之间"] });
        }

        if (maxToolRoundsOverride is < 1 or > 20)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "最大工具调用轮数必须在 1 到 20 之间",
                new Dictionary<string, string[]> { ["maxToolRoundsOverride"] = ["最大工具调用轮数必须在 1 到 20 之间"] });
        }

        // Validate reasoning effort if provided
        string? normalizedEffort = null;
        if (!string.IsNullOrWhiteSpace(defaultReasoningEffort))
        {
            var trimmedEffort = defaultReasoningEffort.Trim().ToLowerInvariant();
            _ = AgentRuntimeService.ParseReasoningEffort(trimmedEffort);
            normalizedEffort = trimmedEffort == "auto" ? null : trimmedEffort;
        }

        // Validate default provider & model binding
        string? normalizedModel = string.IsNullOrWhiteSpace(defaultModel) ? null : defaultModel.Trim();
        if (defaultProviderId.HasValue)
        {
            var provider = await db.AgentProviders.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == defaultProviderId.Value, ct)
                ?? throw ApiException.BadRequest("AGENT_PROVIDER_NOT_FOUND", "指定的默认模型供应商不存在",
                    new Dictionary<string, string[]> { ["defaultProviderId"] = ["请选择有效的模型供应商"] });

            var providerModels = ParseStringList(provider.ModelsJson);
            if (normalizedModel is null)
            {
                normalizedModel = provider.DefaultModel;
            }
            else if (!providerModels.Contains(normalizedModel, StringComparer.Ordinal))
            {
                throw ApiException.BadRequest("AGENT_MODEL_NOT_ALLOWED", $"模型“{normalizedModel}”不在供应商“{provider.Name}”的模型列表中",
                    new Dictionary<string, string[]> { ["defaultModel"] = ["请选择该供应商支持的模型"] });
            }
        }
        else
        {
            normalizedModel = null;
        }

        // Validate binding modes
        var normalizedBuiltinMode = NormalizeMode(builtinToolMode, ValidBuiltinToolModes, AgentToolBindingModes.Selected, "builtinToolMode");
        var normalizedMcpMode = NormalizeMode(mcpBindingMode, ValidResourceBindingModes, AgentToolBindingModes.None, "mcpBindingMode");
        var normalizedSkillMode = NormalizeMode(skillBindingMode, ValidResourceBindingModes, AgentToolBindingModes.All, "skillBindingMode");
        var normalizedKbMode = NormalizeMode(knowledgeBindingMode, ValidResourceBindingModes, AgentToolBindingModes.None, "knowledgeBindingMode");
        var normalizedKbSearchMode = NormalizeMode(knowledgeSearchMode, ValidKnowledgeSearchModes, AgentKnowledgeSearchModes.BeforeAIInvoke, "knowledgeSearchMode");
        var normalizedKbIds = (allowedKnowledgeCollectionIds ?? []).Distinct().ToList();

        var knownTools = GetAllBuiltinTools().Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var normalizedBuiltinTools = (allowedBuiltinTools ?? [])
            .Select(t => t?.Trim() ?? string.Empty)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var unknownTool = normalizedBuiltinTools.FirstOrDefault(t => !knownTools.Contains(t));
        if (unknownTool is not null)
        {
            throw ApiException.BadRequest("AGENT_TOOL_NOT_FOUND", $"内置工具“{unknownTool}”未在系统中注册",
                new Dictionary<string, string[]> { ["allowedBuiltinTools"] = [$"未知的内置工具：{unknownTool}"] });
        }

        var normalizedMcpIds = (allowedMcpServerIds ?? []).Distinct().ToList();
        if (normalizedMcpMode == AgentToolBindingModes.Selected && normalizedMcpIds.Count > 0)
        {
            var existingMcpIds = (await db.AgentMcpServers.AsNoTracking()
                .Where(m => normalizedMcpIds.Contains(m.Id))
                .Select(m => m.Id)
                .ToListAsync(ct)).ToHashSet();
            var missingMcp = normalizedMcpIds.FirstOrDefault(id => !existingMcpIds.Contains(id));
            if (missingMcp != Guid.Empty)
            {
                throw ApiException.BadRequest("AGENT_MCP_NOT_FOUND", $"指定的 MCP 服务（{missingMcp:D}）不存在");
            }
        }

        var normalizedSkillIds = (allowedSkillIds ?? []).Distinct().ToList();
        if (normalizedSkillMode == AgentToolBindingModes.Selected && normalizedSkillIds.Count > 0)
        {
            var existingSkillIds = (await db.AgentSkills.AsNoTracking()
                .Where(s => normalizedSkillIds.Contains(s.Id))
                .Select(s => s.Id)
                .ToListAsync(ct)).ToHashSet();
            var missingSkill = normalizedSkillIds.FirstOrDefault(id => !existingSkillIds.Contains(id));
            if (missingSkill != Guid.Empty)
            {
                throw ApiException.BadRequest("AGENT_SKILL_NOT_FOUND", $"指定的运维手册（{missingSkill:D}）不存在");
            }
        }

        // Validate sub-agent references and check for cycles in the delegation graph
        var normalizedSubAgents = (subAgentSlugs ?? [])
            .Select(s => s?.Trim().ToLowerInvariant() ?? string.Empty)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (normalizedSubAgents.Count > 8)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "单个智能体最多挂载 8 个子智能体");
        }

        if (normalizedSubAgents.Contains(slug, StringComparer.OrdinalIgnoreCase))
        {
            throw ApiException.Conflict("AGENT_DEFINITION_SUBAGENT_CYCLE", "智能体不能将自身配置为子智能体");
        }

        if (normalizedSubAgents.Count > 0)
        {
            var allDefs = await db.AgentDefinitions.AsNoTracking()
                .Select(d => new { d.Slug, d.SubAgentSlugsJson })
                .ToListAsync(ct);
            var adjacency = allDefs.ToDictionary(
                d => d.Slug,
                d => ParseStringList(d.SubAgentSlugsJson),
                StringComparer.OrdinalIgnoreCase);

            foreach (var sub in normalizedSubAgents)
            {
                if (!adjacency.ContainsKey(sub))
                {
                    throw ApiException.BadRequest("AGENT_SUBAGENT_NOT_FOUND", $"子智能体“{sub}”不存在",
                        new Dictionary<string, string[]> { ["subAgentSlugs"] = [$"未找到子智能体：{sub}"] });
                }
            }

            adjacency[slug] = normalizedSubAgents;
            if (HasDelegationCycle(slug, adjacency))
            {
                throw ApiException.Conflict("AGENT_DEFINITION_SUBAGENT_CYCLE", "检测到子智能体循环委托关系，请调整委托配置后重试");
            }
        }

        var normalizedPrompts = (suggestedPrompts ?? [])
            .Select(p => p?.Trim() ?? string.Empty)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => p.Length > 300 ? p[..300] : p)
            .Distinct(StringComparer.Ordinal)
            .Take(8)
            .ToList();

        var normalizedIcon = string.IsNullOrWhiteSpace(icon) ? "RobotOutlined" : icon.Trim();
        var normalizedCategory = string.IsNullOrWhiteSpace(category) ? "operations" : category.Trim();
        var normalizedPermission = string.IsNullOrWhiteSpace(requiredPermission) ? null : requiredPermission.Trim();

        return new NormalizedConfig(
            DisplayName: displayName,
            Description: desc,
            Icon: normalizedIcon.Length > 48 ? normalizedIcon[..48] : normalizedIcon,
            Category: normalizedCategory.Length > 48 ? normalizedCategory[..48] : normalizedCategory,
            RequiredPermission: normalizedPermission,
            SystemInstructions: prompt,
            SuggestedPrompts: normalizedPrompts,
            DefaultProviderId: defaultProviderId,
            DefaultModel: normalizedModel,
            DefaultReasoningEffort: normalizedEffort,
            TemperatureOverride: temperatureOverride,
            MaxOutputTokensOverride: maxOutputTokensOverride,
            MaxToolRoundsOverride: maxToolRoundsOverride,
            BuiltinToolMode: normalizedBuiltinMode,
            AllowedBuiltinTools: normalizedBuiltinTools,
            McpBindingMode: normalizedMcpMode,
            AllowedMcpServerIds: normalizedMcpMode == AgentToolBindingModes.Selected ? normalizedMcpIds : [],
            SkillBindingMode: normalizedSkillMode,
            AllowedSkillIds: normalizedSkillMode == AgentToolBindingModes.Selected ? normalizedSkillIds : [],
            KnowledgeBindingMode: normalizedKbMode,
            AllowedKnowledgeCollectionIds: normalizedKbMode == AgentToolBindingModes.Selected ? normalizedKbIds : [],
            KnowledgeSearchMode: normalizedKbSearchMode,
            SubAgentSlugs: normalizedSubAgents,
            AllowHistoricalKnowledgeRag: allowHistoricalKnowledgeRag,
            AllowLongTermMemory: allowLongTermMemory,
            AllowTodoTracking: allowTodoTracking,
            AllowContextCompaction: allowContextCompaction,
            ForceApprovalForWriteTools: forceApprovalForWriteTools,
            IsEnabled: isEnabled,
            SortOrder: sortOrder);
    }

    private static void ApplyNormalizedConfig(AgentDefinitionRecord entity, NormalizedConfig c)
    {
        entity.DisplayName = c.DisplayName;
        entity.Description = c.Description;
        entity.Icon = c.Icon;
        entity.Category = c.Category;
        entity.RequiredPermission = c.RequiredPermission;
        entity.SystemInstructions = c.SystemInstructions;
        entity.SuggestedPromptsJson = JsonSerializer.Serialize(c.SuggestedPrompts, StorageJsonOptions);
        entity.DefaultProviderId = c.DefaultProviderId;
        entity.DefaultModel = c.DefaultModel;
        entity.DefaultReasoningEffort = c.DefaultReasoningEffort;
        entity.TemperatureOverride = c.TemperatureOverride;
        entity.MaxOutputTokensOverride = c.MaxOutputTokensOverride;
        entity.MaxToolRoundsOverride = c.MaxToolRoundsOverride;
        entity.BuiltinToolMode = c.BuiltinToolMode;
        entity.AllowedBuiltinToolsJson = JsonSerializer.Serialize(c.AllowedBuiltinTools, StorageJsonOptions);
        entity.McpBindingMode = c.McpBindingMode;
        entity.AllowedMcpServerIdsJson = JsonSerializer.Serialize(c.AllowedMcpServerIds, StorageJsonOptions);
        entity.SkillBindingMode = c.SkillBindingMode;
        entity.AllowedSkillIdsJson = JsonSerializer.Serialize(c.AllowedSkillIds, StorageJsonOptions);
        entity.KnowledgeBindingMode = c.KnowledgeBindingMode;
        entity.AllowedKnowledgeCollectionIdsJson = JsonSerializer.Serialize(c.AllowedKnowledgeCollectionIds, StorageJsonOptions);
        entity.KnowledgeSearchMode = c.KnowledgeSearchMode;
        entity.SubAgentSlugsJson = JsonSerializer.Serialize(c.SubAgentSlugs, StorageJsonOptions);
        entity.AllowHistoricalKnowledgeRag = c.AllowHistoricalKnowledgeRag;
        entity.AllowLongTermMemory = c.AllowLongTermMemory;
        entity.AllowTodoTracking = c.AllowTodoTracking;
        entity.AllowContextCompaction = c.AllowContextCompaction;
        entity.ForceApprovalForWriteTools = c.ForceApprovalForWriteTools;
        entity.IsEnabled = c.IsEnabled;
        entity.SortOrder = c.SortOrder;
    }

    private static AgentDefinitionRevisionRecord CreateRevision(
        AgentDefinitionRecord entity,
        int version,
        string changeSummary,
        Guid? operatorUserId,
        string? operatorName,
        DateTime createdAtUtc)
    {
        var snapshot = new AgentDefinitionSnapshotDto(
            Slug: entity.Slug,
            DisplayName: entity.DisplayName,
            Description: entity.Description,
            Icon: entity.Icon,
            Category: entity.Category,
            RequiredPermission: entity.RequiredPermission,
            SystemInstructions: entity.SystemInstructions,
            SuggestedPrompts: ParseStringList(entity.SuggestedPromptsJson),
            DefaultProviderId: entity.DefaultProviderId,
            DefaultModel: entity.DefaultModel,
            DefaultReasoningEffort: entity.DefaultReasoningEffort,
            TemperatureOverride: entity.TemperatureOverride,
            MaxOutputTokensOverride: entity.MaxOutputTokensOverride,
            MaxToolRoundsOverride: entity.MaxToolRoundsOverride,
            BuiltinToolMode: entity.BuiltinToolMode,
            AllowedBuiltinTools: ParseStringList(entity.AllowedBuiltinToolsJson),
            McpBindingMode: entity.McpBindingMode,
            AllowedMcpServerIds: ParseGuidList(entity.AllowedMcpServerIdsJson),
            SkillBindingMode: entity.SkillBindingMode,
            AllowedSkillIds: ParseGuidList(entity.AllowedSkillIdsJson),
            SubAgentSlugs: ParseStringList(entity.SubAgentSlugsJson),
            AllowHistoricalKnowledgeRag: entity.AllowHistoricalKnowledgeRag,
            AllowTodoTracking: entity.AllowTodoTracking,
            AllowContextCompaction: entity.AllowContextCompaction,
            ForceApprovalForWriteTools: entity.ForceApprovalForWriteTools,
            IsEnabled: entity.IsEnabled,
            SortOrder: entity.SortOrder,
            KnowledgeBindingMode: entity.KnowledgeBindingMode,
            AllowedKnowledgeCollectionIds: ParseGuidList(entity.AllowedKnowledgeCollectionIdsJson),
            KnowledgeSearchMode: entity.KnowledgeSearchMode,
            AllowLongTermMemory: entity.AllowLongTermMemory);

        return new AgentDefinitionRevisionRecord
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(createdAtUtc, TimeSpan.Zero)),
            AgentDefinitionId = entity.Id,
            Version = version,
            ChangeSummary = changeSummary.Length > 200 ? changeSummary[..200] : changeSummary,
            SnapshotJson = JsonSerializer.Serialize(snapshot, StorageJsonOptions),
            OperatorUserId = operatorUserId,
            OperatorName = operatorName,
            CreatedAtUtc = createdAtUtc
        };
    }

    private static AgentDefinitionSnapshotDto DeserializeSnapshot(string snapshotJson) =>
        JsonSerializer.Deserialize<AgentDefinitionSnapshotDto>(snapshotJson, StorageJsonOptions)
        ?? throw new InvalidOperationException("Failed to deserialize AgentDefinitionSnapshotDto.");

    private async Task<AgentDefinitionDetailDto> MapDetailAsync(AgentDefinitionRecord x, CancellationToken ct)
    {
        string? defaultProviderName = null;
        if (x.DefaultProviderId.HasValue)
        {
            defaultProviderName = await db.AgentProviders.AsNoTracking()
                .Where(p => p.Id == x.DefaultProviderId.Value)
                .Select(p => p.Name)
                .FirstOrDefaultAsync(ct);
        }

        return new AgentDefinitionDetailDto(
            Id: x.Id,
            Slug: x.Slug,
            DisplayName: x.DisplayName,
            Description: x.Description,
            Icon: x.Icon,
            Category: x.Category,
            OwnerModuleKey: x.OwnerModuleKey,
            IsBuiltIn: x.IsBuiltIn,
            IsEnabled: x.IsEnabled,
            SortOrder: x.SortOrder,
            RequiredPermission: x.RequiredPermission,
            SystemInstructions: x.SystemInstructions,
            SuggestedPrompts: ParseStringList(x.SuggestedPromptsJson),
            DefaultProviderId: x.DefaultProviderId,
            DefaultProviderName: defaultProviderName,
            DefaultModel: x.DefaultModel,
            DefaultReasoningEffort: x.DefaultReasoningEffort,
            TemperatureOverride: x.TemperatureOverride,
            MaxOutputTokensOverride: x.MaxOutputTokensOverride,
            MaxToolRoundsOverride: x.MaxToolRoundsOverride,
            BuiltinToolMode: x.BuiltinToolMode,
            AllowedBuiltinTools: ParseStringList(x.AllowedBuiltinToolsJson),
            McpBindingMode: x.McpBindingMode,
            AllowedMcpServerIds: ParseGuidList(x.AllowedMcpServerIdsJson),
            SkillBindingMode: x.SkillBindingMode,
            AllowedSkillIds: ParseGuidList(x.AllowedSkillIdsJson),
            SubAgentSlugs: ParseStringList(x.SubAgentSlugsJson),
            AllowHistoricalKnowledgeRag: x.AllowHistoricalKnowledgeRag,
            AllowTodoTracking: x.AllowTodoTracking,
            AllowContextCompaction: x.AllowContextCompaction,
            ForceApprovalForWriteTools: x.ForceApprovalForWriteTools,
            CurrentVersion: x.CurrentVersion,
            CreatedAtUtc: x.CreatedAtUtc,
            UpdatedAtUtc: x.UpdatedAtUtc,
            RowVersion: x.RowVersion.ToString("D"),
            KnowledgeBindingMode: x.KnowledgeBindingMode,
            AllowedKnowledgeCollectionIds: ParseGuidList(x.AllowedKnowledgeCollectionIdsJson),
            KnowledgeSearchMode: x.KnowledgeSearchMode,
            AllowLongTermMemory: x.AllowLongTermMemory);
    }

    private async Task EnsureUniqueAsync(string slug, string displayName, Guid? excludeId, CancellationToken ct)
    {
        var existing = await db.AgentDefinitions.AsNoTracking()
            .Where(x => !excludeId.HasValue || x.Id != excludeId.Value)
            .Select(x => new { x.Slug, x.DisplayName })
            .ToListAsync(ct);

        if (existing.Any(x => string.Equals(x.Slug, slug, StringComparison.OrdinalIgnoreCase)))
        {
            throw ApiException.Conflict("AGENT_DEFINITION_SLUG_EXISTS", $"智能体标识“{slug}”已存在");
        }

        if (existing.Any(x => string.Equals(x.DisplayName, displayName, StringComparison.OrdinalIgnoreCase)))
        {
            throw ApiException.Conflict("AGENT_DEFINITION_NAME_EXISTS", $"智能体名称“{displayName}”已存在");
        }
    }

    private static string NormalizeAndValidateSlug(string? raw)
    {
        var slug = (raw ?? string.Empty).Trim().ToLowerInvariant();
        if (!SlugRegex().IsMatch(slug))
        {
            throw ApiException.BadRequest(
                "VALIDATION_ERROR",
                "智能体标识（Slug）须为 2-64 位小写字母、数字、连字符或下划线，且以字母或数字开头",
                new Dictionary<string, string[]> { ["slug"] = ["Slug 格式不合法"] });
        }

        return slug;
    }

    private static string NormalizeMode(string? raw, HashSet<string> allowed, string fallback, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var trimmed = raw.Trim();
        foreach (var candidate in allowed)
        {
            if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        throw ApiException.BadRequest("VALIDATION_ERROR", $"不支持的绑定模式：{trimmed}",
            new Dictionary<string, string[]> { [fieldName] = [$"仅支持：{string.Join(" / ", allowed)}"] });
    }

    private static bool HasDelegationCycle(string startSlug, Dictionary<string, List<string>> adjacency)
    {
        var visiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        bool Dfs(string node)
        {
            if (!visiting.Add(node))
            {
                return true;
            }

            if (adjacency.TryGetValue(node, out var neighbors))
            {
                foreach (var next in neighbors)
                {
                    if (visited.Contains(next))
                    {
                        continue;
                    }

                    if (Dfs(next))
                    {
                        return true;
                    }
                }
            }

            visiting.Remove(node);
            visited.Add(node);
            return false;
        }

        return Dfs(startSlug);
    }

    private static int CountJsonArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return 0;
        }

        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.GetArrayLength() : 0;
    }
}
