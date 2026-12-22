using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.CacheManagement.Dtos;
using EnterpriseAdmin.Api.Modules.CacheManagement.Services;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.System.Agents;

public sealed class SystemAgentTools(
    IAuthorizationScopeService authScope,
    CacheManagementService cacheService,
    ModuleStateService moduleStates)
{
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<string> GetCacheOverviewAsync(IAgentUserContext user, CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, SystemModule.CacheRead, ct))
        {
            return Deny(SystemModule.CacheRead);
        }

        try
        {
            var overview = await cacheService.GetOverviewAsync(user.UserId, ct);
            return Serialize(overview);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    public async Task<string> PreviewCacheRegionAsync(IAgentUserContext user, string regionKey, CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, SystemModule.CacheRead, ct))
        {
            return Deny(SystemModule.CacheRead);
        }

        try
        {
            var preview = await cacheService.PreviewRegionAsync(
                new CacheRegionCommand(user.UserId, regionKey), ct);
            return Serialize(preview);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    public async Task<string> ListModuleStatesAsync(IAgentUserContext user, CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, SystemModule.ModulesRead, ct))
        {
            return Deny(SystemModule.ModulesRead);
        }

        try
        {
            var statuses = await moduleStates.ListAsync(user.UserId, ct);
            return Serialize(statuses);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    public async Task<string> EvictCacheTargetAsync(
        IAgentUserContext user,
        string regionKey,
        string targetId,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, SystemModule.CacheManage, ct))
        {
            return Deny(SystemModule.CacheManage);
        }

        if (string.IsNullOrWhiteSpace(regionKey) || string.IsNullOrWhiteSpace(targetId))
        {
            return "Invalid argument: regionKey and targetId are required.";
        }

        try
        {
            var result = await cacheService.EvictTargetAsync(
                new EvictCacheTargetCommand(
                    user.UserId,
                    regionKey.Trim(),
                    new EvictCacheTargetRequest(targetId.Trim()),
                    user.TraceId),
                ct);
            return Serialize(result);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    private async Task<bool> HasLivePermissionAsync(Guid userId, string permissionCode, CancellationToken ct)
    {
        var userContext = await authScope.GetCurrentUserContextAsync(userId, ct);
        return userContext.PermissionCodes.Contains(permissionCode, StringComparer.Ordinal);
    }

    private static string Deny(string requiredPermission) =>
        $"Access denied: missing required permission '{requiredPermission}'.";

    private static string Serialize(object value) =>
        JsonSerializer.Serialize(value, CompactJson);
}

public sealed class SystemAgentToolProvider(SystemAgentTools tools) : IAgentToolCatalogProvider
{
    public const string ModuleKey = "system";

    internal static readonly IReadOnlyList<ModuleAgentToolSpec> DeclaredSpecs =
    [
        new("get_cache_overview", "cache", SystemModule.CacheRead, false, "查看进程内缓存后端统计、命中率及各受管缓存域（认证、模块、字典/参数）运行态指标。"),
        new("preview_cache_region", "cache", SystemModule.CacheRead, false, "只读预览指定非敏感公共缓存域的内容摘要（安全敏感认证域自动拒绝）。"),
        new("list_module_states", "modules", SystemModule.ModulesRead, false, "查看所有已注册系统模块的运行状态（Enabled/Draining/Disabled/PendingRestart/ConfigError）与健康检查结果。"),
        new("evict_cache_target", "cache", SystemModule.CacheManage, true, "精准清理指定缓存域中的目标键（写操作，受 HITL 人工审批与审计保护）。")
    ];

    private static readonly IReadOnlyList<AgentToolCatalogItem> CatalogItems = DeclaredSpecs
        .Select(s => new AgentToolCatalogItem(s.Name, s.Description ?? s.Name, s.RequiredPermission, s.IsWriteOperation, s.Category, ModuleKey))
        .ToList();

    public string OwnerModuleKey => ModuleKey;

    public IReadOnlyList<AgentToolCatalogItem> DescribeTools() => CatalogItems;

    public IReadOnlyList<AgentToolDescriptor> CreateTools(
        IAgentUserContext userContext,
        IReadOnlySet<string>? allowedToolNames,
        bool requireApprovalForWriteTools)
    {
        bool IsAllowed(string name) => allowedToolNames is null || allowedToolNames.Contains(name);
        var list = new List<AgentToolDescriptor>();

        if (userContext.HasPermission(SystemModule.CacheRead))
        {
            if (IsAllowed("get_cache_overview"))
            {
                list.Add(new AgentToolDescriptor(
                    AIFunctionFactory.Create(
                        (CancellationToken ct) => tools.GetCacheOverviewAsync(userContext, ct),
                        name: "get_cache_overview",
                        description: "Gets cache backend statistics, hit ratios, and per-region telemetry."),
                    new AgentToolMetadata("get_cache_overview", DeclaredSpecs[0].Description!, SystemModule.CacheRead, false, "cache")));
            }

            if (IsAllowed("preview_cache_region"))
            {
                list.Add(new AgentToolDescriptor(
                    AIFunctionFactory.Create(
                        ([Description("The cache region key to preview (only non-sensitive public regions are allowed).")] string regionKey, CancellationToken ct) =>
                            tools.PreviewCacheRegionAsync(userContext, regionKey, ct),
                        name: "preview_cache_region",
                        description: "Previews non-sensitive public cache region items (security-sensitive regions are denied automatically)."),
                    new AgentToolMetadata("preview_cache_region", DeclaredSpecs[1].Description!, SystemModule.CacheRead, false, "cache")));
            }
        }

        if (userContext.HasPermission(SystemModule.ModulesRead) && IsAllowed("list_module_states"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (CancellationToken ct) => tools.ListModuleStatesAsync(userContext, ct),
                    name: "list_module_states",
                    description: "Lists runtime status, dependencies, and health diagnostics of all registered modules."),
                new AgentToolMetadata("list_module_states", DeclaredSpecs[2].Description!, SystemModule.ModulesRead, false, "modules")));
        }

        if (userContext.HasPermission(SystemModule.CacheManage) && IsAllowed("evict_cache_target"))
        {
            var evictFn = AIFunctionFactory.Create(
                (
                    [Description("Cache region key supporting targeted eviction.")] string regionKey,
                    [Description("Target identifier within the cache region (1-128 chars).")] string targetId,
                    CancellationToken ct) =>
                    tools.EvictCacheTargetAsync(userContext, regionKey, targetId, ct),
                name: "evict_cache_target",
                description: "Evicts a specific target key inside a cache region. Requires cache.manage permission.");

            list.Add(new AgentToolDescriptor(
                EnterpriseAgentFactory.WrapWriteTool(evictFn, requireApprovalForWriteTools),
                new AgentToolMetadata("evict_cache_target", DeclaredSpecs[3].Description!, SystemModule.CacheManage, requireApprovalForWriteTools, "cache")));
        }

        return list;
    }
}
