using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Modules.Permissions.Agents;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Application;
using EnterpriseAdmin.Api.Modules.Permissions.Persistence;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Permissions;

public static class PermissionsModule
{
    public const string RolesRead = "roles.read";
    public const string RolesManage = "roles.manage";
    public const string MenusRead = "menus.read";
    public const string MenusManage = "menus.manage";

    public static readonly ModuleManifest Manifest = new(
        Key: "permissions",
        DisplayName: "权限中心",
        Permissions:
        [
            new(RolesRead, "roles", "read", "查看角色权限", false),
            new(RolesManage, "roles", "manage", "管理角色权限", false),
            new(MenusRead, "menus", "read", "查看菜单与按钮配置", false),
            new(MenusManage, "menus", "manage", "管理菜单与按钮配置", false),
        ],
        Menus:
        [
            new("dir.permissions", MenuType.Directory, "权限中心", null, null, null, "SafetyCertificateOutlined", null, 50, IsSystemProtected: true),
            new("menu.roles", MenuType.Menu, "角色与权限", "dir.permissions", "/permissions/roles", "RolesPage", "SafetyCertificateOutlined", RolesRead, 10, IsSystemProtected: true),
            new("btn.roles.create", MenuType.Button, "新建角色", "menu.roles", null, null, null, RolesManage, 10),
            new("btn.roles.edit", MenuType.Button, "编辑角色", "menu.roles", null, null, null, RolesManage, 20),
            new("btn.roles.grant", MenuType.Button, "配置权限", "menu.roles", null, null, null, RolesManage, 30, IsSystemProtected: true),
            new("btn.roles.delete", MenuType.Button, "删除角色", "menu.roles", null, null, null, RolesManage, 40),
            new("btn.roles.clone", MenuType.Button, "克隆角色", "menu.roles", null, null, null, RolesManage, 50),
            new("btn.roles.members", MenuType.Button, "管理成员", "menu.roles", null, null, null, RolesManage, 60),
            new("menu.menus", MenuType.Menu, "菜单与按钮管理", "dir.permissions", "/permissions/menus", "MenusPage", "MenuOutlined", MenusRead, 20, IsSystemProtected: true),
            new("btn.menus.create", MenuType.Button, "新建菜单/按钮", "menu.menus", null, null, null, MenusManage, 10, IsSystemProtected: true),
            new("btn.menus.edit", MenuType.Button, "编辑菜单/按钮", "menu.menus", null, null, null, MenusManage, 20, IsSystemProtected: true),
            new("btn.menus.delete", MenuType.Button, "删除菜单/按钮", "menu.menus", null, null, null, MenusManage, 30),
        ],
        BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SYSTEMADMIN"] = ["dir.permissions", "menu.roles", "btn.roles.create", "btn.roles.edit", "btn.roles.grant", "btn.roles.delete", "btn.roles.clone", "btn.roles.members", "menu.menus", "btn.menus.create", "btn.menus.edit", "btn.menus.delete"]
        },
        AuditMetadataKeys: ["roleName", "sourceRoleId", "sourceRoleName", "addedCount", "skippedCount", "grantCount", "menuCount", "code", "type", "isActive"],
        IsRequired: true,
        Dependencies: ["core", "organization"],
        Agent: new ModuleAgentSpec(
            Tools: PermissionsAgentToolProvider.DeclaredSpecs,
            DefaultAgentSlug: "audit-compliance-analyst"));
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddScoped<MenuService>();
        services.AddScoped<AuthorizationScopeService>();
        services.AddScoped<IAuthorizationScopeService>(sp => sp.GetRequiredService<AuthorizationScopeService>());
        services.AddScoped<IMenuAuthorizationService, MenuAuthorizationService>();
        services.AddScoped<RoleAdminService>();
        services.AddScoped<RoleQueries>();
        services.AddScoped<IRoleReader, EfRoleReader>();
        services.AddScoped<RoleGrantService>();
        services.AddScoped<RoleManagementService>();
        services.AddScoped<EffectivePermissionService>();
        services.AddScoped<IIdentityRoleReader, EfIdentityRoleReader>();
        services.AddSingleton<ICacheRegionRegistration, AuthUsersCacheRegion>();
        services.AddSingleton<ICacheRegionRegistration, AuthRolesCacheRegion>();
        services.AddSingleton<ICacheRegionRegistration, AuthDepartmentsCacheRegion>();
        services.AddSingleton<ICacheRegionRegistration, AuthMenusCacheRegion>();
        services.AddScoped<PermissionsAgentTools>();
        services.AddAgentToolCatalogProvider<PermissionsAgentToolProvider>();
    }

    public static void ConfigureModel(ModelBuilder model)
    {
        model.ApplyConfiguration(new RolePermissionGrantConfiguration());
        model.ApplyConfiguration(new MenuItemConfiguration());
        model.ApplyConfiguration(new RoleMenuConfiguration());
    }
}
