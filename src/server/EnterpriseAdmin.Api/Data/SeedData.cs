using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

/// <summary>
/// Explicit, idempotent development seed command (`dotnet run -- --seed`).
/// Creates Dept A, Dept B, acceptance accounts, roles, permission grants, and sample A1/B1 expenses.
/// </summary>
public static class SeedData
{
    public static async Task RunAsync(IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        var seedPassword = configuration["SEED_DEFAULT_PASSWORD"]
            ?? "DevSeed!2026";

        var utcNow = DateTime.UtcNow;

        // 1. Departments (Headquarters -> Dept A, Dept B)
        var hq = await EnsureDepartmentAsync(db, "HQ", "总公司", null, 0, utcNow);
        var deptA = await EnsureDepartmentAsync(db, "DEPT-A", "研发部（A部门）", hq.Id, 1, utcNow);
        var deptB = await EnsureDepartmentAsync(db, "DEPT-B", "市场部（B部门）", hq.Id, 2, utcNow);
        await db.SaveChangesAsync();

        // 2. Roles & Permission Grants (strictly matching Section 12 acceptance matrix)
        var sysAdminRole = await EnsureRoleAsync(roleManager, "SystemAdmin", "系统管理员（默认无费用与审计权限）", true, utcNow);
        var employeeRole = await EnsureRoleAsync(roleManager, "Employee", "普通员工", false, utcNow);
        var deptManagerRole = await EnsureRoleAsync(roleManager, "DeptManager", "部门主管", false, utcNow);
        var financeRole = await EnsureRoleAsync(roleManager, "Finance", "财务", false, utcNow);
        var auditorRole = await EnsureRoleAsync(roleManager, "Auditor", "审计专员（只读审计日志）", false, utcNow);

        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionCatalog.DepartmentsRead, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionCatalog.DepartmentsManage, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionCatalog.UsersRead, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionCatalog.UsersManage, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionCatalog.RolesRead, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionCatalog.RolesManage, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionCatalog.MenusRead, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionCatalog.MenusManage, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionCatalog.DictionariesManage, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionCatalog.SettingsManage, DataScopeType.Company, false);

        await EnsureGrantAsync(db, auditorRole.Id, PermissionCatalog.AuditRead, DataScopeType.Company, false);

        await EnsureGrantAsync(db, employeeRole.Id, PermissionCatalog.ExpensesRead, DataScopeType.Self, false);
        await EnsureGrantAsync(db, employeeRole.Id, PermissionCatalog.ExpensesCreate, DataScopeType.Self, false);

        await EnsureGrantAsync(db, deptManagerRole.Id, PermissionCatalog.ExpensesRead, DataScopeType.Department, false);
        await EnsureGrantAsync(db, deptManagerRole.Id, PermissionCatalog.ExpensesCreate, DataScopeType.Self, false);
        await EnsureGrantAsync(db, deptManagerRole.Id, PermissionCatalog.ExpensesApprove, DataScopeType.Department, false);
        await EnsureGrantAsync(db, deptManagerRole.Id, PermissionCatalog.DepartmentsRead, DataScopeType.Department, false);

        await EnsureGrantAsync(db, financeRole.Id, PermissionCatalog.ExpensesRead, DataScopeType.Company, false);
        await EnsureGrantAsync(db, financeRole.Id, PermissionCatalog.ExpensesExport, DataScopeType.Company, false);
        await EnsureGrantAsync(db, financeRole.Id, PermissionCatalog.DepartmentsRead, DataScopeType.Company, false);

        await db.SaveChangesAsync();

        // 2b. Database-driven Menu & Button Resource Tree + Initial RoleMenu Grants (idempotent)
        await SeedMenusAndRoleBindingsAsync(
            db,
            sysAdminRole.Id,
            employeeRole.Id,
            deptManagerRole.Id,
            financeRole.Id,
            auditorRole.Id,
            utcNow);

        await db.SaveChangesAsync();

        // 3. Acceptance Accounts
        await EnsureUserAsync(userManager, "sysadmin", "系统管理员", "sysadmin@example.local", hq.Id, seedPassword, ["SystemAdmin"], utcNow);
        var empA = await EnsureUserAsync(userManager, "emp.a", "A部门员工", "emp.a@example.local", deptA.Id, seedPassword, ["Employee"], utcNow);
        var empB = await EnsureUserAsync(userManager, "emp.b", "B部门员工", "emp.b@example.local", deptB.Id, seedPassword, ["Employee"], utcNow);
        await EnsureUserAsync(userManager, "mgr.a", "A部门主管", "mgr.a@example.local", deptA.Id, seedPassword, ["DeptManager"], utcNow);
        await EnsureUserAsync(userManager, "mgr.b", "B部门主管", "mgr.b@example.local", deptB.Id, seedPassword, ["DeptManager"], utcNow);
        await EnsureUserAsync(userManager, "finance", "财务专员", "finance@example.local", hq.Id, seedPassword, ["Finance"], utcNow);
        await EnsureUserAsync(userManager, "auditor", "审计专员", "auditor@example.local", hq.Id, seedPassword, ["Auditor"], utcNow);
        await EnsureUserAsync(userManager, "disabled_user", "已停用测试账号", "disabled@example.local", deptA.Id, seedPassword, ["Employee"], utcNow, isActive: false);

