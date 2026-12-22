using EnterpriseAdmin.Api.Modules.Logging;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

/// <summary>
/// Explicit, idempotent development seed command (`dotnet run -- --seed`).
/// Core framework builds seed only departments, framework roles, acceptance accounts, and core settings;
/// full builds with example modules additionally hook in sample business roles, expenses, and dictionaries.
/// </summary>
public static partial class SeedData
{
    public sealed record SeedContext(
        AppDbContext Db,
        UserManager<ApplicationUser> UserManager,
        RoleManager<ApplicationRole> RoleManager,
        Department Headquarters,
        Department DeptA,
        Department DeptB,
        ApplicationRole EmployeeRole,
        ApplicationUser EmpA,
        ApplicationUser EmpB,
        string SeedPassword,
        DateTime UtcNow);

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

        // 2. Core Roles & Permission Grants
        var sysAdminRole = await EnsureRoleAsync(roleManager, "SystemAdmin", "超级管理员（默认拥有全部菜单、按钮与操作权限）", true, utcNow);
        var employeeRole = await EnsureRoleAsync(roleManager, "Employee", "普通员工", false, utcNow);
        var auditorRole = await EnsureRoleAsync(roleManager, "Auditor", "审计专员（只读审计日志）", false, utcNow);

        foreach (var permission in ProductionAdminBootstrap.SystemAdminPermissions)
            await EnsureGrantAsync(db, sysAdminRole.Id, permission, DataScopeType.Company, false);

        await EnsureGrantAsync(db, auditorRole.Id, LoggingModule.Read, DataScopeType.Company, false);
        await EnsureGrantAsync(db, auditorRole.Id, LoggingModule.Export, DataScopeType.Company, false);

        await db.SaveChangesAsync();

        // 3. Core Acceptance Accounts
        await EnsureUserAsync(userManager, "sysadmin", "系统管理员", "sysadmin@example.local", hq.Id, seedPassword, ["SystemAdmin"], utcNow);
        var empA = await EnsureUserAsync(userManager, "emp.a", "A部门员工", "emp.a@example.local", deptA.Id, seedPassword, ["Employee"], utcNow);
        var empB = await EnsureUserAsync(userManager, "emp.b", "B部门员工", "emp.b@example.local", deptB.Id, seedPassword, ["Employee"], utcNow);
        await EnsureUserAsync(userManager, "auditor", "审计专员", "auditor@example.local", hq.Id, seedPassword, ["Auditor"], utcNow);
        await EnsureUserAsync(userManager, "disabled_user", "已停用测试账号", "disabled@example.local", deptA.Id, seedPassword, ["Employee"], utcNow, isActive: false);

        // 4. Optional example module roles, accounts, sample data & dictionaries (Full build only)
        var seedContext = new SeedContext(db, userManager, roleManager, hq, deptA, deptB, employeeRole, empA, empB, seedPassword, utcNow);
        Task? exampleSeedTask = null;
        SeedExampleModules(seedContext, ref exampleSeedTask);
        if (exampleSeedTask is not null)
        {
            await exampleSeedTask;
        }

        // 5. Database-driven Menu & Button Resource Tree + Initial RoleMenu Grants (idempotent)
        await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow);

        // 6. Core Non-Sensitive System Settings & Framework Dictionaries (idempotent)
        await EnsureSettingAsync(db, "SiteName", "企业级后台管理系统", "系统显示名称", utcNow);
        await EnsureSettingAsync(db, "DefaultTimezone", "Asia/Shanghai", "默认显示时区", utcNow);
        await EnsureDictionaryAsync(
            db,
            "position_category",
            "岗位分类",
            "用于岗位归类与数据字典生命周期校验",
            [
                ("tech", "技术研发", 1),
                ("product", "产品设计", 2),
                ("ops", "运营支持", 3),
                ("mgmt", "管理职能", 4),
            ],
            utcNow);

        await db.SaveChangesAsync();

        LogDevelopmentSeedCompleted(logger);
    }

    static partial void SeedExampleModules(SeedContext context, ref Task? seedTask);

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

    internal static async Task<ApplicationRole> EnsureRoleAsync(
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

    internal static async Task EnsureGrantAsync(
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

    internal static async Task<ApplicationUser> EnsureUserAsync(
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

    private static async Task EnsureDictionaryAsync(
        AppDbContext db,
        string code,
        string name,
        string description,
        (string Value, string Label, int SortOrder)[] items,
        DateTime utcNow)
    {
        var type = await db.DictionaryTypes.FirstOrDefaultAsync(t => t.Code == code);
        if (type is null)
        {
            type = new DictionaryType
            {
                Id = Guid.CreateVersion7(),
                Code = code,
                Name = name,
                Description = description,
                IsActive = true,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };
            db.DictionaryTypes.Add(type);
            await db.SaveChangesAsync();
        }

        foreach (var (value, label, sortOrder) in items)
        {
            if (!await db.DictionaryItems.AnyAsync(i => i.DictionaryTypeId == type.Id && i.Value == value))
            {
                db.DictionaryItems.Add(new DictionaryItem
                {
                    Id = Guid.CreateVersion7(),
                    DictionaryTypeId = type.Id,
                    Value = value,
                    Label = label,
                    SortOrder = sortOrder,
                    IsActive = true,
                    CreatedAtUtc = utcNow,
                    UpdatedAtUtc = utcNow
                });
            }
        }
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

    [LoggerMessage(Level = LogLevel.Information, Message = "Development seed completed idempotently.")]
    private static partial void LogDevelopmentSeedCompleted(ILogger logger);
}
