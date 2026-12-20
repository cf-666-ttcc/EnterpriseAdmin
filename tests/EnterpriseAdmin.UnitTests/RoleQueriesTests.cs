using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Application;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Persistence;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.UnitTests;

public sealed class RoleQueriesTests
{
    [Fact]
    public async Task Role_queries_authorize_and_return_mapped_roles_in_name_order()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options);

        var userId = Guid.NewGuid();
        var adminRoleId = Guid.NewGuid();
        var alphaRoleId = Guid.NewGuid();
        var alphaMenuId = Guid.NewGuid();
        var admin = new ApplicationRole
        {
            Id = adminRoleId,
            Name = "SystemAdmin",
            NormalizedName = "SYSTEMADMIN"
        };
        var alpha = new ApplicationRole
        {
            Id = alphaRoleId,
            Name = "Alpha",
            Description = "first",
            PermissionGrants =
            [
                new RolePermissionGrant
                {
                    Id = Guid.NewGuid(),
                    RoleId = alphaRoleId,
                    PermissionCode = PermissionsModule.RolesRead,
                    ScopeType = DataScopeType.Company
                }
            ],
            RoleMenus =
            [
                new RoleMenu { Id = Guid.NewGuid(), RoleId = alphaRoleId, MenuItemId = alphaMenuId }
            ]
        };
        var zulu = new ApplicationRole { Id = Guid.NewGuid(), Name = "Zulu" };

        db.Users.Add(new ApplicationUser
        {
            Id = userId,
            UserName = "admin",
            NormalizedUserName = "ADMIN",
            DisplayName = "Admin",
            IsActive = true
        });
        db.Roles.AddRange(admin, alpha, zulu);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = userId, RoleId = adminRoleId });
        await db.SaveChangesAsync();

        var queries = new RoleQueries(new EfRoleReader(db), new AuthorizationScopeService(db));

        var roles = await queries.ListAsync(userId, CancellationToken.None);
        Assert.Equal(["Alpha", "SystemAdmin", "Zulu"], roles.Select(role => role.Name));

        var mapped = await queries.GetByIdAsync(userId, alphaRoleId, CancellationToken.None);
        Assert.Equal("first", mapped.Description);
        Assert.Equal(PermissionsModule.RolesRead, Assert.Single(mapped.Grants).PermissionCode);
        Assert.Equal(alphaMenuId, Assert.Single(mapped.MenuIds));
    }
}
