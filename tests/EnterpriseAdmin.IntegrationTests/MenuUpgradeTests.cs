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
            scope.ServiceProvider.GetRequiredService<IMenuAuthorizationService>().InvalidateMenuCache();
        }

        // Verify SystemAdmin is not locked out and still respects SoD
        using var adminClient = await app.LoginAsync("sysadmin");
        var adminMe = await adminClient.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        var adminRoutes = adminMe.GetProperty("accessibleRoutes").EnumerateArray()
            .Select(r => r.GetProperty("path").GetString())
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("/permissions/roles", adminRoutes);
        Assert.Contains("/permissions/menus", adminRoutes);
        Assert.DoesNotContain("/expenses", adminRoutes);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/api/v1/roles")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await adminClient.GetAsync("/api/v1/expenses")).StatusCode);

        // Verify Employee only gets allowed routes/buttons and cannot access admin APIs
        using var empClient = await app.LoginAsync("emp.a");
        var empMe = await empClient.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        var empRoutes = empMe.GetProperty("accessibleRoutes").EnumerateArray()
            .Select(r => r.GetProperty("path").GetString())
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("/expenses", empRoutes);
        Assert.DoesNotContain("/permissions/roles", empRoutes);
        Assert.Equal(HttpStatusCode.OK, (await empClient.GetAsync("/api/v1/expenses")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await empClient.GetAsync("/api/v1/roles")).StatusCode);
    }
}
