using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Audit;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.UnitTests;

public sealed class Phase5RoleOpsUnitTests
{
    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StubModuleStateProvider(IReadOnlyDictionary<string, ModuleRuntimeStatus> statuses) : IModuleStateProvider
    {
        public Task<ModuleRuntimeStatus> GetStatusAsync(string moduleKey, CancellationToken ct) =>
            Task.FromResult(statuses.GetValueOrDefault(moduleKey, ModuleRuntimeStatus.Enabled));

        public Task<IReadOnlyDictionary<string, ModuleRuntimeStatus>> GetAllStatusesAsync(CancellationToken ct) =>
            Task.FromResult(statuses);

        public Task<IReadOnlyDictionary<string, ModuleRuntimeSnapshot>> GetAllRuntimeSnapshotsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, ModuleRuntimeSnapshot>>(
                statuses.ToDictionary(pair => pair.Key, pair => new ModuleRuntimeSnapshot(pair.Value, pair.Value), StringComparer.Ordinal));

        public Task<bool> IsEnabledAsync(string moduleKey, CancellationToken ct) =>
            Task.FromResult(statuses.GetValueOrDefault(moduleKey, ModuleRuntimeStatus.Enabled) != ModuleRuntimeStatus.Disabled);
    }

    private sealed class Fixture : IDisposable
    {
        public required ServiceProvider Services { get; init; }
        public required AppDbContext Db { get; init; }
        public required UserManager<ApplicationUser> UserManager { get; init; }
        public required RoleManager<ApplicationRole> RoleManager { get; init; }
        public required RoleManagementService RoleManagement { get; init; }
        public required EffectivePermissionService EffectivePermissions { get; init; }
        public required Department DeptA { get; init; }
        public required Department DeptA1 { get; init; }
        public required Department DeptB { get; init; }
        public required ApplicationRole SysAdminRole { get; init; }
        public required ApplicationRole DeptAdminRole { get; init; }
        public required ApplicationRole CustomRole { get; init; }
        public required ApplicationUser SysAdmin { get; init; }
        public required ApplicationUser DeptAdmin { get; init; }
        public required ApplicationUser UserA { get; init; }
        public required ApplicationUser UserB { get; init; }
        public required MenuItem MenuRoles { get; init; }

        public void Dispose() => Services.Dispose();
    }

