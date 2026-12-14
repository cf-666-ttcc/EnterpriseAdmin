using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

/// <summary>
/// Idempotent production initializer for system menus and reviewed built-in role bindings (`--init-menus`).
/// Never creates demo accounts, departments, sample expenses, or custom role grants.
/// </summary>
public static class ProductionMenuInitializer
{
    public sealed record InitResult(
        int MenusCreated,
        int RoleMenusCreated,
        IReadOnlyList<string> MatchedRoles);

    public static async Task<InitResult> RunAsync(
        IServiceProvider services,
        ILogger logger,
        CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var result = await EnsureMenusAndBuiltInRoleBindingsAsync(db, DateTime.UtcNow, ct);

        logger.LogInformation(
            "Production menu initialization completed idempotently: MenusCreated={MenusCreated}, RoleMenusCreated={RoleMenusCreated}, MatchedRoles={MatchedRoles}.",
            result.MenusCreated,
            result.RoleMenusCreated,
            string.Join(",", result.MatchedRoles));

        return result;
    }

    public static async Task<InitResult> EnsureMenusAndBuiltInRoleBindingsAsync(
        AppDbContext db,
        DateTime utcNow,
        CancellationToken ct = default)
    {
        var useTransaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null;
        await using var transaction = useTransaction
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        var existingByCode = await db.MenuItems.ToDictionaryAsync(m => m.Code, StringComparer.Ordinal, ct);
        var menusCreated = 0;

        MenuItem EnsureNode(
            string code,
            MenuType type,
            string title,
            Guid? parentId,
            string? path,
            string? componentKey,
            string? icon,
            string? permissionCode,
            int sortOrder,
            bool isVisible = true,
            bool isPublic = false,
            bool isSystemProtected = false)
        {
            if (existingByCode.TryGetValue(code, out var existing))
            {
                return existing;
            }

            var node = new MenuItem
            {
                Id = Guid.NewGuid(),
                ParentId = parentId,
                Type = type,
                Code = code,
                Title = title,
                Path = path,
                ComponentKey = componentKey,
                Icon = icon,
                PermissionCode = permissionCode,
                SortOrder = sortOrder,
                IsVisible = type != MenuType.Button && isVisible,
                IsActive = true,
                IsPublic = isPublic,
                IsSystemProtected = isSystemProtected,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };
            db.MenuItems.Add(node);
            existingByCode[code] = node;
            menusCreated++;
            return node;
        }

        // Universal public entries
        EnsureNode("menu.dashboard", MenuType.Menu, "工作台", null, "/", "DashboardPage", "DashboardOutlined", null, 10, isVisible: true, isPublic: true);

        // Expenses Directory -> Menus -> Buttons
        var dirExpenses = EnsureNode("dir.expenses", MenuType.Directory, "费用管理", null, null, null, "AccountBookOutlined", null, 20);
        var menuExpenses = EnsureNode("menu.expenses", MenuType.Menu, "费用申请", dirExpenses.Id, "/expenses", "ExpenseListPage", "FileTextOutlined", PermissionCatalog.ExpensesRead, 10);
        var menuExpenseDetail = EnsureNode("menu.expenses.detail", MenuType.Menu, "申请详情", menuExpenses.Id, "/expenses/:id", "ExpenseDetailPage", null, PermissionCatalog.ExpensesRead, 1, isVisible: false);
        var btnExpCreate = EnsureNode("btn.expenses.create", MenuType.Button, "新建费用", menuExpenses.Id, null, null, null, PermissionCatalog.ExpensesCreate, 10);
        var btnExpEdit = EnsureNode("btn.expenses.edit", MenuType.Button, "编辑草稿", menuExpenses.Id, null, null, null, PermissionCatalog.ExpensesCreate, 20);
        var btnExpSubmit = EnsureNode("btn.expenses.submit", MenuType.Button, "提交审批", menuExpenses.Id, null, null, null, PermissionCatalog.ExpensesCreate, 30);
        var btnExpWithdraw = EnsureNode("btn.expenses.withdraw", MenuType.Button, "撤回申请", menuExpenses.Id, null, null, null, PermissionCatalog.ExpensesCreate, 40);
        var btnExpCopy = EnsureNode("btn.expenses.copy", MenuType.Button, "复制为草稿", menuExpenses.Id, null, null, null, PermissionCatalog.ExpensesCreate, 50);
        var btnExpExport = EnsureNode("btn.expenses.export", MenuType.Button, "导出 CSV", menuExpenses.Id, null, null, null, PermissionCatalog.ExpensesExport, 60);

        var menuPending = EnsureNode("menu.expenses.pending", MenuType.Menu, "待我审批", dirExpenses.Id, "/expenses/pending", "PendingApprovalPage", "AuditOutlined", PermissionCatalog.ExpensesApprove, 20);
        var btnExpApprove = EnsureNode("btn.expenses.approve", MenuType.Button, "审批通过", menuPending.Id, null, null, null, PermissionCatalog.ExpensesApprove, 10);
        var btnExpReject = EnsureNode("btn.expenses.reject", MenuType.Button, "审批驳回", menuPending.Id, null, null, null, PermissionCatalog.ExpensesApprove, 20);

        // Jobs & Notifications (Public)
        EnsureNode("menu.jobs", MenuType.Menu, "任务中心", null, "/jobs", "JobsPage", "CloudSyncOutlined", null, 30, isVisible: true, isPublic: true);
        EnsureNode("menu.notifications", MenuType.Menu, "站内通知", null, "/notifications", "NotificationsPage", "BellOutlined", null, 35, isVisible: false, isPublic: true);

        // Organization Directory -> Menus -> Buttons
        var dirOrg = EnsureNode("dir.organization", MenuType.Directory, "组织架构", null, null, null, "ClusterOutlined", null, 40);
        var menuDepts = EnsureNode("menu.departments", MenuType.Menu, "部门管理", dirOrg.Id, "/organization/departments", "DepartmentsPage", "ApartmentOutlined", PermissionCatalog.DepartmentsRead, 10);
        var btnDeptCreate = EnsureNode("btn.departments.create", MenuType.Button, "新建部门", menuDepts.Id, null, null, null, PermissionCatalog.DepartmentsManage, 10);
        var btnDeptEdit = EnsureNode("btn.departments.edit", MenuType.Button, "编辑部门", menuDepts.Id, null, null, null, PermissionCatalog.DepartmentsManage, 20);
        var btnDeptToggle = EnsureNode("btn.departments.toggle", MenuType.Button, "启停部门", menuDepts.Id, null, null, null, PermissionCatalog.DepartmentsManage, 30);

        var menuUsers = EnsureNode("menu.users", MenuType.Menu, "用户管理", dirOrg.Id, "/organization/users", "UsersPage", "TeamOutlined", PermissionCatalog.UsersRead, 20);
        var btnUserCreate = EnsureNode("btn.users.create", MenuType.Button, "新建用户", menuUsers.Id, null, null, null, PermissionCatalog.UsersManage, 10);
        var btnUserEdit = EnsureNode("btn.users.edit", MenuType.Button, "编辑用户", menuUsers.Id, null, null, null, PermissionCatalog.UsersManage, 20);
        var btnUserAssign = EnsureNode("btn.users.assign_roles", MenuType.Button, "分配角色", menuUsers.Id, null, null, null, PermissionCatalog.UsersManage, 30);
        var btnUserToggle = EnsureNode("btn.users.toggle", MenuType.Button, "启停账号", menuUsers.Id, null, null, null, PermissionCatalog.UsersManage, 40);

        // Permissions Directory -> Menus -> Buttons (core admin entries protected against accidental lock-out)
        var dirPerm = EnsureNode("dir.permissions", MenuType.Directory, "权限中心", null, null, null, "SafetyCertificateOutlined", null, 50, isSystemProtected: true);
        var menuRoles = EnsureNode("menu.roles", MenuType.Menu, "角色与权限", dirPerm.Id, "/permissions/roles", "RolesPage", "SafetyCertificateOutlined", PermissionCatalog.RolesRead, 10, isSystemProtected: true);
        var btnRoleCreate = EnsureNode("btn.roles.create", MenuType.Button, "新建角色", menuRoles.Id, null, null, null, PermissionCatalog.RolesManage, 10);
        var btnRoleEdit = EnsureNode("btn.roles.edit", MenuType.Button, "编辑角色", menuRoles.Id, null, null, null, PermissionCatalog.RolesManage, 20);
        var btnRoleGrant = EnsureNode("btn.roles.grant", MenuType.Button, "配置权限", menuRoles.Id, null, null, null, PermissionCatalog.RolesManage, 30, isSystemProtected: true);

        var menuMenus = EnsureNode("menu.menus", MenuType.Menu, "菜单与按钮管理", dirPerm.Id, "/permissions/menus", "MenusPage", "MenuOutlined", PermissionCatalog.MenusRead, 20, isSystemProtected: true);
        var btnMenuCreate = EnsureNode("btn.menus.create", MenuType.Button, "新建菜单/按钮", menuMenus.Id, null, null, null, PermissionCatalog.MenusManage, 10, isSystemProtected: true);
        var btnMenuEdit = EnsureNode("btn.menus.edit", MenuType.Button, "编辑菜单/按钮", menuMenus.Id, null, null, null, PermissionCatalog.MenusManage, 20, isSystemProtected: true);
        var btnMenuDelete = EnsureNode("btn.menus.delete", MenuType.Button, "删除菜单/按钮", menuMenus.Id, null, null, null, PermissionCatalog.MenusManage, 30);

        // Audit Menu
        var menuAudit = EnsureNode("menu.audit", MenuType.Menu, "审计日志", null, "/audit", "AuditLogPage", "FileSearchOutlined", PermissionCatalog.AuditRead, 60);

        // System Directory -> Menus -> Buttons
        var dirSystem = EnsureNode("dir.system", MenuType.Directory, "系统管理", null, null, null, "ControlOutlined", null, 70);
        var menuDicts = EnsureNode("menu.dictionaries", MenuType.Menu, "数据字典", dirSystem.Id, "/system/dictionaries", "DictionariesPage", "BookOutlined", PermissionCatalog.DictionariesManage, 10);
        var btnDictManage = EnsureNode("btn.dictionaries.manage", MenuType.Button, "管理数据字典", menuDicts.Id, null, null, null, PermissionCatalog.DictionariesManage, 10);

        var menuSettings = EnsureNode("menu.settings", MenuType.Menu, "系统参数", dirSystem.Id, "/system/settings", "SettingsPage", "SettingOutlined", PermissionCatalog.SettingsManage, 20);
        var btnSettingsSave = EnsureNode("btn.settings.save", MenuType.Button, "保存系统参数", menuSettings.Id, null, null, null, PermissionCatalog.SettingsManage, 10);

        // Save new MenuItems before linking RoleMenus so FK references are consistent
        await db.SaveChangesAsync(ct);

        var builtInNames = new[] { "SYSTEMADMIN", "EMPLOYEE", "DEPTMANAGER", "FINANCE", "AUDITOR" };
        var rolesByNormalizedName = await db.Roles
            .AsNoTracking()
            .Where(r => r.NormalizedName != null && builtInNames.Contains(r.NormalizedName))
            .ToDictionaryAsync(r => r.NormalizedName!, r => r.Id, StringComparer.Ordinal, ct);

        var existingRoleMenus = (await db.RoleMenus
            .AsNoTracking()
            .Select(rm => new { rm.RoleId, rm.MenuItemId })
            .ToListAsync(ct))
            .Select(x => (x.RoleId, x.MenuItemId))
            .ToHashSet();

        var roleMenusCreated = 0;
        var matchedRoles = new List<string>();

        void BindBuiltInRole(string normalizedRoleName, params MenuItem[] nodes)
        {
            if (!rolesByNormalizedName.TryGetValue(normalizedRoleName, out var roleId))
            {
                return;
            }

            matchedRoles.Add(normalizedRoleName);
            foreach (var node in nodes)
            {
                if (existingRoleMenus.Add((roleId, node.Id)))
                {
                    db.RoleMenus.Add(new RoleMenu
                    {
                        Id = Guid.NewGuid(),
                        RoleId = roleId,
                        MenuItemId = node.Id
                    });
                    roleMenusCreated++;
                }
            }
        }

        // SystemAdmin: Org + Permissions + System (no Expenses, no Audit -> strict SoD)
        BindBuiltInRole(
            "SYSTEMADMIN",
            dirOrg, menuDepts, btnDeptCreate, btnDeptEdit, btnDeptToggle,
            menuUsers, btnUserCreate, btnUserEdit, btnUserAssign, btnUserToggle,
            dirPerm, menuRoles, btnRoleCreate, btnRoleEdit, btnRoleGrant,
            menuMenus, btnMenuCreate, btnMenuEdit, btnMenuDelete,
            dirSystem, menuDicts, btnDictManage, menuSettings, btnSettingsSave);

        // Employee: Expenses read & create buttons
        BindBuiltInRole(
            "EMPLOYEE",
            dirExpenses, menuExpenses, menuExpenseDetail,
            btnExpCreate, btnExpEdit, btnExpSubmit, btnExpWithdraw, btnExpCopy);

        // DeptManager: Expenses read/create + Pending Approval + Departments read
        BindBuiltInRole(
            "DEPTMANAGER",
            dirExpenses, menuExpenses, menuExpenseDetail,
            btnExpCreate, btnExpEdit, btnExpSubmit, btnExpWithdraw, btnExpCopy,
            menuPending, btnExpApprove, btnExpReject,
            dirOrg, menuDepts);

        // Finance: Expenses read/export + Departments read
        BindBuiltInRole(
            "FINANCE",
            dirExpenses, menuExpenses, menuExpenseDetail, btnExpExport,
            dirOrg, menuDepts);

        // Auditor: Audit read only
        BindBuiltInRole("AUDITOR", menuAudit);

        await db.SaveChangesAsync(ct);

        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        return new InitResult(menusCreated, roleMenusCreated, matchedRoles);
    }
}