        // 4. Sample submitted expenses A1 & B1 (idempotent by reason prefix)
        await EnsureSampleExpenseAsync(db, empA, deptA.Id, 1280.50m, "CNY", "[A1] 研发部云主机测试费用报销", utcNow);
        await EnsureSampleExpenseAsync(db, empB, deptB.Id, 3500.00m, "CNY", "[B1] 市场部展会物料采购费用", utcNow);

        // 5. Default Dictionary & Non-Sensitive System Settings (idempotent)
        if (!await db.DictionaryTypes.AnyAsync(d => d.Code == "expense_category"))
        {
            var dictType = new DictionaryType
            {
                Id = Guid.NewGuid(),
                Code = "expense_category",
                Name = "费用类别",
                Description = "费用申请业务分类",
                IsActive = true,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };
            db.DictionaryTypes.Add(dictType);
            db.DictionaryItems.AddRange(
                new DictionaryItem { Id = Guid.NewGuid(), DictionaryTypeId = dictType.Id, Value = "cloud", Label = "云资源与服务器", SortOrder = 1, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow },
                new DictionaryItem { Id = Guid.NewGuid(), DictionaryTypeId = dictType.Id, Value = "travel", Label = "差旅交通", SortOrder = 2, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow },
                new DictionaryItem { Id = Guid.NewGuid(), DictionaryTypeId = dictType.Id, Value = "marketing", Label = "市场推广", SortOrder = 3, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow }
            );
        }

        await EnsureSettingAsync(db, "SiteName", "企业级后台管理系统", "系统显示名称", utcNow);
        await EnsureSettingAsync(db, "ExportRetentionDays", "7", "导出文件保留天数（1-30）", utcNow);
        await EnsureSettingAsync(db, "DefaultTimezone", "Asia/Shanghai", "默认显示时区", utcNow);

        await db.SaveChangesAsync();