    private static async Task<Fixture> BuildFixtureAsync(
        IReadOnlyDictionary<string, ModuleRuntimeStatus>? moduleStatuses = null)
    {
        var dbName = $"Phase5_{Guid.NewGuid()}";
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddHybridCache();
        services.AddSingleton<TimeProvider>(clock);
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddIdentityCore<ApplicationUser>(o =>
            {
                o.Password.RequireDigit = true;
                o.Password.RequiredLength = 8;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequireUppercase = true;
                o.Password.RequireLowercase = true;
            })
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();

        var sp = services.BuildServiceProvider();
        var db = sp.GetRequiredService<AppDbContext>();
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = sp.GetRequiredService<RoleManager<ApplicationRole>>();

        var utcNow = clock.GetUtcNow().UtcDateTime;
        var deptA = new Department { Id = Guid.CreateVersion7(), Code = "A", Name = "研发部", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptA1 = new Department { Id = Guid.CreateVersion7(), Code = "A1", Name = "前端组", ParentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptB = new Department { Id = Guid.CreateVersion7(), Code = "B", Name = "市场部", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Departments.AddRange(deptA, deptA1, deptB);

        var menuRoles = new MenuItem
        {
            Id = Guid.CreateVersion7(),
            Code = "menu.roles",
            Type = MenuType.Menu,
            Title = "角色与权限",
            Path = "/permissions/roles",
            ComponentKey = "RolesPage",
            PermissionCode = PermissionsModule.RolesRead,
            IsActive = true,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        db.MenuItems.Add(menuRoles);

        var sysAdminRole = new ApplicationRole { Id = Guid.CreateVersion7(), Name = "SystemAdmin", Description = "系统管理员", IsSystemProtected = true, RowVersion = Guid.NewGuid(), CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptAdminRole = new ApplicationRole { Id = Guid.CreateVersion7(), Name = "DeptAdmin", Description = "部门管理员", IsSystemProtected = false, RowVersion = Guid.NewGuid(), CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var customRole = new ApplicationRole { Id = Guid.CreateVersion7(), Name = "CustomViewer", Description = "只读角色", IsSystemProtected = false, RowVersion = Guid.NewGuid(), CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };

        Assert.True((await roleManager.CreateAsync(sysAdminRole)).Succeeded);
        Assert.True((await roleManager.CreateAsync(deptAdminRole)).Succeeded);
        Assert.True((await roleManager.CreateAsync(customRole)).Succeeded);

        db.RolePermissionGrants.AddRange(
            new RolePermissionGrant { Id = Guid.CreateVersion7(), RoleId = deptAdminRole.Id, PermissionCode = PermissionsModule.RolesRead, ScopeType = DataScopeType.Company },
            new RolePermissionGrant { Id = Guid.CreateVersion7(), RoleId = deptAdminRole.Id, PermissionCode = PermissionsModule.RolesManage, ScopeType = DataScopeType.Company },
            new RolePermissionGrant { Id = Guid.CreateVersion7(), RoleId = deptAdminRole.Id, PermissionCode = OrganizationModule.UsersRead, ScopeType = DataScopeType.Department, IncludeSubDepartments = true },
            new RolePermissionGrant { Id = Guid.CreateVersion7(), RoleId = deptAdminRole.Id, PermissionCode = OrganizationModule.UsersManage, ScopeType = DataScopeType.Department, IncludeSubDepartments = true },
            new RolePermissionGrant { Id = Guid.CreateVersion7(), RoleId = customRole.Id, PermissionCode = OrganizationModule.UsersRead, ScopeType = DataScopeType.Department, IncludeSubDepartments = false }
        );
        db.RoleMenus.Add(new RoleMenu { Id = Guid.CreateVersion7(), RoleId = customRole.Id, MenuItemId = menuRoles.Id });

        var sysAdmin = new ApplicationUser { Id = Guid.CreateVersion7(), UserName = "sysadmin", DisplayName = "超管", Email = "sys@local.test", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptAdmin = new ApplicationUser { Id = Guid.CreateVersion7(), UserName = "deptadmin", DisplayName = "研发主管", Email = "dept@local.test", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var userA = new ApplicationUser { Id = Guid.CreateVersion7(), UserName = "alice", DisplayName = "Alice", Email = "alice@local.test", DepartmentId = deptA1.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var userB = new ApplicationUser { Id = Guid.CreateVersion7(), UserName = "bob", DisplayName = "Bob", Email = "bob@local.test", DepartmentId = deptB.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };

        foreach (var u in new[] { sysAdmin, deptAdmin, userA, userB })
        {
            Assert.True((await userManager.CreateAsync(u, "Admin@123456")).Succeeded);
        }

        Assert.True((await userManager.AddToRoleAsync(sysAdmin, "SystemAdmin")).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(deptAdmin, "DeptAdmin")).Succeeded);
        await db.SaveChangesAsync();

        var authCache = new AuthCache(sp.GetRequiredService<HybridCache>());
        var authScope = new AuthorizationScopeService(db);
        var menuAuth = new MenuAuthorizationService(db, authCache, moduleStatuses is not null ? new StubModuleStateProvider(moduleStatuses) : null);
        var auditWriter = new AuditWriter(db, timeProvider: clock);
        var roleManagement = new RoleManagementService(db, roleManager, userManager, authScope, auditWriter, clock);
        var effectivePermissions = new EffectivePermissionService(
            db,
            authScope,
            menuAuth,
            moduleStatuses is not null ? new StubModuleStateProvider(moduleStatuses) : null,
            clock);

        return new Fixture
        {
            Services = sp,
            Db = db,
            UserManager = userManager,
            RoleManager = roleManager,
            RoleManagement = roleManagement,
            EffectivePermissions = effectivePermissions,
            DeptA = deptA,
            DeptA1 = deptA1,
            DeptB = deptB,
            SysAdminRole = sysAdminRole,
            DeptAdminRole = deptAdminRole,
            CustomRole = customRole,
            SysAdmin = sysAdmin,
            DeptAdmin = deptAdmin,
            UserA = userA,
            UserB = userB,
            MenuRoles = menuRoles
        };
    }

    [Fact]
    public async Task DeleteRole_EnforcesSystemProtection_SelfRole_Version_And_InUse_ThenDeletesCleanly()
    {
        using var f = await BuildFixtureAsync();

        // 1. Protected system role cannot be deleted
        var exProtected = await Assert.ThrowsAsync<ApiException>(() =>
            f.RoleManagement.DeleteRoleAsync(new DeleteRoleCommand(f.SysAdmin.Id, f.SysAdminRole.Id, f.SysAdminRole.RowVersion.ToString(), "t1"), CancellationToken.None));
        Assert.Equal(403, exProtected.StatusCode);
        Assert.Equal("SYSTEM_ROLE_PROTECTED", exProtected.Code);

        // 2. Self-held role cannot be deleted
        var exSelf = await Assert.ThrowsAsync<ApiException>(() =>
            f.RoleManagement.DeleteRoleAsync(new DeleteRoleCommand(f.DeptAdmin.Id, f.DeptAdminRole.Id, f.DeptAdminRole.RowVersion.ToString(), "t2"), CancellationToken.None));
        Assert.Equal(403, exSelf.StatusCode);
        Assert.Equal("SELF_ROLE_MODIFICATION_FORBIDDEN", exSelf.Code);

        // 3. Stale rowVersion rejected
        var exVersion = await Assert.ThrowsAsync<ApiException>(() =>
            f.RoleManagement.DeleteRoleAsync(new DeleteRoleCommand(f.SysAdmin.Id, f.CustomRole.Id, Guid.NewGuid().ToString(), "t3"), CancellationToken.None));
        Assert.Equal(409, exVersion.StatusCode);
        Assert.Equal("ROLE_VERSION_CONFLICT", exVersion.Code);

        // 4. Role with assigned members rejected with ROLE_IN_USE
        Assert.True((await f.UserManager.AddToRoleAsync(f.UserA, f.CustomRole.Name!)).Succeeded);
        var exInUse = await Assert.ThrowsAsync<ApiException>(() =>
            f.RoleManagement.DeleteRoleAsync(new DeleteRoleCommand(f.SysAdmin.Id, f.CustomRole.Id, f.CustomRole.RowVersion.ToString(), "t4"), CancellationToken.None));
        Assert.Equal(409, exInUse.StatusCode);
        Assert.Equal("ROLE_IN_USE", exInUse.Code);

        // 5. After removing members, role + grants + menus deleted and audit recorded
        Assert.True((await f.UserManager.RemoveFromRoleAsync(f.UserA, f.CustomRole.Name!)).Succeeded);
        await f.RoleManagement.DeleteRoleAsync(new DeleteRoleCommand(f.SysAdmin.Id, f.CustomRole.Id, f.CustomRole.RowVersion.ToString(), "t5"), CancellationToken.None);

        Assert.Null(await f.Db.Roles.FirstOrDefaultAsync(r => r.Id == f.CustomRole.Id));
        Assert.Empty(await f.Db.RolePermissionGrants.Where(g => g.RoleId == f.CustomRole.Id).ToListAsync());
        Assert.Empty(await f.Db.RoleMenus.Where(rm => rm.RoleId == f.CustomRole.Id).ToListAsync());
        Assert.Contains(await f.Db.AuditEvents.ToListAsync(), a => a.Action == "roles.delete" && a.ResourceId == f.CustomRole.Id.ToString());
    }

    [Fact]
    public async Task CloneRole_CopiesGrantsAndOptionalMenus_AndBlocksNonSysAdminEscalation()
    {
        using var f = await BuildFixtureAsync();

        // SystemAdmin clones with menus
        var cloned = await f.RoleManagement.CloneRoleAsync(
            new CloneRoleCommand(f.SysAdmin.Id, f.CustomRole.Id,
                new CloneRoleRequest("CustomViewerCopy", "克隆副本", IncludeMenus: true), "clone-1"),
            CancellationToken.None);

        Assert.Equal("CustomViewerCopy", cloned.Name);
        Assert.False(cloned.IsSystemProtected);
        Assert.Single(cloned.Grants);
        Assert.Equal(OrganizationModule.UsersRead, cloned.Grants[0].PermissionCode);
        Assert.Single(cloned.MenuIds);
        Assert.Equal(f.MenuRoles.Id, cloned.MenuIds[0]);
        Assert.Equal(0, cloned.MemberCount);

        // Duplicate name conflict
        var exDup = await Assert.ThrowsAsync<ApiException>(() =>
            f.RoleManagement.CloneRoleAsync(new CloneRoleCommand(f.SysAdmin.Id, f.CustomRole.Id,
                new CloneRoleRequest("CustomViewerCopy"), "clone-dup"), CancellationToken.None));
        Assert.Equal(409, exDup.StatusCode);
        Assert.Equal("ROLE_ALREADY_EXISTS", exDup.Code);

        // Clone without menus succeeds for DeptAdmin since CustomRole's UsersRead(Department) is within DeptAdmin's UsersRead(Department+Sub)
        var clonedByDept = await f.RoleManagement.CloneRoleAsync(
            new CloneRoleCommand(f.DeptAdmin.Id, f.CustomRole.Id,
                new CloneRoleRequest("DeptCustomCopy", null, IncludeMenus: false), "clone-2"),
            CancellationToken.None);
        Assert.Empty(clonedByDept.MenuIds);
        Assert.Single(clonedByDept.Grants);

        // DeptAdmin cannot clone SystemAdmin
        var exSys = await Assert.ThrowsAsync<ApiException>(() =>
            f.RoleManagement.CloneRoleAsync(new CloneRoleCommand(f.DeptAdmin.Id, f.SysAdminRole.Id,
                new CloneRoleRequest("FakeAdmin"), "clone-3"), CancellationToken.None));
        Assert.Equal(403, exSys.StatusCode);
        Assert.Equal("ROLE_CLONE_ESCALATION_FORBIDDEN", exSys.Code);

        // DeptAdmin cannot clone a role with wider Company scope or unheld permission
        var wideRole = new ApplicationRole { Id = Guid.CreateVersion7(), Name = "WideAudit", IsSystemProtected = false, RowVersion = Guid.NewGuid() };
        Assert.True((await f.RoleManager.CreateAsync(wideRole)).Succeeded);
        f.Db.RolePermissionGrants.Add(new RolePermissionGrant { Id = Guid.CreateVersion7(), RoleId = wideRole.Id, PermissionCode = AuditModule.Read, ScopeType = DataScopeType.Company });
        await f.Db.SaveChangesAsync();

        var exEsc = await Assert.ThrowsAsync<ApiException>(() =>
            f.RoleManagement.CloneRoleAsync(new CloneRoleCommand(f.DeptAdmin.Id, wideRole.Id,
                new CloneRoleRequest("EscalatedRole"), "clone-4"), CancellationToken.None));
        Assert.Equal(403, exEsc.StatusCode);
        Assert.Equal("ROLE_CLONE_ESCALATION_FORBIDDEN", exEsc.Code);
    }

    [Fact]
    public async Task RoleMembers_EnforcesScope_BatchAdd_SelfGuard_AndLastSysAdminProtection()
    {
        using var f = await BuildFixtureAsync();

        // SystemAdmin adds UserA (DeptA1) and UserB (DeptB) to CustomRole
        var stampBefore = f.UserA.SecurityStamp;
        var addResult = await f.RoleManagement.AddMembersAsync(
            new AddRoleMembersCommand(f.SysAdmin.Id, f.CustomRole.Id,
                new AddRoleMembersRequest([f.UserA.Id, f.UserB.Id]), "add-1"),
            CancellationToken.None);
        Assert.Equal(2, addResult.AddedCount);
        Assert.Equal(0, addResult.SkippedCount);
        Assert.NotEqual(stampBefore, (await f.Db.Users.FirstAsync(u => u.Id == f.UserA.Id)).SecurityStamp);

        // Re-adding skips existing members
        var addAgain = await f.RoleManagement.AddMembersAsync(
            new AddRoleMembersCommand(f.SysAdmin.Id, f.CustomRole.Id,
                new AddRoleMembersRequest([f.UserA.Id]), "add-2"),
            CancellationToken.None);
        Assert.Equal(0, addAgain.AddedCount);
        Assert.Equal(1, addAgain.SkippedCount);

        // DeptAdmin lists members: sees only UserA (TotalInScope=1), while TotalAllMembers=2
        var deptView = await f.RoleManagement.ListMembersAsync(
            new ListRoleMembersQuery(f.DeptAdmin.Id, f.CustomRole.Id,
                new RoleMembersFilters(Page: 1, PageSize: 20)), CancellationToken.None);
        Assert.Equal(1, deptView.TotalInScope);
        Assert.Equal(2, deptView.TotalAllMembers);
        Assert.Single(deptView.Items);
        Assert.Equal(f.UserA.Id, deptView.Items[0].UserId);

        // DeptAdmin cannot add out-of-scope UserB
        var exOutScope = await Assert.ThrowsAsync<ApiException>(() =>
            f.RoleManagement.AddMembersAsync(new AddRoleMembersCommand(f.DeptAdmin.Id, f.CustomRole.Id,
                new AddRoleMembersRequest([f.UserB.Id]), "add-3"), CancellationToken.None));
        Assert.Equal(404, exOutScope.StatusCode);

        // Self-modification forbidden
        var exSelf = await Assert.ThrowsAsync<ApiException>(() =>
            f.RoleManagement.AddMembersAsync(new AddRoleMembersCommand(f.SysAdmin.Id, f.CustomRole.Id,
                new AddRoleMembersRequest([f.SysAdmin.Id]), "add-4"), CancellationToken.None));
        Assert.Equal(403, exSelf.StatusCode);
        Assert.Equal("SELF_ROLE_ASSIGNMENT_FORBIDDEN", exSelf.Code);

        // Removing member works cleanly and rotates security stamp
        var stampBeforeRemove = (await f.Db.Users.FirstAsync(u => u.Id == f.UserA.Id)).SecurityStamp;
        await f.RoleManagement.RemoveMemberAsync(new RemoveRoleMemberCommand(
            f.SysAdmin.Id, f.CustomRole.Id, f.UserA.Id, "rem-1"), CancellationToken.None);
        Assert.False(await f.UserManager.IsInRoleAsync(f.UserA, f.CustomRole.Name!));
        Assert.NotEqual(stampBeforeRemove, (await f.Db.Users.FirstAsync(u => u.Id == f.UserA.Id)).SecurityStamp);

        // Removing self is forbidden
        var exRemSelf = await Assert.ThrowsAsync<ApiException>(() =>
            f.RoleManagement.RemoveMemberAsync(new RemoveRoleMemberCommand(
                f.SysAdmin.Id, f.SysAdminRole.Id, f.SysAdmin.Id, "rem-self"), CancellationToken.None));
        Assert.Equal(403, exRemSelf.StatusCode);

        // Last active SystemAdmin cannot be removed even by another SystemAdmin-privileged actor
        var externalActorId = Guid.CreateVersion7();
        var stubScope = new ExternalSysAdminScopeStub(externalActorId);
        var auditWriter = new AuditWriter(f.Db);
        var svcWithStub = new RoleManagementService(f.Db, f.RoleManager, f.UserManager, stubScope, auditWriter);
        var exLastAdmin = await Assert.ThrowsAsync<ApiException>(() =>
            svcWithStub.RemoveMemberAsync(new RemoveRoleMemberCommand(
                externalActorId, f.SysAdminRole.Id, f.SysAdmin.Id, "rem-last"), CancellationToken.None));
        Assert.Equal(409, exLastAdmin.StatusCode);
        Assert.Equal("LAST_SYSADMIN_PROTECTED", exLastAdmin.Code);
    }

    private sealed class ExternalSysAdminScopeStub(Guid actorId) : IAuthorizationScopeService
    {
        public Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult(new UserAuthContext(actorId, "ext", "ExtAdmin", null, null, ["SystemAdmin"], [], []));

        public Task<EffectiveDataScope> RequirePermissionAndScopeAsync(PermissionScopeQuery query, CancellationToken ct) =>
            Task.FromResult(new EffectiveDataScope(true, true, true, new HashSet<Guid>()));

        public async Task<(UserAuthContext Context, EffectiveDataScope Scope)> RequirePermissionWithContextAsync(PermissionScopeQuery query, CancellationToken ct) =>
            (await GetCurrentUserContextAsync(query.UserId, ct), await RequirePermissionAndScopeAsync(query, ct));

        public Task<UserAuthContext> RequireAnyPermissionWithContextAsync(AnyPermissionQuery query, CancellationToken ct) =>
            GetCurrentUserContextAsync(query.UserId, ct);

        public Task EnsureCanDelegateRolesAsync(UserAuthContext actor, IReadOnlyCollection<string> targetRoleNames, CancellationToken ct) =>
            Task.CompletedTask;

        public IQueryable<T> ApplyUserScope<T>(
            IQueryable<T> query,
            Guid currentUserId,
            EffectiveDataScope scope,
            System.Linq.Expressions.Expression<Func<T, Guid>> userIdSelector,
            System.Linq.Expressions.Expression<Func<T, Guid?>> departmentIdSelector) =>
            query;

        public Task<IReadOnlyList<Guid>> FindAuthorizedUsersAsync(AuthorizedUsersQuery query, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Guid>>([]);
    }

    [Fact]
    public async Task EffectivePermissions_MergesMultiRoleScopes_FlagsDisabledModule_AndEnforcesScope()
    {
        var statuses = ModuleCatalog.All.ToDictionary(m => m.Key, _ => ModuleRuntimeStatus.Enabled, StringComparer.Ordinal);
        statuses["audit"] = ModuleRuntimeStatus.Disabled;

        using var f = await BuildFixtureAsync(statuses);

        // Give UserA two roles with different UsersRead scopes and an audit.read grant
        var role1 = new ApplicationRole { Id = Guid.CreateVersion7(), Name = "ScopeA", IsSystemProtected = false };
        var role2 = new ApplicationRole { Id = Guid.CreateVersion7(), Name = "ScopeB", IsSystemProtected = false };
        Assert.True((await f.RoleManager.CreateAsync(role1)).Succeeded);
        Assert.True((await f.RoleManager.CreateAsync(role2)).Succeeded);

        f.Db.RolePermissionGrants.AddRange(
            new RolePermissionGrant
            {
                Id = Guid.CreateVersion7(),
                RoleId = role1.Id,
                PermissionCode = OrganizationModule.UsersRead,
                ScopeType = DataScopeType.SpecificDepartments,
                IncludeSubDepartments = true,
                SpecificDepartmentIdsJson = $"[\"{f.DeptA.Id}\"]"
            },
            new RolePermissionGrant
            {
                Id = Guid.CreateVersion7(),
                RoleId = role2.Id,
                PermissionCode = OrganizationModule.UsersRead,
                ScopeType = DataScopeType.SpecificDepartments,
                IncludeSubDepartments = false,
                SpecificDepartmentIdsJson = $"[\"{f.DeptB.Id}\"]"
            },
            new RolePermissionGrant
            {
                Id = Guid.CreateVersion7(),
                RoleId = role2.Id,
                PermissionCode = AuditModule.Read,
                ScopeType = DataScopeType.Company
            });
        await f.Db.SaveChangesAsync();

        Assert.True((await f.UserManager.AddToRoleAsync(f.UserA, "ScopeA")).Succeeded);
        Assert.True((await f.UserManager.AddToRoleAsync(f.UserA, "ScopeB")).Succeeded);

        var result = await f.EffectivePermissions.InspectAsync(new EffectivePermissionsQuery(f.SysAdmin.Id, f.UserA.Id), CancellationToken.None);

        Assert.Equal(f.UserA.Id, result.User.UserId);
        Assert.False(result.User.IsSystemAdmin);
        Assert.Equal(2, result.Roles.Count);

        var usersRead = Assert.Single(result.EffectivePermissions, p => p.PermissionCode == OrganizationModule.UsersRead);
        Assert.Equal("SpecificDepartments", usersRead.FinalScopeType);
        Assert.False(usersRead.IsCompanyWide);
        Assert.False(usersRead.BlockedByDisabledModule);
        Assert.Equal(2, usersRead.Sources.Count);
        var resolvedIds = usersRead.ResolvedDepartments.Select(d => d.Id).ToHashSet();
        Assert.Contains(f.DeptA.Id, resolvedIds);
        Assert.Contains(f.DeptA1.Id, resolvedIds);
        Assert.Contains(f.DeptB.Id, resolvedIds);

        var auditRead = Assert.Single(result.EffectivePermissions, p => p.PermissionCode == AuditModule.Read);
        Assert.True(auditRead.BlockedByDisabledModule);
        Assert.Equal("Disabled", auditRead.ModuleStatus);
        Assert.True(auditRead.IsCompanyWide);

        // Out-of-scope target user returns 404 for DeptAdmin
        var exNotFound = await Assert.ThrowsAsync<ApiException>(() =>
            f.EffectivePermissions.InspectAsync(new EffectivePermissionsQuery(f.DeptAdmin.Id, f.UserB.Id), CancellationToken.None));
        Assert.Equal(404, exNotFound.StatusCode);

        // Inspecting SystemAdmin gives Company scope across all catalog permissions
        var sysResult = await f.EffectivePermissions.InspectAsync(new EffectivePermissionsQuery(f.SysAdmin.Id, f.SysAdmin.Id), CancellationToken.None);
        Assert.True(sysResult.User.IsSystemAdmin);
        Assert.Equal(PermissionCatalog.AllCodes.Count, sysResult.EffectivePermissions.Count);
        Assert.All(sysResult.EffectivePermissions, p => Assert.True(p.IsCompanyWide));
    }
}
