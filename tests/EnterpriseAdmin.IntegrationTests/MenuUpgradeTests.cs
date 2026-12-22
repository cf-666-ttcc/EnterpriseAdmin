using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class MenuUpgradeTests
{
    [PostgresFact]
    public async Task ProductionMenuInitializer_UpgradesEmptyMenuCatalog_IdempotentlyWithoutExpandingCustomRoles()
    {
        await using var app = new PostgresApp();
        await using (var db = app.CreateDb())
        {
            // Simulate a legacy upgraded database where menus/role_menus tables exist but are empty,
            // plus an existing custom role that must not receive automatic menu grants.
            await db.RoleMenus.ExecuteDeleteAsync();
            await db.MenuItems.ExecuteDeleteAsync();

            var customRole = new ApplicationRole
            {
                Id = Guid.NewGuid(),
                Name = "LegacyCustomRole",
                NormalizedName = "LEGACYCUSTOMROLE",
                Description = "Custom role from legacy production",
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            };
            db.Roles.Add(customRole);
            await db.SaveChangesAsync();

            var first = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, DateTime.UtcNow);
            Assert.True(first.MenusCreated > 0);
            Assert.True(first.RoleMenusCreated > 0);
            Assert.DoesNotContain("LEGACYCUSTOMROLE", first.MatchedRoles);

            var second = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, DateTime.UtcNow);
            Assert.Equal(0, second.MenusCreated);
            Assert.Equal(0, second.RoleMenusCreated);

            Assert.Empty(await db.RoleMenus.Where(rm => rm.RoleId == customRole.Id).ToListAsync());
        }

        // Invalidate in-memory menu cache after direct DB initialization
        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IAuthCacheInvalidator>().InvalidateAsync();
        }

        // Verify SystemAdmin receives all default menus, buttons, and API permissions across modules
        using var adminClient = await app.LoginAsync("sysadmin");
        var adminMe = await adminClient.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        var adminRoutes = adminMe.GetProperty("accessibleRoutes").EnumerateArray()
            .Select(r => r.GetProperty("path").GetString())
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("/permissions/roles", adminRoutes);
        Assert.Contains("/permissions/menus", adminRoutes);
        Assert.Contains("/logging/operations", adminRoutes);
        Assert.Contains("/operations/monitoring", adminRoutes);
        Assert.Contains("/operations/alerts", adminRoutes);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/api/v1/roles")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/api/v1/logging/operations?page=1&pageSize=10")).StatusCode);
#if INCLUDE_EXAMPLE_MODULES
        Assert.Contains("/expenses", adminRoutes);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/api/v1/expenses")).StatusCode);
#else
        Assert.DoesNotContain("/expenses", adminRoutes);
        Assert.Equal(HttpStatusCode.NotFound, (await adminClient.GetAsync("/api/v1/expenses")).StatusCode);
#endif

        // Verify Employee only gets allowed routes/buttons and cannot access admin APIs
        using var empClient = await app.LoginAsync("emp.a");
        var empMe = await empClient.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        var empRoutes = empMe.GetProperty("accessibleRoutes").EnumerateArray()
            .Select(r => r.GetProperty("path").GetString())
            .ToHashSet(StringComparer.Ordinal);
#if INCLUDE_EXAMPLE_MODULES
        Assert.Contains("/expenses", empRoutes);
        Assert.Equal(HttpStatusCode.OK, (await empClient.GetAsync("/api/v1/expenses")).StatusCode);
#else
        Assert.Contains("/", empRoutes);
        Assert.Contains("/profile", empRoutes);
        Assert.DoesNotContain("/expenses", empRoutes);
        Assert.Equal(HttpStatusCode.NotFound, (await empClient.GetAsync("/api/v1/expenses")).StatusCode);
#endif
        Assert.DoesNotContain("/permissions/roles", empRoutes);
        Assert.Equal(HttpStatusCode.Forbidden, (await empClient.GetAsync("/api/v1/roles")).StatusCode);
    }

    [PostgresFact]
    public async Task ProductionMenuInitializer_UpgradesHalfInitializedPublicDashboardOnlyState_RestoresAdminRoutes()
    {
        await using var app = new PostgresApp();
        await using (var db = app.CreateDb())
        {
            // Simulate half-initialized state: only public dashboard exists, no role_menus bindings
            await db.RoleMenus.ExecuteDeleteAsync();
            await db.MenuItems.ExecuteDeleteAsync();

            var utcNow = DateTime.UtcNow;
            db.MenuItems.Add(new MenuItem
            {
                Id = Guid.NewGuid(),
                Type = MenuType.Menu,
                Code = "menu.dashboard",
                Title = "工作台",
                Path = "/",
                ComponentKey = "DashboardPage",
                IsVisible = true,
                IsActive = true,
                IsPublic = true,
                SortOrder = 10,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            });
            await db.SaveChangesAsync();
        }

        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IAuthCacheInvalidator>().InvalidateAsync();
        }

        // Before initialization: sysadmin only sees "/" and loses /permissions/roles
        using (var adminBefore = await app.LoginAsync("sysadmin"))
        {
            var meBefore = await adminBefore.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
            var routesBefore = meBefore.GetProperty("accessibleRoutes").EnumerateArray()
                .Select(r => r.GetProperty("path").GetString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("/", routesBefore);
            Assert.DoesNotContain("/permissions/roles", routesBefore);
        }

        // Preview then apply production menu initializer
        await using (var db = app.CreateDb())
        {
            var preview = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, DateTime.UtcNow, preview: true);
            Assert.False(preview.HasConflicts);
            Assert.True(preview.MenusCreated > 0);
            Assert.True(preview.RoleMenusCreated > 0);

            var applied = await ProductionMenuInitializer.EnsureMenusAndBuiltInRoleBindingsAsync(db, DateTime.UtcNow, preview: false);
            Assert.False(applied.HasConflicts);
            Assert.Equal(preview.MenusCreated, applied.MenusCreated);
            Assert.Equal(preview.RoleMenusCreated, applied.RoleMenusCreated);
        }

        using (var scope = app.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IAuthCacheInvalidator>().InvalidateAsync();
        }

        // After initialization: sysadmin regains all initialized routes including /permissions/roles, /audit, and monitoring
        using (var adminAfter = await app.LoginAsync("sysadmin"))
        {
            var meAfter = await adminAfter.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
            var routesAfter = meAfter.GetProperty("accessibleRoutes").EnumerateArray()
                .Select(r => r.GetProperty("path").GetString())
                .ToHashSet(StringComparer.Ordinal);
            Assert.Contains("/permissions/roles", routesAfter);
            Assert.Contains("/permissions/menus", routesAfter);
            Assert.Contains("/logging/operations", routesAfter);
            Assert.Contains("/operations/monitoring", routesAfter);
#if INCLUDE_EXAMPLE_MODULES
            Assert.Contains("/expenses", routesAfter);
#else
            Assert.DoesNotContain("/expenses", routesAfter);
#endif
        }
    }
}
