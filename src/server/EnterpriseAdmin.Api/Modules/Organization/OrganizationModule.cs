using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Api.Modules.Organization.Agents;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.Organization.Persistence;
using EnterpriseAdmin.Api.Modules.Organization.Services;
using EnterpriseAdmin.Api.Common.Dictionaries;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization;

public static class OrganizationModule
{
    public const string DepartmentsRead = "departments.read";
    public const string DepartmentsManage = "departments.manage";
    public const string PositionsRead = "positions.read";
    public const string PositionsManage = "positions.manage";
    public const string UsersRead = "users.read";
    public const string UsersManage = "users.manage";

    public static readonly ModuleManifest Manifest = new(
        Key: "organization",
        DisplayName: "组织架构",
        Permissions:
        [
            new(DepartmentsRead, "departments", "read", "查看部门组织", true),
            new(DepartmentsManage, "departments", "manage", "管理部门组织", true),
            new(PositionsRead, "positions", "read", "查看岗位列表", true),
            new(PositionsManage, "positions", "manage", "管理岗位信息", true),
            new(UsersRead, "users", "read", "查看用户列表", true),
            new(UsersManage, "users", "manage", "管理用户账号", true),
        ],
        Menus:
        [
            new("dir.organization", MenuType.Directory, "组织架构", null, null, null, "ClusterOutlined", null, 40),
            new("menu.departments", MenuType.Menu, "部门管理", "dir.organization", "/organization/departments", "DepartmentsPage", "ApartmentOutlined", DepartmentsRead, 10),
            new("btn.departments.create", MenuType.Button, "新建部门", "menu.departments", null, null, null, DepartmentsManage, 10),
            new("btn.departments.edit", MenuType.Button, "编辑部门", "menu.departments", null, null, null, DepartmentsManage, 20),
            new("btn.departments.toggle", MenuType.Button, "启停部门", "menu.departments", null, null, null, DepartmentsManage, 30),
            new("menu.positions", MenuType.Menu, "岗位管理", "dir.organization", "/organization/positions", "PositionsPage", "IdcardOutlined", PositionsRead, 15),
            new("btn.positions.create", MenuType.Button, "新建岗位", "menu.positions", null, null, null, PositionsManage, 10),
            new("btn.positions.edit", MenuType.Button, "编辑岗位", "menu.positions", null, null, null, PositionsManage, 20),
            new("btn.positions.toggle", MenuType.Button, "启停岗位", "menu.positions", null, null, null, PositionsManage, 30),
            new("menu.users", MenuType.Menu, "用户管理", "dir.organization", "/organization/users", "UsersPage", "TeamOutlined", UsersRead, 20),
            new("btn.users.create", MenuType.Button, "新建用户", "menu.users", null, null, null, UsersManage, 10),
            new("btn.users.edit", MenuType.Button, "编辑用户", "menu.users", null, null, null, UsersManage, 20),
            new("btn.users.assign_roles", MenuType.Button, "分配角色", "menu.users", null, null, null, UsersManage, 30),
            new("btn.users.toggle", MenuType.Button, "启停账号", "menu.users", null, null, null, UsersManage, 40),
            new("btn.users.reset_password", MenuType.Button, "重置密码", "menu.users", null, null, null, UsersManage, 50),
            new("btn.users.unlock", MenuType.Button, "解锁账号", "menu.users", null, null, null, UsersManage, 60),
        ],

BuiltInRoleMenus: new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["SYSTEMADMIN"] = ["dir.organization", "menu.departments", "btn.departments.create", "btn.departments.edit", "btn.departments.toggle", "menu.positions", "btn.positions.create", "btn.positions.edit", "btn.positions.toggle", "menu.users", "btn.users.create", "btn.users.edit", "btn.users.assign_roles", "btn.users.toggle", "btn.users.reset_password", "btn.users.unlock"],
            ["DEPTMANAGER"] = ["dir.organization", "menu.departments"],
            ["FINANCE"] = ["dir.organization", "menu.departments"]
        },
        AuditMetadataKeys: ["userName", "targetUserId", "roleName", "positionId", "positionCode", "fromDepartmentId", "toDepartmentId", "fromPositionId", "toPositionId", "requirePasswordChange", "unlocked", "previousLockoutEndUtc"],
        IsRequired: true,
        Dependencies: ["core"],
        Agent: new ModuleAgentSpec(
            Tools: OrganizationAgentToolProvider.DeclaredSpecs,
            DefaultAgentSlug: "audit-compliance-analyst"));

    public static void RegisterServices(IServiceCollection services)
    {
        services.AddScoped<UserQueries>();
        services.AddScoped<UserLifecycleService>();
        services.AddScoped<UserWriteService>();
        services.AddScoped<UserRoleAssignmentService>();
        services.AddScoped<UserCredentialService>();
        services.AddScoped<DepartmentService>();
        services.AddScoped<PositionService>();
        services.AddScoped<IPositionOperations>(sp => sp.GetRequiredService<PositionService>());
        services.AddScoped<EfUserDirectoryReader>();
        services.AddScoped<IDepartmentDirectoryReader, EfDepartmentDirectoryReader>();
        services.AddScoped<IUserDirectoryReader, EfUserDirectoryReader>();
        services.AddScoped<IUserAccountStatusReader>(sp => sp.GetRequiredService<EfUserDirectoryReader>());
        services.AddScoped<IProfileAccountAccess, EfProfileAccountAccess>();
        services.AddScoped<IDictionaryReferenceChecker, PositionCategoryReferenceChecker>();
        services.AddScoped<OrganizationAgentTools>();
        services.AddAgentToolCatalogProvider<OrganizationAgentToolProvider>();
    }

    public static void ConfigureModel(ModelBuilder model)
    {
        model.ApplyConfiguration(new DepartmentConfiguration());
        model.ApplyConfiguration(new PositionConfiguration());
        model.ApplyConfiguration(new UserAssignmentHistoryConfiguration());
        model.ApplyConfiguration(new UserBatchConfiguration());
    }
}
