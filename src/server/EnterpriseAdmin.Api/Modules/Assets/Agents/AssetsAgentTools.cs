using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Assets.Dtos;
using EnterpriseAdmin.Api.Modules.Assets.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.Assets.Agents;

public sealed class AssetsAgentTools(
    IAuthorizationScopeService authScope,
    AssetService assetService)
{
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<string> ListAssetsAsync(
        IAgentUserContext user,
        string? keyword,
        bool? isActive,
        int limit,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, AssetsModule.Read, ct))
        {
            return $"Access denied: missing required permission '{AssetsModule.Read}'.";
        }

        try
        {
            var paged = await assetService.ListAsync(
                new AssetListQuery(
                    user.UserId,
                    keyword,
                    isActive,
                    Page: 1,
                    PageSize: Math.Clamp(limit <= 0 ? 10 : limit, 1, 20)),
                ct);
            return JsonSerializer.Serialize(new
            {
                paged.Total,
                ReturnedCount = paged.Items.Count,
                paged.Items
            }, CompactJson);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    public async Task<string> GetAssetDetailAsync(
        IAgentUserContext user,
        string assetId,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, AssetsModule.Read, ct))
        {
            return $"Access denied: missing required permission '{AssetsModule.Read}'.";
        }

        if (!Guid.TryParse(assetId?.Trim(), out var parsedId))
        {
            return "Invalid argument: assetId must be a valid GUID.";
        }

        try
        {
            var detail = await assetService.GetByIdAsync(new AssetLookupQuery(user.UserId, parsedId), ct);
            return JsonSerializer.Serialize(detail, CompactJson);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    public async Task<string> DeactivateAssetAsync(
        IAgentUserContext user,
        string assetId,
        string rowVersion,
        string? reason,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, AssetsModule.Manage, ct))
        {
            return $"Access denied: missing required permission '{AssetsModule.Manage}'.";
        }

        if (!Guid.TryParse(assetId?.Trim(), out var parsedId))
        {
            return "Invalid argument: assetId must be a valid GUID.";
        }

        if (string.IsNullOrWhiteSpace(rowVersion))
        {
            return "Invalid argument: rowVersion is required. Call get_asset_detail first to obtain the latest rowVersion.";
        }

        try
        {
            var updated = await assetService.DeactivateAsync(
                new DeactivateAssetCommand(
                    user.UserId,
                    user.TraceId,
                    parsedId,
                    new DeactivateAssetRequest(rowVersion.Trim(), reason)),
                ct);
            return JsonSerializer.Serialize(updated, CompactJson);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    private async Task<bool> HasLivePermissionAsync(Guid userId, string permissionCode, CancellationToken ct)
    {
        var live = await authScope.GetCurrentUserContextAsync(userId, ct);
        return live.PermissionCodes.Contains(permissionCode, StringComparer.Ordinal);
    }
}

public sealed class AssetsAgentToolProvider(AssetsAgentTools tools) : IAgentToolCatalogProvider
{
    public const string ModuleKey = "assets";
    public const string AssistantAgentSlug = "asset-assistant";

