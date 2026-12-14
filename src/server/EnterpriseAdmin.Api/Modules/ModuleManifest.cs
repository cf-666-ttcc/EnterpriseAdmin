using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;

namespace EnterpriseAdmin.Api.Modules;

/// <summary>
/// Thin declarative specification for a module menu/directory/button resource.
/// Backend PermissionCatalog remains the sole authority for API authorization;
/// this manifest only declares navigation/UI resources and references existing permission codes.
/// </summary>
public sealed record ModuleMenuSpec(
    string Code,
    MenuType Type,
    string Title,
    string? ParentCode,
    string? Path,
    string? ComponentKey,
    string? Icon,
    string? PermissionCode,
    int SortOrder,
    bool IsVisible = true,
    bool IsPublic = false,
    bool IsSystemProtected = false,
    bool EnabledInProductionMenuByDefault = true);

/// <summary>
/// Thin static module manifest for onboarding business modules without runtime code loading
/// or dynamic permission fabrication.
/// </summary>
public sealed record ModuleManifest(
    string Key,
    string DisplayName,
    IReadOnlyList<string> PermissionCodes,
    IReadOnlyList<ModuleMenuSpec> Menus);

public sealed record ManifestValidationError(string Rule, string Target, string Message);

/// <summary>
/// Authoritative registry of all code-registered modules and their default menu specifications.
/// </summary>
public static class ModuleCatalog
{
    public static readonly IReadOnlyList<ModuleManifest> All =
    [
        new(
            Key: "core",
            DisplayName: "核心工作台与公共入口",
            PermissionCodes: [],
            Menus:
            [
                new("menu.dashboard", MenuType.Menu, "工作台", null, "/", "DashboardPage", "DashboardOutlined", null, 10, IsVisible: true, IsPublic: true),
                new("menu.jobs", MenuType.Menu, "任务中心", null, "/jobs", "JobsPage", "CloudSyncOutlined", null, 30, IsVisible: true, IsPublic: true),
                new("menu.notifications", MenuType.Menu, "站内通知", null, "/notifications", "NotificationsPage", "BellOutlined", null, 35, IsVisible: false, IsPublic: true),
            ]),
        new(
            Key: "expenses",
            DisplayName: "费用管理（回归样例）",
            PermissionCodes:
            [
                PermissionCatalog.ExpensesRead,
                PermissionCatalog.ExpensesCreate,
                PermissionCatalog.ExpensesApprove,
                PermissionCatalog.ExpensesExport
            ],
            Menus:
            [
                new("dir.expenses", MenuType.Directory, "费用管理", null, null, null, "AccountBookOutlined", null, 20),
                new("menu.expenses", MenuType.Menu, "费用申请", "dir.expenses", "/expenses", "ExpenseListPage", "FileTextOutlined", PermissionCatalog.ExpensesRead, 10),
                new("menu.expenses.detail", MenuType.Menu, "申请详情", "menu.expenses", "/expenses/:id", "ExpenseDetailPage", null, PermissionCatalog.ExpensesRead, 1, IsVisible: false),
                new("btn.expenses.create", MenuType.Button, "新建费用", "menu.expenses", null, null, null, PermissionCatalog.ExpensesCreate, 10),
                new("btn.expenses.edit", MenuType.Button, "编辑草稿", "menu.expenses", null, null, null, PermissionCatalog.ExpensesCreate, 20),
                new("btn.expenses.submit", MenuType.Button, "提交审批", "menu.expenses", null, null, null, PermissionCatalog.ExpensesCreate, 30),
                new("btn.expenses.withdraw", MenuType.Button, "撤回申请", "menu.expenses", null, null, null, PermissionCatalog.ExpensesCreate, 40),
                new("btn.expenses.copy", MenuType.Button, "复制为草稿", "menu.expenses", null, null, null, PermissionCatalog.ExpensesCreate, 50),
                new("btn.expenses.export", MenuType.Button, "导出 CSV", "menu.expenses", null, null, null, PermissionCatalog.ExpensesExport, 60),
                new("menu.expenses.pending", MenuType.Menu, "待我审批", "dir.expenses", "/expenses/pending", "PendingApprovalPage", "AuditOutlined", PermissionCatalog.ExpensesApprove, 20),
                new("btn.expenses.approve", MenuType.Button, "审批通过", "menu.expenses.pending", null, null, null, PermissionCatalog.ExpensesApprove, 10),
                new("btn.expenses.reject", MenuType.Button, "审批驳回", "menu.expenses.pending", null, null, null, PermissionCatalog.ExpensesApprove, 20),
            ]),
        new(
            Key: "organization",
            DisplayName: "组织架构",
            PermissionCodes:
            [
                PermissionCatalog.DepartmentsRead,
                PermissionCatalog.DepartmentsManage,
                PermissionCatalog.UsersRead,
                PermissionCatalog.UsersManage
            ],
            Menus:
            [
                new("dir.organization", MenuType.Directory, "组织架构", null, null, null, "ClusterOutlined", null, 40),
                new("menu.departments", MenuType.Menu, "部门管理", "dir.organization", "/organization/departments", "DepartmentsPage", "ApartmentOutlined", PermissionCatalog.DepartmentsRead, 10),
                new("btn.departments.create", MenuType.Button, "新建部门", "menu.departments", null, null, null, PermissionCatalog.DepartmentsManage, 10),
                new("btn.departments.edit", MenuType.Button, "编辑部门", "menu.departments", null, null, null, PermissionCatalog.DepartmentsManage, 20),
                new("btn.departments.toggle", MenuType.Button, "启停部门", "menu.departments", null, null, null, PermissionCatalog.DepartmentsManage, 30),
                new("menu.users", MenuType.Menu, "用户管理", "dir.organization", "/organization/users", "UsersPage", "TeamOutlined", PermissionCatalog.UsersRead, 20),
                new("btn.users.create", MenuType.Button, "新建用户", "menu.users", null, null, null, PermissionCatalog.UsersManage, 10),
                new("btn.users.edit", MenuType.Button, "编辑用户", "menu.users", null, null, null, PermissionCatalog.UsersManage, 20),
                new("btn.users.assign_roles", MenuType.Button, "分配角色", "menu.users", null, null, null, PermissionCatalog.UsersManage, 30),
                new("btn.users.toggle", MenuType.Button, "启停账号", "menu.users", null, null, null, PermissionCatalog.UsersManage, 40),
            ]),
        new(
            Key: "permissions",
            DisplayName: "权限中心",
            PermissionCodes:
            [
                PermissionCatalog.RolesRead,
                PermissionCatalog.RolesManage,
                PermissionCatalog.MenusRead,
                PermissionCatalog.MenusManage
            ],
            Menus:
            [
                new("dir.permissions", MenuType.Directory, "权限中心", null, null, null, "SafetyCertificateOutlined", null, 50, IsSystemProtected: true),
                new("menu.roles", MenuType.Menu, "角色与权限", "dir.permissions", "/permissions/roles", "RolesPage", "SafetyCertificateOutlined", PermissionCatalog.RolesRead, 10, IsSystemProtected: true),
                new("btn.roles.create", MenuType.Button, "新建角色", "menu.roles", null, null, null, PermissionCatalog.RolesManage, 10),
                new("btn.roles.edit", MenuType.Button, "编辑角色", "menu.roles", null, null, null, PermissionCatalog.RolesManage, 20),
                new("btn.roles.grant", MenuType.Button, "配置权限", "menu.roles", null, null, null, PermissionCatalog.RolesManage, 30, IsSystemProtected: true),
                new("menu.menus", MenuType.Menu, "菜单与按钮管理", "dir.permissions", "/permissions/menus", "MenusPage", "MenuOutlined", PermissionCatalog.MenusRead, 20, IsSystemProtected: true),
                new("btn.menus.create", MenuType.Button, "新建菜单/按钮", "menu.menus", null, null, null, PermissionCatalog.MenusManage, 10, IsSystemProtected: true),
                new("btn.menus.edit", MenuType.Button, "编辑菜单/按钮", "menu.menus", null, null, null, PermissionCatalog.MenusManage, 20, IsSystemProtected: true),
                new("btn.menus.delete", MenuType.Button, "删除菜单/按钮", "menu.menus", null, null, null, PermissionCatalog.MenusManage, 30),
            ]),
        new(
            Key: "audit",
            DisplayName: "审计日志",
            PermissionCodes: [PermissionCatalog.AuditRead],
            Menus:
            [
                new("menu.audit", MenuType.Menu, "审计日志", null, "/audit", "AuditLogPage", "FileSearchOutlined", PermissionCatalog.AuditRead, 60),
            ]),
        new(
            Key: "system",
            DisplayName: "系统管理",
            PermissionCodes:
            [
                PermissionCatalog.DictionariesManage,
                PermissionCatalog.SettingsManage
            ],
            Menus:
            [
                new("dir.system", MenuType.Directory, "系统管理", null, null, null, "ControlOutlined", null, 70),
                new("menu.dictionaries", MenuType.Menu, "数据字典", "dir.system", "/system/dictionaries", "DictionariesPage", "BookOutlined", PermissionCatalog.DictionariesManage, 10),
                new("btn.dictionaries.manage", MenuType.Button, "管理数据字典", "menu.dictionaries", null, null, null, PermissionCatalog.DictionariesManage, 10),
                new("menu.settings", MenuType.Menu, "系统参数", "dir.system", "/system/settings", "SettingsPage", "SettingOutlined", PermissionCatalog.SettingsManage, 20),
                new("btn.settings.save", MenuType.Button, "保存系统参数", "menu.settings", null, null, null, PermissionCatalog.SettingsManage, 10),
            ]),
        new(
            Key: "assets",
            DisplayName: "资产台账（模块接入样板）",
            PermissionCodes:
            [
                PermissionCatalog.AssetsRead,
                PermissionCatalog.AssetsManage
            ],
            Menus:
            [
                new("menu.assets", MenuType.Menu, "资产台账", null, "/assets", "AssetListPage", "DatabaseOutlined", PermissionCatalog.AssetsRead, 80, EnabledInProductionMenuByDefault: false),
                new("btn.assets.create", MenuType.Button, "新建资产", "menu.assets", null, null, null, PermissionCatalog.AssetsManage, 10, EnabledInProductionMenuByDefault: false),
                new("btn.assets.edit", MenuType.Button, "编辑资产", "menu.assets", null, null, null, PermissionCatalog.AssetsManage, 20, EnabledInProductionMenuByDefault: false),
                new("btn.assets.deactivate", MenuType.Button, "停用资产", "menu.assets", null, null, null, PermissionCatalog.AssetsManage, 30, EnabledInProductionMenuByDefault: false),
            ]),
    ];

