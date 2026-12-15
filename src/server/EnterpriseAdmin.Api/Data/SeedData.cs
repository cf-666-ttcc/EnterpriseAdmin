using EnterpriseAdmin.Api.Modules.Audit;
using EnterpriseAdmin.Api.Modules.Expenses;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

/// <summary>
/// Explicit, idempotent development seed command (`dotnet run -- --seed`).
/// Creates Dept A, Dept B, acceptance accounts, roles, permission grants, and sample A1/B1 expenses.
/// </summary>
public static partial class SeedData
{
    public static async Task RunAsync(IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        var seedPassword = configuration["SEED_DEFAULT_PASSWORD"]
            ?? "DevSeed!2026";

        var timeProvider = scope.ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System;
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;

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

        await EnsureGrantAsync(db, sysAdminRole.Id, OrganizationModule.DepartmentsRead, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, OrganizationModule.DepartmentsManage, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, OrganizationModule.UsersRead, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, OrganizationModule.UsersManage, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionsModule.RolesRead, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionsModule.RolesManage, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionsModule.MenusRead, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, PermissionsModule.MenusManage, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, SystemModule.DictionariesManage, DataScopeType.Company, false);
        await EnsureGrantAsync(db, sysAdminRole.Id, SystemModule.SettingsManage, DataScopeType.Company, false);

        await EnsureGrantAsync(db, auditorRole.Id, AuditModule.Read, DataScopeType.Company, false);

        await EnsureGrantAsync(db, employeeRole.Id, ExpensesModule.Read, DataScopeType.Self, false);
        await EnsureGrantAsync(db, employeeRole.Id, ExpensesModule.Create, DataScopeType.Self, false);

        await EnsureGrantAsync(db, deptManagerRole.Id, ExpensesModule.Read, DataScopeType.Department, false);
        await EnsureGrantAsync(db, deptManagerRole.Id, ExpensesModule.Create, DataScopeType.Self, false);
        await EnsureGrantAsync(db, deptManagerRole.Id, ExpensesModule.Approve, DataScopeType.Department, false);
        await EnsureGrantAsync(db, deptManagerRole.Id, OrganizationModule.DepartmentsRead, DataScopeType.Department, false);

        await EnsureGrantAsync(db, financeRole.Id, ExpensesModule.Read, DataScopeType.Company, false);
        await EnsureGrantAsync(db, financeRole.Id, ExpensesModule.Export, DataScopeType.Company, false);
        await EnsureGrantAsync(db, financeRole.Id, OrganizationModule.DepartmentsRead, DataScopeType.Company, false);

        await db.SaveChangesAsync();

        // 2b. Database-driven Menu & Button Resource Tree + Initial RoleMenu Grants (idempotent)
        await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow);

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
                Id = Guid.CreateVersion7(),
                Code = "expense_category",
                Name = "费用类别",
                Description = "费用申请业务分类",
                IsActive = true,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };
            db.DictionaryTypes.Add(dictType);
            db.DictionaryItems.AddRange(
                new DictionaryItem { Id = Guid.CreateVersion7(), DictionaryTypeId = dictType.Id, Value = "cloud", Label = "云资源与服务器", SortOrder = 1, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow },
                new DictionaryItem { Id = Guid.CreateVersion7(), DictionaryTypeId = dictType.Id, Value = "travel", Label = "差旅交通", SortOrder = 2, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow },
                new DictionaryItem { Id = Guid.CreateVersion7(), DictionaryTypeId = dictType.Id, Value = "marketing", Label = "市场推广", SortOrder = 3, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow }
            );
        }

        await EnsureSettingAsync(db, "SiteName", "企业级后台管理系统", "系统显示名称", utcNow);
        await EnsureSettingAsync(db, "DefaultTimezone", "Asia/Shanghai", "默认显示时区", utcNow);

        await db.SaveChangesAsync();

        LogDevelopmentSeedCompleted(logger);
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
            Id = Guid.CreateVersion7(),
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
            Id = Guid.CreateVersion7(),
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
                Id = Guid.CreateVersion7(),
                RoleId = roleId,
                PermissionCode = permissionCode,
                ScopeType = scopeType,
                IncludeSubDepartments = includeSubDepartments
            });
        }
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
                Id = Guid.CreateVersion7(),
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
            Id = Guid.CreateVersion7(),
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
            Id = Guid.CreateVersion7(),
            ExpenseRequestId = expense.Id,
            Action = "Submitted",
            ActorId = applicant.Id,
            ActorName = applicant.DisplayName,
            CreatedAtUtc = utcNow
        });
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Development seed completed idempotently (Dept A, Dept B, 7 active + 1 disabled acceptance accounts, A1/B1 expenses).")]
    private static partial void LogDevelopmentSeedCompleted(ILogger logger);
}