        logger.LogInformation("Development seed completed idempotently (Dept A, Dept B, 7 active + 1 disabled acceptance accounts, A1/B1 expenses).");
    }

    private static async Task<Department> EnsureDepartmentAsync(
        AppDbContext db, string code, string name, Guid? parentId, int sortOrder, DateTime utcNow)
    {
        var existing = await db.Departments.FirstOrDefaultAsync(d => d.Code == code);
        if (existing is not null)
        {
            return existing;
        }

        var dept = new Department
        {
            Id = Guid.NewGuid(),
            Code = code,
            Name = name,
            ParentId = parentId,
            IsActive = true,
            SortOrder = sortOrder,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        db.Departments.Add(dept);
        return dept;
    }

    private static async Task<ApplicationRole> EnsureRoleAsync(
        RoleManager<ApplicationRole> roleManager, string name, string description, bool isProtected, DateTime utcNow)
    {
        var existing = await roleManager.FindByNameAsync(name);
        if (existing is not null)
        {
            return existing;
        }

        var role = new ApplicationRole
        {
            Id = Guid.NewGuid(),
            Name = name,
            Description = description,
            IsSystemProtected = isProtected,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        var result = await roleManager.CreateAsync(role);
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Failed to create role {name}: {string.Join(", ", result.Errors.Select(e => e.Description))}");
        }
        return role;
    }

    private static async Task EnsureGrantAsync(
        AppDbContext db, Guid roleId, string permissionCode, DataScopeType scopeType, bool includeSubDepartments)
    {
        var exists = await db.RolePermissionGrants
            .AnyAsync(g => g.RoleId == roleId && g.PermissionCode == permissionCode);
        if (!exists)
        {
            db.RolePermissionGrants.Add(new RolePermissionGrant
            {
                Id = Guid.NewGuid(),
                RoleId = roleId,
                PermissionCode = permissionCode,
                ScopeType = scopeType,
                IncludeSubDepartments = includeSubDepartments
            });
        }
    }

    private static async Task SeedMenusAndRoleBindingsAsync(
        AppDbContext db,
        Guid sysAdminRoleId,
        Guid employeeRoleId,
        Guid deptManagerRoleId,
        Guid financeRoleId,
        Guid auditorRoleId,
        DateTime utcNow)
    {
        var existingByCode = await db.MenuItems.ToDictionaryAsync(m => m.Code, StringComparer.Ordinal);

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
        await db.SaveChangesAsync();

        var existingRoleMenus = (await db.RoleMenus
            .AsNoTracking()
            .Select(rm => new { rm.RoleId, rm.MenuItemId })
            .ToListAsync())
            .Select(x => (x.RoleId, x.MenuItemId))
            .ToHashSet();

        void EnsureRoleMenus(Guid roleId, params MenuItem[] nodes)
        {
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
                }
            }
        }

        // SystemAdmin: Org + Permissions + System (no Expenses, no Audit -> strict SoD)
        EnsureRoleMenus(
            sysAdminRoleId,
            dirOrg, menuDepts, btnDeptCreate, btnDeptEdit, btnDeptToggle,
            menuUsers, btnUserCreate, btnUserEdit, btnUserAssign, btnUserToggle,
            dirPerm, menuRoles, btnRoleCreate, btnRoleEdit, btnRoleGrant,
            menuMenus, btnMenuCreate, btnMenuEdit, btnMenuDelete,
            dirSystem, menuDicts, btnDictManage, menuSettings, btnSettingsSave);

        // Employee: Expenses read & create buttons
        EnsureRoleMenus(
            employeeRoleId,
            dirExpenses, menuExpenses, menuExpenseDetail,
            btnExpCreate, btnExpEdit, btnExpSubmit, btnExpWithdraw, btnExpCopy);

        // DeptManager: Expenses read/create + Pending Approval + Departments read
        EnsureRoleMenus(
            deptManagerRoleId,
            dirExpenses, menuExpenses, menuExpenseDetail,
            btnExpCreate, btnExpEdit, btnExpSubmit, btnExpWithdraw, btnExpCopy,
            menuPending, btnExpApprove, btnExpReject,
            dirOrg, menuDepts);

        // Finance: Expenses read/export + Departments read
        EnsureRoleMenus(
            financeRoleId,
            dirExpenses, menuExpenses, menuExpenseDetail, btnExpExport,
            dirOrg, menuDepts);

        // Auditor: Audit read only
        EnsureRoleMenus(auditorRoleId, menuAudit);
    }

    private static async Task<ApplicationUser> EnsureUserAsync(
        UserManager<ApplicationUser> userManager,
        string userName,
        string displayName,
        string email,
        Guid departmentId,
        string password,
        IEnumerable<string> roles,
        DateTime utcNow,
        bool isActive = true)
    {
        var user = await userManager.FindByNameAsync(userName);
        if (user is null)
        {
            user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                UserName = userName,
                DisplayName = displayName,
                Email = email,
                EmailConfirmed = true,
                DepartmentId = departmentId,
                IsActive = isActive,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };
            var result = await userManager.CreateAsync(user, password);
            if (!result.Succeeded)
            {
                throw new InvalidOperationException($"Failed to create user {userName}: {string.Join(", ", result.Errors.Select(e => e.Description))}");
            }
        }

        foreach (var role in roles)
        {
            if (!await userManager.IsInRoleAsync(user, role))
            {
                var roleResult = await userManager.AddToRoleAsync(user, role);
                if (!roleResult.Succeeded)
                {
                    throw new InvalidOperationException($"Failed to add role {role} to {userName}: {string.Join(", ", roleResult.Errors.Select(e => e.Description))}");
                }
            }
        }

        return user;
    }

    private static async Task EnsureSettingAsync(AppDbContext db, string key, string value, string description, DateTime utcNow)
    {
        if (!await db.SystemSettings.AnyAsync(s => s.Key == key))
        {
            db.SystemSettings.Add(new SystemSetting
            {
                Key = key,
                Value = value,
                Description = description,
                UpdatedAtUtc = utcNow
            });
        }
    }

    private static async Task EnsureSampleExpenseAsync(
        AppDbContext db, ApplicationUser applicant, Guid deptId, decimal amount, string currency, string reason, DateTime utcNow)
    {
        var exists = await db.ExpenseRequests.AnyAsync(e => e.Reason == reason);
        if (exists)
        {
            return;
        }

        var expense = new ExpenseRequest
        {
            Id = Guid.NewGuid(),
            ApplicantId = applicant.Id,
            DepartmentIdSnapshot = deptId,
            Amount = amount,
            Currency = currency,
            Reason = reason,
            Status = ExpenseStatus.PendingApproval,
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            SubmittedAtUtc = utcNow
        };
        db.ExpenseRequests.Add(expense);
        db.ExpenseActions.Add(new ExpenseAction
        {
            Id = Guid.NewGuid(),
            ExpenseRequestId = expense.Id,
            Action = "Submitted",
            ActorId = applicant.Id,
            ActorName = applicant.DisplayName,
            CreatedAtUtc = utcNow
        });
    }
}
