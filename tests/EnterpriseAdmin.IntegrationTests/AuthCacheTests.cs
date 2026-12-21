using System.Net;
using System.Net.Http.Json;
using EnterpriseAdmin.Api.Modules.Auth.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class AuthCacheTests
{
    private const string Me = "/api/v1/auth/me";

    [PostgresFact]
    public async Task DepartmentTree_IsSharedAcrossUsersAndRefreshedOnlyAfterCommit()
    {
        await using var app = new PostgresApp();
        await using var db = app.CreateDb();
        var first = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        var peer = await db.Users.SingleAsync(u => u.UserName == "emp.b");
        var department = await db.Departments.SingleAsync(d => d.Id == peer.DepartmentId);
        using var a = app.Services.CreateScope();
        using var b = app.Services.CreateScope();
        var firstAuth = a.ServiceProvider.GetRequiredService<IAuthorizationScopeService>();
        var peerAuth = b.ServiceProvider.GetRequiredService<IAuthorizationScopeService>();
        var initial = await firstAuth.GetCurrentUserContextAsync(first.Id, default);
        var before = app.CommandCount;
        var other = await peerAuth.GetCurrentUserContextAsync(peer.Id, default);
        Assert.Equal(2, app.CommandCount - before); // Only the user and role memberships.
        Assert.Same(initial.AllDepartments, other.AllDepartments);
        Assert.NotEqual(initial.DepartmentName, other.DepartmentName);

        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            department.ParentId = first.DepartmentId;
            department.Name = "Renamed";
            await db.SaveChangesAsync();
            Assert.Same(initial, await firstAuth.GetCurrentUserContextAsync(first.Id, default));
            Assert.Same(other, await peerAuth.GetCurrentUserContextAsync(peer.Id, default));
            await tx.CommitAsync();
        }

        var refreshed = await firstAuth.GetCurrentUserContextAsync(first.Id, default);
        var refreshedPeer = await peerAuth.GetCurrentUserContextAsync(peer.Id, default);
        Assert.NotSame(initial.AllDepartments, refreshed.AllDepartments);
        Assert.Same(refreshed.AllDepartments, refreshedPeer.AllDepartments);
        Assert.Equal(first.DepartmentId, refreshed.AllDepartments.Single(d => d.Id == department.Id).ParentId);
        Assert.Equal(department.Name, refreshedPeer.DepartmentName);
    }

    [PostgresFact]
    public async Task WarmMe_ExecutesNoSql_AndAccountWritesOnlyInvalidateThatUser()
    {
        await using var app = new PostgresApp();
        using var first = await app.LoginAsync("emp.a");
        using var peer = await app.LoginAsync("emp.b");
        await app.Services.GetRequiredService<IAuthCacheInvalidator>().InvalidateAsync();
        var before = app.CommandCount;
        var employee = await first.GetFromJsonAsync<CurrentUserDto>(Me);
        Assert.True(app.CommandCount > before);
        Assert.Contains(ExpensesModule.Create, employee!.Permissions);
        var other = await peer.GetFromJsonAsync<CurrentUserDto>(Me);
        var warm = app.CommandCount;
        Assert.Equal(employee.Id, (await first.GetFromJsonAsync<CurrentUserDto>(Me))!.Id);
        // A background request-log batch may execute one SQL command during a cached request.
        Assert.InRange(Math.Abs(app.CommandCount - warm), 0, 1);

        await using var db = app.CreateDb();
        var user = await db.Users.SingleAsync(u => u.Id == employee.Id);
        user.IsActive = false;
        await db.SaveChangesAsync();
        Assert.Equal(other!.Id, (await peer.GetFromJsonAsync<CurrentUserDto>(Me))!.Id);
        Assert.InRange(Math.Abs(app.CommandCount - warm), 0, 1);
        Assert.Equal(HttpStatusCode.Unauthorized, (await first.GetAsync(Me)).StatusCode);
        Assert.True(app.CommandCount > warm);
    }

    [PostgresFact]
    public async Task Logout_RevokesExistingSessions_AndLeavesPeerWithSameRoleWarm()
    {
        await using var app = new PostgresApp();
        using var first = await app.LoginAsync("emp.a");
        using var second = await app.LoginAsync("emp.a");
        using var peer = await app.LoginAsync("emp.b");
        Assert.Equal(HttpStatusCode.OK, (await second.GetAsync(Me)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await first.PostAsync("/api/v1/auth/logout", null)).StatusCode);
        var warm = app.CommandCount;
        Assert.Equal(HttpStatusCode.OK, (await peer.GetAsync(Me)).StatusCode);
        Assert.Equal(warm, app.CommandCount);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.GetAsync(Me)).StatusCode);
    }

    [PostgresFact]
    public async Task MultipleSaves_InvalidateAllAffectedUsersOnlyAfterCommit_AndRollbackKeepsCacheWarm()
    {
        await using var app = new PostgresApp();
        using var first = await app.LoginAsync("emp.a");
        using var second = await app.LoginAsync("emp.b");
        using var manager = await app.LoginAsync("mgr.a");
        await using var db = app.CreateDb();
        var user = await db.Users.SingleAsync(u => u.UserName == "emp.a");
        var membership = await db.UserRoles.SingleAsync(ur => ur.UserId == user.Id);
        var peer = await db.Users.SingleAsync(u => u.UserName == "emp.b");
        var warm = app.CommandCount;
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            user.IsActive = false;
            await db.SaveChangesAsync();
            await tx.RollbackAsync();
        }
        await db.Entry(user).ReloadAsync();
        Assert.Equal(user.Id, (await first.GetFromJsonAsync<CurrentUserDto>(Me))!.Id);
        Assert.Equal(warm, app.CommandCount);

        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            db.UserRoles.Remove(membership);
            await db.SaveChangesAsync();
            peer.DisplayName = "Updated peer";
            await db.SaveChangesAsync();
            Assert.Contains(ExpensesModule.Create, (await first.GetFromJsonAsync<CurrentUserDto>(Me))!.Permissions);
            Assert.NotEqual(peer.DisplayName, (await second.GetFromJsonAsync<CurrentUserDto>(Me))!.DisplayName);
            Assert.Equal(warm, app.CommandCount);
            await tx.CommitAsync();
        }
        Assert.Equal("mgr.a", (await manager.GetFromJsonAsync<CurrentUserDto>(Me))!.UserName);
        Assert.Equal(warm, app.CommandCount);
        var updated = await first.GetFromJsonAsync<CurrentUserDto>(Me);
        Assert.Empty(updated!.Roles);
        Assert.Empty(updated.Permissions);
        Assert.Equal(peer.DisplayName, (await second.GetFromJsonAsync<CurrentUserDto>(Me))!.DisplayName);
    }

    [PostgresFact]
    public async Task RoleChanges_RefreshGrantsAndNavigationWithoutEvictingOtherRoles()
    {
        await using var app = new PostgresApp();
        using var first = await app.LoginAsync("emp.a");
        using var second = await app.LoginAsync("emp.b");
        using var manager = await app.LoginAsync("mgr.a");
        await using var db = app.CreateDb();
        var grant = await db.RolePermissionGrants.SingleAsync(g => g.Role.Name == "Employee" && g.PermissionCode == ExpensesModule.Create);
        var menus = await db.RoleMenus.Where(rm => rm.RoleId == grant.RoleId).ToListAsync();
        var original = await first.GetFromJsonAsync<CurrentUserDto>(Me);
        Assert.NotEmpty(original!.ButtonCodes);
        var warm = app.CommandCount;
        db.RolePermissionGrants.Remove(grant);
        db.RoleMenus.RemoveRange(menus);
        db.SaveChanges();
        Assert.Contains(ExpensesModule.Create, (await manager.GetFromJsonAsync<CurrentUserDto>(Me))!.Permissions);
        Assert.Equal(warm, app.CommandCount);
        foreach (var client in new[] { first, second })
        {
            var updated = await client.GetFromJsonAsync<CurrentUserDto>(Me);
            Assert.DoesNotContain(ExpensesModule.Create, updated!.Permissions);
            Assert.Empty(updated.ButtonCodes);
        }
    }
}
