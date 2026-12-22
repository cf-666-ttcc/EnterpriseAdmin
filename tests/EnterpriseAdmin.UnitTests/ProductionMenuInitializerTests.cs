using EnterpriseAdmin.Api.Data;
#if INCLUDE_EXAMPLE_MODULES
using EnterpriseAdmin.Api.Modules.Expenses;
#endif
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Domain;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.UnitTests;

public sealed class ProductionMenuInitializerTests
{
    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"ProdMenuInit_{Guid.NewGuid()}")
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task EnsureMenusAndBuiltInRoleBindings_OnEmptyDb_CreatesMenusOnlyAndIsIdempotent()
    {
        await using var db = CreateDb();
        var utcNow = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);

        var first = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow);
        Assert.True(first.MenusCreated > 0);
        Assert.Equal(0, first.RoleMenusCreated);
        Assert.Empty(first.MatchedRoles);
        Assert.Empty(await db.Users.ToListAsync());
        Assert.Empty(await db.Roles.ToListAsync());
        Assert.Empty(await db.Departments.ToListAsync());

        // Second run must be completely idempotent
        var second = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow.AddMinutes(1));
        Assert.Equal(0, second.MenusCreated);
        Assert.Equal(0, second.RoleMenusCreated);
    }

    [Fact]
    public async Task EnsureMenusAndBuiltInRoleBindings_OnLegacyDb_BindsBuiltInRolesWithoutExpandingCustomRoles()
    {
        await using var db = CreateDb();
        var utcNow = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);

        var sysAdminRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "SystemAdmin", NormalizedName = "SYSTEMADMIN", IsSystemProtected = true };
        var employeeRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "Employee", NormalizedName = "EMPLOYEE" };
        var customRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "CustomViewer", NormalizedName = "CUSTOMVIEWER" };
        db.Roles.AddRange(sysAdminRole, employeeRole, customRole);
        await db.SaveChangesAsync();

        var first = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow);
        Assert.True(first.MenusCreated > 0);
        Assert.True(first.RoleMenusCreated > 0);
        Assert.Contains("SYSTEMADMIN", first.MatchedRoles);
#if INCLUDE_EXAMPLE_MODULES
        Assert.Contains("EMPLOYEE", first.MatchedRoles);
#endif
        Assert.DoesNotContain("CUSTOMVIEWER", first.MatchedRoles);

        // Custom role must receive zero automatic menu bindings
        var customBindings = await db.RoleMenus.Where(rm => rm.RoleId == customRole.Id).ToListAsync();
        Assert.Empty(customBindings);

        // Re-running must not duplicate bindings
        var second = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow.AddMinutes(5));
        Assert.Equal(0, second.MenusCreated);
        Assert.Equal(0, second.RoleMenusCreated);
    }

    [Fact]
    public async Task HalfInitializedStates_EmptyVsPublicOnlyVsFullBindings_BehaveAsExpected()
    {
        await using var db = CreateDb();
        var services = new ServiceCollection();
        services.AddHybridCache();
        using var provider = services.BuildServiceProvider();
        var cache = new AuthCache(provider.GetRequiredService<HybridCache>());
        var service = new MenuAuthorizationService(db, cache);
        var utcNow = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);

        var sysAdminRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "SystemAdmin", NormalizedName = "SYSTEMADMIN", IsSystemProtected = true };
        var employeeRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "Employee", NormalizedName = "EMPLOYEE" };
        db.Roles.AddRange(sysAdminRole, employeeRole);

        var adminUserId = Guid.NewGuid();
        var empUserId = Guid.NewGuid();
        db.UserRoles.AddRange(
            new Microsoft.AspNetCore.Identity.IdentityUserRole<Guid> { UserId = adminUserId, RoleId = sysAdminRole.Id },
            new Microsoft.AspNetCore.Identity.IdentityUserRole<Guid> { UserId = empUserId, RoleId = employeeRole.Id });
        await db.SaveChangesAsync();

        var adminPerms = new[]
        {
            PermissionsModule.RolesRead, PermissionsModule.RolesManage,
            PermissionsModule.MenusRead, PermissionsModule.MenusManage,
            OrganizationModule.UsersRead, OrganizationModule.UsersManage
        };
