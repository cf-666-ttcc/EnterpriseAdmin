using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Expenses;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Logging;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Domain;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.UnitTests;

public sealed class MenuAuthorizationTests
{
    private static AppDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"MenuTests_{Guid.NewGuid()}")
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task InvalidatingUserDuringLoad_DiscardsOldResultAndKeepsOtherUsersWarm()
    {
        var services = new ServiceCollection();
        services.AddHybridCache();
        using var provider = services.BuildServiceProvider();
        var cache = new AuthCache(provider.GetRequiredService<HybridCache>());
        var first = AuthCache.User(Guid.NewGuid());
        var peer = AuthCache.User(Guid.NewGuid());
        var loading = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loads = 0;
        await cache.ReadAsync(peer, [peer], _ => Task.FromResult("warm"), default);
        var pending = cache.ReadAsync(first, [first], async _ =>
        {
            if (++loads > 1) return "updated";
            loading.SetResult();
            await release.Task;
            return "stale";
        }, default);
        await loading.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cache.InvalidateAsync(new HashSet<string> { first });
        release.SetResult();
        Assert.Equal("updated", await pending);
        Assert.Equal(2, loads);
        Assert.Equal("warm", await cache.ReadAsync(peer, [peer], _ => Task.FromResult("reloaded"), default));
    }

    [Fact]
    public void BuildUserNavigation_CascadesInactiveDirectory_AndPrunesEmptyDirectories()
    {
        var dirActive = new MenuItem { Id = Guid.NewGuid(), Type = MenuType.Directory, Code = "dir.a", Title = "目录A", SortOrder = 1, IsVisible = true, IsActive = true };
        var dirEmpty = new MenuItem { Id = Guid.NewGuid(), Type = MenuType.Directory, Code = "dir.empty", Title = "空目录", SortOrder = 2, IsVisible = true, IsActive = true };
        var dirDisabled = new MenuItem { Id = Guid.NewGuid(), Type = MenuType.Directory, Code = "dir.off", Title = "已停用目录", SortOrder = 3, IsVisible = true, IsActive = false };

        var menuA = new MenuItem { Id = Guid.NewGuid(), ParentId = dirActive.Id, Type = MenuType.Menu, Code = "menu.a", Title = "菜单A", Path = "/a", PermissionCode = ExpensesModule.Read, SortOrder = 1, IsVisible = true, IsActive = true };
        var menuDetailHidden = new MenuItem { Id = Guid.NewGuid(), ParentId = menuA.Id, Type = MenuType.Menu, Code = "menu.a.detail", Title = "详情", Path = "/a/:id", PermissionCode = ExpensesModule.Read, SortOrder = 1, IsVisible = false, IsActive = true };
        var btnActive = new MenuItem { Id = Guid.NewGuid(), ParentId = menuA.Id, Type = MenuType.Button, Code = "btn.a.create", Title = "新建", PermissionCode = ExpensesModule.Create, SortOrder = 10, IsVisible = false, IsActive = true };
        var btnDisabled = new MenuItem { Id = Guid.NewGuid(), ParentId = menuA.Id, Type = MenuType.Button, Code = "btn.a.disabled", Title = "已停用按钮", PermissionCode = ExpensesModule.Create, SortOrder = 20, IsVisible = false, IsActive = false };

        var menuUnderEmpty = new MenuItem { Id = Guid.NewGuid(), ParentId = dirEmpty.Id, Type = MenuType.Menu, Code = "menu.ungranted", Title = "无权菜单", Path = "/no", PermissionCode = LoggingModule.Read, SortOrder = 1, IsVisible = true, IsActive = true };
        var menuUnderDisabled = new MenuItem { Id = Guid.NewGuid(), ParentId = dirDisabled.Id, Type = MenuType.Menu, Code = "menu.under.off", Title = "子菜单", Path = "/off", SortOrder = 1, IsVisible = true, IsActive = true, IsPublic = true };
        var btnUnderDisabled = new MenuItem { Id = Guid.NewGuid(), ParentId = menuUnderDisabled.Id, Type = MenuType.Button, Code = "btn.under.off", Title = "子按钮", SortOrder = 1, IsVisible = false, IsActive = true, IsPublic = true };

        var all = new[] { dirActive, dirEmpty, dirDisabled, menuA, menuDetailHidden, btnActive, btnDisabled, menuUnderEmpty, menuUnderDisabled, btnUnderDisabled };
        var grantedMenus = new HashSet<Guid> { menuA.Id, menuDetailHidden.Id, btnActive.Id, btnDisabled.Id };
        var userPerms = new HashSet<string>(StringComparer.Ordinal) { ExpensesModule.Read, ExpensesModule.Create };

        var nav = MenuTreeBuilder.BuildUserNavigation(all, grantedMenus, userPerms);

        // Only dirActive survives (dirEmpty has no authorized menu; dirDisabled cascades IsActive=false)
        Assert.Single(nav.Menus);
        Assert.Equal("dir.a", nav.Menus[0].Code);
        Assert.Single(nav.Menus[0].Children);
        Assert.Equal("menu.a", nav.Menus[0].Children[0].Code);
        // Hidden detail route is NOT in sidebar children, but IS in AccessibleRoutes with parent breadcrumb trail
        Assert.Empty(nav.Menus[0].Children[0].Children);
        Assert.Contains(nav.AccessibleRoutes, r => r.Path == "/a" && r.ParentTitles.SequenceEqual(["目录A"]));
        Assert.Contains(nav.AccessibleRoutes, r => r.Path == "/a/:id" && !r.IsVisible && r.ParentTitles.SequenceEqual(["目录A", "菜单A"]));
        Assert.DoesNotContain(nav.AccessibleRoutes, r => r.Path == "/off");

        // Only btnActive survives; btnDisabled and btnUnderDisabled are excluded
        Assert.Equal(["btn.a.create"], nav.ButtonCodes);
    }

    [Fact]
    public void BuildUserNavigation_RequiresBackendPermissionDefenseInDepth()
    {
        var menu = new MenuItem { Id = Guid.NewGuid(), Type = MenuType.Menu, Code = "menu.exp", Title = "费用", Path = "/expenses", PermissionCode = ExpensesModule.Read, IsVisible = true, IsActive = true };
        var btn = new MenuItem { Id = Guid.NewGuid(), ParentId = menu.Id, Type = MenuType.Button, Code = "btn.exp.export", Title = "导出", PermissionCode = ExpensesModule.Export, IsVisible = false, IsActive = true };

        // RoleMenu has both menu and button, but RolePermissionGrant only has expenses.read (no expenses.export)
        var nav = MenuTreeBuilder.BuildUserNavigation(
            [menu, btn],
            new HashSet<Guid> { menu.Id, btn.Id },
            new HashSet<string>(StringComparer.Ordinal) { ExpensesModule.Read });

        Assert.Single(nav.Menus);
        Assert.Empty(nav.ButtonCodes);
    }

    [Fact]
    public void MenuTreeBuilder_ValidatesHierarchyCyclesAndPaths()
    {
        var dir = new MenuItem { Id = Guid.NewGuid(), Type = MenuType.Directory, Code = "dir.1", Title = "D1" };
        var menu = new MenuItem { Id = Guid.NewGuid(), ParentId = dir.Id, Type = MenuType.Menu, Code = "menu.1", Title = "M1", Path = "/m1" };
        var btn = new MenuItem { Id = Guid.NewGuid(), ParentId = menu.Id, Type = MenuType.Button, Code = "btn.1", Title = "B1" };

        // Button cannot be root or under Directory
        Assert.Throws<ApiException>(() => MenuTreeBuilder.ValidateHierarchy(MenuType.Button, null));
        Assert.Throws<ApiException>(() => MenuTreeBuilder.ValidateHierarchy(MenuType.Button, dir));

        // Directory/Menu cannot be placed under Button
        Assert.Throws<ApiException>(() => MenuTreeBuilder.ValidateHierarchy(MenuType.Menu, btn));
        Assert.Throws<ApiException>(() => MenuTreeBuilder.ValidateHierarchy(MenuType.Directory, menu));

        // Cannot demote Menu with Button children into Directory
        Assert.Throws<ApiException>(() => MenuTreeBuilder.ValidateHierarchy(MenuType.Directory, null, [btn]));

        // Cycle detection
        var lookup = new Dictionary<Guid, Guid?> { [dir.Id] = null, [menu.Id] = dir.Id };
        Assert.Throws<ApiException>(() => MenuTreeBuilder.EnsureNoCycle(dir.Id, menu.Id, lookup));
        Assert.Throws<ApiException>(() => MenuTreeBuilder.EnsureNoCycle(dir.Id, dir.Id, lookup));

        // Open-redirect / whitespace path rejected
        Assert.Throws<ApiException>(() => MenuTreeBuilder.NormalizeAndValidatePath(MenuType.Menu, "//evil.com"));
        Assert.Throws<ApiException>(() => MenuTreeBuilder.NormalizeAndValidatePath(MenuType.Menu, "relative/path"));
        Assert.Throws<ApiException>(() => MenuTreeBuilder.NormalizeAndValidatePath(MenuType.Menu, "/bad path"));
        Assert.Throws<ApiException>(() => MenuTreeBuilder.NormalizeAndValidatePath(MenuType.Menu, ""));
        Assert.Equal("/valid/path", MenuTreeBuilder.NormalizeAndValidatePath(MenuType.Menu, " /valid/path "));
    }

    [Fact]
    public async Task MenuAuthorizationService_CachesAndInvalidatesCleanly()
    {
        await using var db = CreateDb();
        var services = new ServiceCollection();
        services.AddHybridCache();
        using var provider = services.BuildServiceProvider();
        var cache = new AuthCache(provider.GetRequiredService<HybridCache>());
        var service = new MenuAuthorizationService(db, cache);

        var roleId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var menu = new MenuItem { Id = Guid.NewGuid(), Type = MenuType.Menu, Code = "menu.custom", Title = "自定义菜单", Path = "/custom", IsVisible = true, IsActive = true };
        var btn = new MenuItem { Id = Guid.NewGuid(), ParentId = menu.Id, Type = MenuType.Button, Code = "btn.custom.run", Title = "执行", IsVisible = false, IsActive = true };

        db.Roles.Add(new ApplicationRole { Id = roleId, Name = "CustomRole", NormalizedName = "CUSTOMROLE" });
        db.Users.Add(new ApplicationUser { Id = userId, UserName = "u1", DisplayName = "U1", IsActive = true });
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = userId, RoleId = roleId });
        db.MenuItems.AddRange(menu, btn);
        db.RoleMenus.AddRange(
            new RoleMenu { Id = Guid.NewGuid(), RoleId = roleId, MenuItemId = menu.Id },
            new RoleMenu { Id = Guid.NewGuid(), RoleId = roleId, MenuItemId = btn.Id });
        await db.SaveChangesAsync();

        var first = await service.GetUserNavigationAsync(new UserNavigationQuery([roleId], []), CancellationToken.None);
        Assert.Single(first.Menus);
        Assert.Equal(["btn.custom.run"], first.ButtonCodes);

        // Disable button in DB and invalidate cache
        btn.IsActive = false;
        await db.SaveChangesAsync();
        await cache.InvalidateAsync();

        var second = await service.GetUserNavigationAsync(new UserNavigationQuery([roleId], []), CancellationToken.None);
        Assert.Single(second.Menus);
        Assert.Empty(second.ButtonCodes);
    }

    [Fact]
    public async Task SystemAdmin_RuntimeFallbackGrantsAllPermissionsAndActiveMenus_WhileOrdinaryRoleStaysRestricted()
    {
        await using var db = CreateDb();
        var services = new ServiceCollection();
        services.AddHybridCache();
        using var provider = services.BuildServiceProvider();
        var cache = new AuthCache(provider.GetRequiredService<HybridCache>());
        var scopeService = new AuthorizationScopeService(db, cache);
        var menuService = new MenuAuthorizationService(db, cache);

        var sysAdminRoleId = Guid.NewGuid();
        var ordinaryRoleId = Guid.NewGuid();
        var adminUserId = Guid.NewGuid();
        var ordinaryUserId = Guid.NewGuid();

        db.Roles.AddRange(
            new ApplicationRole { Id = sysAdminRoleId, Name = "SystemAdmin", NormalizedName = "SYSTEMADMIN", IsSystemProtected = true },
            new ApplicationRole { Id = ordinaryRoleId, Name = "Viewer", NormalizedName = "VIEWER" });
        db.Users.AddRange(
            new ApplicationUser { Id = adminUserId, UserName = "sysadmin", DisplayName = "超级管理员", IsActive = true },
            new ApplicationUser { Id = ordinaryUserId, UserName = "viewer", DisplayName = "普通用户", IsActive = true });
        db.UserRoles.AddRange(
            new IdentityUserRole<Guid> { UserId = adminUserId, RoleId = sysAdminRoleId },
            new IdentityUserRole<Guid> { UserId = ordinaryUserId, RoleId = ordinaryRoleId });

        var auditMenu = new MenuItem { Id = Guid.NewGuid(), Type = MenuType.Menu, Code = "menu.audit", Title = "审计日志", Path = "/audit", PermissionCode = LoggingModule.Read, IsVisible = true, IsActive = true };
        var disabledMenu = new MenuItem { Id = Guid.NewGuid(), Type = MenuType.Menu, Code = "menu.disabled", Title = "已停用菜单", Path = "/disabled", PermissionCode = LoggingModule.Read, IsVisible = true, IsActive = false };
        var customBtn = new MenuItem { Id = Guid.NewGuid(), ParentId = auditMenu.Id, Type = MenuType.Button, Code = "btn.audit.export", Title = "导出审计", PermissionCode = LoggingModule.Read, IsVisible = false, IsActive = true };
        db.MenuItems.AddRange(auditMenu, disabledMenu, customBtn);
        // Intentionally add zero RolePermissionGrants and zero RoleMenus rows
        await db.SaveChangesAsync();

        var adminCtx = await scopeService.GetCurrentUserContextAsync(adminUserId, CancellationToken.None);
        Assert.Equal(
            PermissionCatalog.AllCodes.OrderBy(c => c, StringComparer.Ordinal),
            adminCtx.PermissionCodes);

        var (_, auditScope) = await scopeService.RequirePermissionWithContextAsync(new PermissionScopeQuery(adminUserId, LoggingModule.Read), CancellationToken.None);
        Assert.True(auditScope.HasPermission);
        Assert.True(auditScope.IsCompanyWide);

        var denied = await Assert.ThrowsAsync<ApiException>(() =>
            scopeService.RequirePermissionWithContextAsync(new PermissionScopeQuery(ordinaryUserId, LoggingModule.Read), CancellationToken.None));
        Assert.Equal("PERMISSION_DENIED", denied.Code);

        var adminNav = await menuService.GetUserNavigationAsync(new UserNavigationQuery([sysAdminRoleId], []), CancellationToken.None);
        Assert.Contains(adminNav.AccessibleRoutes, r => r.Path == "/audit");
        Assert.DoesNotContain(adminNav.AccessibleRoutes, r => r.Path == "/disabled");
        Assert.Contains("btn.audit.export", adminNav.ButtonCodes);

        var ordinaryNav = await menuService.GetUserNavigationAsync(new UserNavigationQuery([ordinaryRoleId], []), CancellationToken.None);
        Assert.Empty(ordinaryNav.AccessibleRoutes);
        Assert.Empty(ordinaryNav.ButtonCodes);
    }
}
