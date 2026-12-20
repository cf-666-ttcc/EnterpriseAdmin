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
        Dependencies: ["core", "organization", "permissions", "audit"]);
    public static void RegisterServices(IServiceCollection services) => services.AddScoped<AssetService>();

    public static void ConfigureModel(ModelBuilder model) => model.ApplyConfiguration(new AssetItemConfiguration());
}