#if INCLUDE_EXAMPLE_MODULES
        var empPerms = new[]
        {
            ExpensesModule.Read, ExpensesModule.Create
        };
#else
        var empPerms = Array.Empty<string>();
#endif

        // State 1: Empty menus -> AccessibleRoutes is empty (MenuRouteGuard falls back to fallbackPermissions)
        var emptyNav = await service.GetUserNavigationAsync(new UserNavigationQuery([sysAdminRole.Id], adminPerms), CancellationToken.None);
        Assert.Empty(emptyNav.AccessibleRoutes);

        // State 2: Half-initialized (public dashboard only, no role bindings) -> AccessibleRoutes has "/"
        // MenuRouteGuard sees AccessibleRoutes.length > 0 and stops falling back, locking out /permissions/roles
        db.MenuItems.Add(new MenuItem
        {
            Id = Guid.NewGuid(),
            Type = MenuType.Menu,
            Code = "menu.dashboard",
            Title = "工作台",
            Path = "/",
            IsVisible = true,
            IsActive = true,
            IsPublic = true,
            SortOrder = 10,
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        });
        await db.SaveChangesAsync();
        await cache.InvalidateAsync();

        var halfNav = await service.GetUserNavigationAsync(new UserNavigationQuery([sysAdminRole.Id], adminPerms), CancellationToken.None);
        Assert.Single(halfNav.AccessibleRoutes);
        Assert.Equal("/", halfNav.AccessibleRoutes[0].Path);
        Assert.DoesNotContain(halfNav.AccessibleRoutes, r => r.Path == "/permissions/roles");

        // State 3: Full initialization via ProductionMenuInitializer -> Admin not locked out, Employee restricted
        await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow);
        await cache.InvalidateAsync();

        var fullAdminNav = await service.GetUserNavigationAsync(new UserNavigationQuery([sysAdminRole.Id], adminPerms), CancellationToken.None);
        Assert.Contains(fullAdminNav.AccessibleRoutes, r => r.Path == "/permissions/roles");
        Assert.Contains(fullAdminNav.AccessibleRoutes, r => r.Path == "/permissions/menus");
        Assert.Contains(fullAdminNav.AccessibleRoutes, r => r.Path == "/logging/operations");
        Assert.Contains(fullAdminNav.AccessibleRoutes, r => r.Path == "/operations/monitoring");
        Assert.Contains(fullAdminNav.AccessibleRoutes, r => r.Path == "/operations/alerts");
        Assert.Contains("btn.alerts.handle", fullAdminNav.ButtonCodes);
        Assert.Contains("btn.cache.manage", fullAdminNav.ButtonCodes);
#if INCLUDE_EXAMPLE_MODULES
        Assert.Contains(fullAdminNav.AccessibleRoutes, r => r.Path == "/expenses");
        Assert.Contains("btn.expenses.create", fullAdminNav.ButtonCodes);
#endif

        var fullEmpNav = await service.GetUserNavigationAsync(new UserNavigationQuery([employeeRole.Id], empPerms), CancellationToken.None);
#if INCLUDE_EXAMPLE_MODULES
        Assert.Contains(fullEmpNav.AccessibleRoutes, r => r.Path == "/expenses");
        Assert.Contains("btn.expenses.create", fullEmpNav.ButtonCodes);
        Assert.Contains("btn.expenses.delete", fullEmpNav.ButtonCodes);
#else
        Assert.Contains(fullEmpNav.AccessibleRoutes, r => r.Path == "/");
        Assert.Contains(fullEmpNav.AccessibleRoutes, r => r.Path == "/profile");
        Assert.DoesNotContain(fullEmpNav.AccessibleRoutes, r => r.Path == "/expenses");
