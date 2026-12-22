using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Expenses;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Logging;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.UnitTests;

public sealed class ProductionAdminBootstrapTests
{
    private static ServiceProvider BuildServices()
    {
        var dbName = $"BootstrapAdmin_{Guid.NewGuid()}";
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.Password.RequireDigit = true;
                o.Password.RequiredLength = 8;
                o.Password.RequireNonAlphanumeric = true;
                o.Password.RequireUppercase = true;
                o.Password.RequireLowercase = true;
            })
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<AppDbContext>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task ExecuteAsync_OnFreshDb_CreatesSingleSystemAdminAndRefusesSecondRun()
    {
        await using var sp = BuildServices();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();
        var utcNow = new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc);

        var first = await ProductionAdminBootstrap.ExecuteAsync(
            db,
            userManager,
            roleManager,
            new ProductionAdminBootstrap.BootstrapOptions("prod.admin", "ProdAdmin!2026"),
            utcNow);

        Assert.True(first.Succeeded);
        Assert.False(first.AlreadyInitialized);
        Assert.NotNull(first.AdminUserId);

        // Verify only SystemAdmin user and role created, no menus or demo data
        Assert.Single(await db.Users.ToListAsync());
        Assert.Single(await db.Roles.ToListAsync());
        Assert.Single(await db.Departments.ToListAsync());
        Assert.Empty(await db.MenuItems.ToListAsync());

        // Verify SystemAdmin receives all registered permissions across enabled modules
        var grants = await db.RolePermissionGrants.Select(g => g.PermissionCode).ToListAsync();
        Assert.Equal(
            PermissionCatalog.AllCodes.OrderBy(c => c, StringComparer.Ordinal),
            grants.OrderBy(c => c, StringComparer.Ordinal));
#if INCLUDE_EXAMPLE_MODULES
        Assert.Contains(ExpensesModule.Read, grants);
#endif
        Assert.Contains(LoggingModule.Read, grants);

        // Second execution must be refused (one-time only)
        var second = await ProductionAdminBootstrap.ExecuteAsync(
            db,
            userManager,
            roleManager,
            new ProductionAdminBootstrap.BootstrapOptions("another.admin", "Another!2026"),
            utcNow.AddMinutes(1));

        Assert.False(second.Succeeded);
        Assert.True(second.AlreadyInitialized);
        Assert.Single(await db.Users.ToListAsync());
    }

    [Fact]
    public async Task ExecuteAsync_WithMissingCredentials_FailsFast()
    {
        await using var sp = BuildServices();
        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<ApplicationRole>>();

        var result = await ProductionAdminBootstrap.ExecuteAsync(
            db,
            userManager,
            roleManager,
            new ProductionAdminBootstrap.BootstrapOptions("", ""),
            DateTime.UtcNow);

        Assert.False(result.Succeeded);
        Assert.Empty(await db.Users.ToListAsync());
    }
}
