using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Api.Modules.Assets.Agents;
using EnterpriseAdmin.Api.Modules.Assets.Services;
using EnterpriseAdmin.Api.Modules.Assets.Persistence;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Assets;

public static class AssetsModule
{
    public const string Read = "assets.read";
    public const string Manage = "assets.manage";

    public static readonly ModuleManifest Manifest = new(
        Key: "assets",
        DisplayName: "资产台账（模块接入样板）",
        Permissions:
        [
            new(Read, "assets", "read", "查看资产台账", true),
            new(Manage, "assets", "manage", "管理资产台账", true),
        ],
        Menus:
        [
            new("menu.assets", MenuType.Menu, "资产台账", null, "/assets", "AssetListPage", "DatabaseOutlined", Read, 80, EnabledInProductionMenuByDefault: false),
            new("btn.assets.create", MenuType.Button, "新建资产", "menu.assets", null, null, null, Manage, 10, EnabledInProductionMenuByDefault: false),
            new("btn.assets.edit", MenuType.Button, "编辑资产", "menu.assets", null, null, null, Manage, 20, EnabledInProductionMenuByDefault: false),
            new("btn.assets.deactivate", MenuType.Button, "停用资产", "menu.assets", null, null, null, Manage, 30, EnabledInProductionMenuByDefault: false),
            new("btn.assets.delete", MenuType.Button, "删除资产", "menu.assets", null, null, null, Manage, 40, EnabledInProductionMenuByDefault: false),
        ],

AuditMetadataKeys: ["assetCode"],
        IsRequired: false,
        Dependencies: ["core", "organization", "permissions"],
        Agent: new ModuleAgentSpec(
            Tools: AssetsAgentToolProvider.DeclaredSpecs,
            BuiltInAgentSlugs: [AssetsAgentToolProvider.AssistantAgentSlug],
            QuickActions:
            [
                new(
                    Code: "assets.ai_inventory_summary",
                    TitleKey: "agents.quickActionAssetsInventory",
                    TargetRoutePattern: "/assets",
                    DefaultAgentSlug: AssetsAgentToolProvider.AssistantAgentSlug,
                    PromptTemplate: "请盘点当前权限范围内的资产台账，汇总各分类与在用/停用状态概况。",
                    RequiredPermission: Read,
                    AutoSend: true),
            ],
            DefaultAgentSlug: AssetsAgentToolProvider.AssistantAgentSlug,
            AllowWriteToolsByDefault: false,
            DefaultPromptGuidance:
                "资产台账业务规范：盘点与核查资产时必须以实时编码、分类、归属部门与在用/停用状态为准；" +
                "执行停用资产前须提醒核对归属部门与备注说明，确保不存在误停用正在使用的生产或办公资产。"));
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddScoped<AssetService>();
        services.AddScoped<AssetsAgentTools>();
        services.AddAgentToolCatalogProvider<AssetsAgentToolProvider>();
        services.AddAgentContextEnricher<AssetsAgentContextEnricher>();
        services.AddEnterpriseAgent(
            new AgentDefinition(
                Name: AssetsAgentToolProvider.AssistantAgentSlug,
                DisplayName: "资产台账盘点助手",
                Description: "按部门数据范围检索资产台账、核对在用/停用状态并辅助资产盘点。",
                SystemInstructions:
                    "你是 EnterpriseAdmin 资产台账模块的专属智能助手（asset-assistant）。" +
                    "请先调用资产查询工具核实实时台账数据，严禁虚构资产编码或部门归属。" +
                    "执行资产停用等写操作前必须先查询最新详情与 RowVersion 并等待用户确认审批。",
                SkillSubdirectory: null,
                SuggestedPrompts:
                [
                    "盘点我权限范围内的资产台账分布，统计在用与停用数量及分类占比。",
                    "找出近期更新的停用资产并汇总停用情况。"
                ],
                Icon: "DatabaseOutlined",
                Category: "assets",
                RequiredPermission: Read,
                DefaultAllowedTools: ["list_assets", "get_asset_detail", "deactivate_asset"]),
            new AgentCapabilities(
                AllowMcpTools: false,
                AllowHistoricalKnowledgeRag: false,
                AllowDatabaseSkills: true,
                AllowTodoTracking: true,
                AllowContextCompaction: true),
            ownerModuleKey: AssetsAgentToolProvider.ModuleKey);
    }

    public static void ConfigureModel(ModelBuilder model) => model.ApplyConfiguration(new AssetItemConfiguration());
}