    internal static readonly IReadOnlyList<ModuleAgentToolSpec> DeclaredSpecs =
    [
        new("list_assets", "assets", AssetsModule.Read, false, "按当前用户部门数据范围查询资产台账列表（支持编码/名称/分类关键字与在用状态过滤）。"),
        new("get_asset_detail", "assets", AssetsModule.Read, false, "按资产 ID 查询资产详情、归属部门、备注与并发版本号。"),
        new("deactivate_asset", "assets", AssetsModule.Manage, true, "停用指定资产（写操作，默认需在模块管理开启写工具且受 HITL 审批保护）。")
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

        if (userContext.HasPermission(AssetsModule.Read))
        {
            if (IsAllowed("list_assets"))
            {
                list.Add(new AgentToolDescriptor(
                    AIFunctionFactory.Create(
                        (
                            [Description("Optional keyword matching asset code, name, or category.")] string? keyword = null,
                            [Description("Optional filter: true for active assets, false for inactive assets.")] bool? isActive = null,
                            [Description("Max assets to return (1-20, default 10).")] int limit = 10,
                            CancellationToken ct = default) =>
                            tools.ListAssetsAsync(userContext, keyword, isActive, limit, ct),
                        name: "list_assets",
                        description: "Lists assets within the caller's real-time department scope."),
                    new AgentToolMetadata("list_assets", DeclaredSpecs[0].Description!, AssetsModule.Read, false, "assets")));
            }

            if (IsAllowed("get_asset_detail"))
            {
                list.Add(new AgentToolDescriptor(
                    AIFunctionFactory.Create(
                        ([Description("The GUID of the asset.")] string assetId, CancellationToken ct) =>
                            tools.GetAssetDetailAsync(userContext, assetId, ct),
                        name: "get_asset_detail",
                        description: "Gets asset details including notes and latest RowVersion."),
                    new AgentToolMetadata("get_asset_detail", DeclaredSpecs[1].Description!, AssetsModule.Read, false, "assets")));
            }
        }

        if (userContext.HasPermission(AssetsModule.Manage) && IsAllowed("deactivate_asset"))
        {
            var deactivateFn = AIFunctionFactory.Create(
                (
                    [Description("The GUID of the asset to deactivate.")] string assetId,
                    [Description("Latest concurrency RowVersion obtained from get_asset_detail.")] string rowVersion,
                    [Description("Optional deactivation reason.")] string? reason = null,
                    CancellationToken ct = default) =>
                    tools.DeactivateAssetAsync(userContext, assetId, rowVersion, reason, ct),
                name: "deactivate_asset",
                description: "Deactivates an active asset. Requires assets.manage permission and latest rowVersion.");

            list.Add(new AgentToolDescriptor(
                EnterpriseAgentFactory.WrapWriteTool(deactivateFn, requireApprovalForWriteTools),
                new AgentToolMetadata("deactivate_asset", DeclaredSpecs[2].Description!, AssetsModule.Manage, requireApprovalForWriteTools, "assets")));
        }

        return list;
    }
}

public sealed class AssetsAgentContextEnricher(
    IAuthorizationScopeService authScope,
    AssetService assetService) : IAgentContextEnricher
{
    public string ModuleKey => AssetsAgentToolProvider.ModuleKey;

    public bool CanHandle(string? entityType) =>
        string.Equals(entityType, "AssetItem", StringComparison.OrdinalIgnoreCase);

    public async Task<AgentContextSnippet?> EnrichAsync(
        AgentPageContext pageContext,
        IAgentUserContext userContext,
        CancellationToken ct)
    {
        if (!Guid.TryParse(pageContext.EntityId?.Trim(), out var assetId))
        {
            return null;
        }

        var live = await authScope.GetCurrentUserContextAsync(userContext.UserId, ct);
        if (!live.PermissionCodes.Contains(AssetsModule.Read, StringComparer.Ordinal))
        {
            return null;
        }

        AssetDetailDto detail;
        try
        {
            detail = await assetService.GetByIdAsync(new AssetLookupQuery(userContext.UserId, assetId), ct);
        }
        catch (ApiException)
        {
            return null;
        }

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- AssetId: {detail.Id:D}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- AssetCode / Name: `{detail.AssetCode}` / {detail.Name}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Category / Department: {detail.Category} / {detail.DepartmentName}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- Status: {(detail.IsActive ? "Active" : "Inactive")}");
        if (!string.IsNullOrWhiteSpace(detail.Notes))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Notes: {detail.Notes}");
        }
        sb.AppendLine(CultureInfo.InvariantCulture, $"- RowVersion: {detail.RowVersion}");

        return new AgentContextSnippet(
            ModuleKey: ModuleKey,
            EntityType: "AssetItem",
            Title: $"资产 {detail.AssetCode} · {detail.Name}",
            SummaryMarkdown: sb.ToString().TrimEnd());
    }
}