    public static IReadOnlyList<ModuleMenuSpec> AllMenus { get; } =
        All.SelectMany(m => m.Menus).ToList();

    public static IReadOnlyList<ModuleMenuSpec> ProductionDefaultMenus { get; } =
        AllMenus.Where(m => m.EnabledInProductionMenuByDefault).ToList();
}

/// <summary>
/// Validates module manifests for CI gates: duplicate keys/codes, unknown permission codes,
/// parent-child cycles or invalid parents, route path collisions, and unbound frontend ComponentKeys.
/// </summary>
public static class ModuleManifestValidator
{
    public static IReadOnlyList<ManifestValidationError> Validate(
        IEnumerable<ModuleManifest> manifests,
        IReadOnlySet<string> validPermissionCodes,
        IReadOnlySet<string>? registeredFrontendComponentKeys = null)
    {
        var errors = new List<ManifestValidationError>();
        var seenModuleKeys = new HashSet<string>(StringComparer.Ordinal);
        var menuByCode = new Dictionary<string, ModuleMenuSpec>(StringComparer.Ordinal);
        var pathOwnerByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var manifest in manifests)
        {
            if (string.IsNullOrWhiteSpace(manifest.Key))
            {
                errors.Add(new("MODULE_KEY_EMPTY", manifest.DisplayName, "Module Key must not be empty."));
            }
            else if (!seenModuleKeys.Add(manifest.Key))
            {
                errors.Add(new("MODULE_KEY_DUPLICATE", manifest.Key, $"Duplicate module key '{manifest.Key}'."));
            }

            foreach (var perm in manifest.PermissionCodes)
            {
                if (!validPermissionCodes.Contains(perm))
                {
                    errors.Add(new("PERMISSION_NOT_FOUND", perm, $"Module '{manifest.Key}' references unknown permission '{perm}'."));
                }
            }

            foreach (var menu in manifest.Menus)
            {
                if (string.IsNullOrWhiteSpace(menu.Code))
                {
                    errors.Add(new("MENU_CODE_EMPTY", manifest.Key, $"Module '{manifest.Key}' contains a menu with empty Code."));
                    continue;
                }

                if (!menuByCode.TryAdd(menu.Code, menu))
                {
                    errors.Add(new("MENU_CODE_DUPLICATE", menu.Code, $"Duplicate menu/resource code '{menu.Code}'."));
                }

                if (!string.IsNullOrWhiteSpace(menu.PermissionCode) &&
                    !validPermissionCodes.Contains(menu.PermissionCode))
                {
                    errors.Add(new("PERMISSION_NOT_FOUND", menu.Code, $"Menu '{menu.Code}' references unknown permission '{menu.PermissionCode}'."));
                }

                if (!string.IsNullOrWhiteSpace(menu.Path))
                {
                    var normalizedPath = menu.Path.Trim();
                    if (pathOwnerByPath.TryGetValue(normalizedPath, out var existingOwner) &&
                        !string.Equals(existingOwner, menu.Code, StringComparison.Ordinal))
                    {
                        errors.Add(new("ROUTE_CONFLICT", menu.Code, $"Route path '{normalizedPath}' conflicts with '{existingOwner}'."));
                    }
                    else
                    {
                        pathOwnerByPath[normalizedPath] = menu.Code;
                    }
                }

                if (menu.Type == MenuType.Menu)
                {
                    if (string.IsNullOrWhiteSpace(menu.ComponentKey))
                    {
                        errors.Add(new("COMPONENT_KEY_MISSING", menu.Code, $"Delivered menu '{menu.Code}' must bind a frontend ComponentKey."));
                    }
                    else if (registeredFrontendComponentKeys is not null &&
                             !registeredFrontendComponentKeys.Contains(menu.ComponentKey))
                    {
                        errors.Add(new("COMPONENT_KEY_UNREGISTERED", menu.Code, $"Menu '{menu.Code}' references unregistered frontend ComponentKey '{menu.ComponentKey}'."));
                    }
                }
            }
        }

        // Validate parent references and detect parent-child cycles
        foreach (var menu in menuByCode.Values)
        {
            if (menu.ParentCode is null)
            {
                continue;
            }

            if (!menuByCode.TryGetValue(menu.ParentCode, out var parent))
            {
                errors.Add(new("PARENT_NOT_FOUND", menu.Code, $"Menu '{menu.Code}' references missing parent '{menu.ParentCode}'."));
                continue;
            }

            if (parent.Type == MenuType.Button)
            {
                errors.Add(new("PARENT_IS_BUTTON", menu.Code, $"Menu '{menu.Code}' cannot have Button '{parent.Code}' as parent."));
            }

            var visited = new HashSet<string>(StringComparer.Ordinal) { menu.Code };
            var cursor = menu.ParentCode;
            while (cursor is not null && menuByCode.TryGetValue(cursor, out var current))
            {
                if (!visited.Add(current.Code))
                {
                    errors.Add(new("PARENT_CYCLE", menu.Code, $"Menu '{menu.Code}' participates in a parent-child cycle."));
                    break;
                }

                cursor = current.ParentCode;
            }
        }

        return errors;
    }
}