#endif
        Assert.DoesNotContain(fullEmpNav.AccessibleRoutes, r => r.Path == "/permissions/roles");
        Assert.DoesNotContain(fullEmpNav.AccessibleRoutes, r => r.Path == "/logging/operations");
    }

    [Fact]
    public async Task PreviewMode_ReportsPlannedAdditionsWithoutWritingDatabase()
    {
        await using var db = CreateDb();
        var utcNow = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);

        db.Roles.Add(new ApplicationRole { Id = Guid.NewGuid(), Name = "SystemAdmin", NormalizedName = "SYSTEMADMIN", IsSystemProtected = true });
        await db.SaveChangesAsync();

        var preview = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow, preview: true);
        Assert.True(preview.IsPreview);
        Assert.False(preview.HasConflicts);
        Assert.True(preview.MenusCreated > 0);
        Assert.True(preview.RoleMenusCreated > 0);
        Assert.Contains("SYSTEMADMIN", preview.MatchedRoles);

        // Preview must not write anything
        Assert.Empty(await db.MenuItems.ToListAsync());
        Assert.Empty(await db.RoleMenus.ToListAsync());

        // Subsequent real apply writes exact same counts
        var applied = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow, preview: false);
        Assert.False(applied.IsPreview);
        Assert.Equal(preview.MenusCreated, applied.MenusCreated);
        Assert.Equal(preview.RoleMenusCreated, applied.RoleMenusCreated);
    }

    [Fact]
    public async Task Apply_PreservesAdminCustomizations_TitleSortOrderAndIsActive()
    {
        await using var db = CreateDb();
        var utcNow = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);

        await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow);

        var targetMenu = await db.MenuItems.SingleAsync(m => m.Code == "menu.users");
        targetMenu.Title = "自定义用户入口";
        targetMenu.SortOrder = 999;
        targetMenu.IsActive = false;
        await db.SaveChangesAsync();

        var rerun = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow.AddMinutes(5));
        Assert.False(rerun.HasConflicts);
        Assert.Equal(0, rerun.MenusCreated);
        Assert.Equal(0, rerun.RoleMenusCreated);

        var reloaded = await db.MenuItems.AsNoTracking().SingleAsync(m => m.Code == "menu.users");
        Assert.Equal("自定义用户入口", reloaded.Title);
        Assert.Equal(999, reloaded.SortOrder);
        Assert.False(reloaded.IsActive);
    }

    [Fact]
    public async Task Conflicts_TypeMismatchOrOccupiedPath_AbortWithoutPartialWrites()
    {
        // Case 1: Existing code has mismatched MenuType
        await using (var db = CreateDb())
        {
            var utcNow = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);
            db.MenuItems.Add(new MenuItem
            {
                Id = Guid.NewGuid(),
                Type = MenuType.Button, // Conflicts with system MenuType.Menu
                Code = "menu.dashboard",
                Title = "错误类型的工作台",
                IsVisible = false,
                IsActive = true,
                SortOrder = 1,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            });
            await db.SaveChangesAsync();

            var result = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow);
            Assert.True(result.HasConflicts);
            Assert.Contains(result.Conflicts, c => c.Code == "menu.dashboard");
            Assert.Equal(0, result.MenusCreated);
            Assert.Equal(0, result.RoleMenusCreated);
            // Must not leave partial menu rows behind
            Assert.Single(await db.MenuItems.ToListAsync());
        }

        // Case 2: Another code already occupies a system route path
        await using (var db = CreateDb())
        {
            var utcNow = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);
            db.MenuItems.Add(new MenuItem
            {
                Id = Guid.NewGuid(),
                Type = MenuType.Menu,
                Code = "custom.roles_override",
                Title = "自定义角色路由",
                Path = "/permissions/roles",
                IsVisible = true,
                IsActive = true,
                SortOrder = 1,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            });
            await db.SaveChangesAsync();

            var result = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, utcNow);
            Assert.True(result.HasConflicts);
            Assert.Contains(result.Conflicts, c => c.Code == "menu.roles");
            Assert.Equal(0, result.MenusCreated);
            Assert.Equal(0, result.RoleMenusCreated);
            Assert.Single(await db.MenuItems.ToListAsync());
        }
    }
}
