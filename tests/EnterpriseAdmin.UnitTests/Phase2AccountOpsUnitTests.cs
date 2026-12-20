using System.Security.Claims;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Middleware;
using EnterpriseAdmin.Api.Common.Realtime;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Auth.Entities;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Persistence;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.UnitTests;

public sealed class Phase2AccountOpsUnitTests
{
    private sealed class CapturingRealtimePublisher : IRealtimePublisher
    {
        public List<(Guid UserId, string Channel, string EventName, object? Payload)> UserEvents { get; } = [];

        public Task PublishToUserAsync(Guid userId, string channel, string eventName, object? payload = null, CancellationToken ct = default)
        {
            UserEvents.Add((userId, channel, eventName, payload));
            return Task.CompletedTask;
        }

        public Task PublishToUsersAsync(IEnumerable<Guid> userIds, string channel, string eventName, object? payload = null, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task PublishToGroupAsync(string group, string channel, string eventName, object? payload = null, CancellationToken ct = default) =>
            Task.CompletedTask;

        public Task PublishToAllAsync(string channel, string eventName, object? payload = null, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    private sealed class CapturingUserSessionCacheInvalidator : IUserSessionCacheInvalidator
    {
        public List<Guid> InvalidatedUserIds { get; } = [];

        public Task InvalidateUserAsync(Guid userId, CancellationToken ct)
        {
            InvalidatedUserIds.Add(userId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StubAuthScope(UserAuthContext context) : IAuthorizationScopeService
    {
        public Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult(context);

        public Task<EffectiveDataScope> RequirePermissionAndScopeAsync(PermissionScopeQuery query, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<(UserAuthContext Context, EffectiveDataScope Scope)> RequirePermissionWithContextAsync(PermissionScopeQuery query, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<UserAuthContext> RequireAnyPermissionWithContextAsync(AnyPermissionQuery query, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task EnsureCanDelegateRolesAsync(UserAuthContext actor, IReadOnlyCollection<string> targetRoleNames, CancellationToken ct) =>
            throw new NotSupportedException();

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

    private static async Task<(
        ServiceProvider Services,
        AppDbContext Db,
        UserManager<ApplicationUser> UserManager,
        UserRoleAssignmentService RoleAssignments,
        UserLifecycleService Lifecycle,
        UserCredentialService Credentials,
        CapturingRealtimePublisher Realtime,
        CapturingUserSessionCacheInvalidator SessionCache,
        Department DeptA,
        Department DeptB,
        ApplicationUser SysAdmin,
        ApplicationUser DeptAdmin,
        ApplicationUser TargetUser)> BuildFixtureAsync(DateTimeOffset? now = null)
    {
        var dbName = $"Phase2_{Guid.NewGuid()}";
        var clock = new FakeTimeProvider(now ?? new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        var realtime = new CapturingRealtimePublisher();
        var sessionCache = new CapturingUserSessionCacheInvalidator();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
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
        var deptB = new Department { Id = Guid.CreateVersion7(), Code = "B", Name = "市场部", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Departments.AddRange(deptA, deptB);

        var sysAdminRole = new ApplicationRole { Id = Guid.CreateVersion7(), Name = "SystemAdmin", IsSystemProtected = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptAdminRole = new ApplicationRole { Id = Guid.CreateVersion7(), Name = "DeptAdmin", IsSystemProtected = false, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        Assert.True((await roleManager.CreateAsync(sysAdminRole)).Succeeded);
        Assert.True((await roleManager.CreateAsync(deptAdminRole)).Succeeded);

        db.RolePermissionGrants.Add(new RolePermissionGrant
        {
            Id = Guid.CreateVersion7(),
            RoleId = deptAdminRole.Id,
            PermissionCode = OrganizationModule.UsersManage,
            ScopeType = DataScopeType.Department,
            IncludeSubDepartments = false
        });
        await db.SaveChangesAsync();

        var sysAdmin = new ApplicationUser { Id = Guid.CreateVersion7(), UserName = "sysadmin", DisplayName = "系统管理员", Email = "sys@example.local", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptAdmin = new ApplicationUser { Id = Guid.CreateVersion7(), UserName = "deptadmin", DisplayName = "部门管理员", Email = "dept@example.local", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var target = new ApplicationUser { Id = Guid.CreateVersion7(), UserName = "emp.a", DisplayName = "员工A", Email = "empa@example.local", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };

        Assert.True((await userManager.CreateAsync(sysAdmin, "InitPass123")).Succeeded);
        Assert.True((await userManager.CreateAsync(deptAdmin, "InitPass123")).Succeeded);
        Assert.True((await userManager.CreateAsync(target, "InitPass123")).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(sysAdmin, "SystemAdmin")).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(deptAdmin, "DeptAdmin")).Succeeded);

        var authScope = new AuthorizationScopeService(db);
        var auditWriter = new AuditWriter(db, timeProvider: clock);
        var identityRoles = new EfIdentityRoleReader(db);
        var lifecycle = new UserLifecycleService(db, userManager, authScope, identityRoles, auditWriter, clock);
        var roleAssignments = new UserRoleAssignmentService(db, userManager, authScope, identityRoles, auditWriter, clock);
        var credentials = new UserCredentialService(db, userManager, authScope, auditWriter, sessionCache, clock, realtime);
        return (sp, db, userManager, roleAssignments, lifecycle, credentials, realtime, sessionCache, deptA, deptB, sysAdmin, deptAdmin, target);
    }

    [Fact]
    public async Task RoleAssignment_UpdatesIdentityAuditAndSecurityStamp_AndRejectsSelfAssignment()
    {
        var (sp, db, userManager, roleAssignments, _, _, _, _, deptA, deptB, sysAdmin, deptAdmin, target) = await BuildFixtureAsync();
        await using var _ = sp;
        var originalStamp = target.SecurityStamp;

        var assigned = await roleAssignments.AssignRolesAsync(
            new AssignUserRolesCommand(
                sysAdmin.Id,
                target.Id,
                new AssignUserRolesRequest(Roles: ["DeptAdmin"]),
                "trace-assign-role"),
            CancellationToken.None);

        Assert.Contains("DeptAdmin", assigned.Roles, StringComparer.OrdinalIgnoreCase);
        Assert.NotEqual(originalStamp, target.SecurityStamp);
        var audit = await db.AuditEvents.SingleAsync(
            item => item.Action == "users.assign_roles" && item.ResourceId == target.Id.ToString());
        Assert.Contains("DeptAdmin", audit.MetadataJson ?? string.Empty, StringComparison.Ordinal);

        var selfError = await Assert.ThrowsAsync<ApiException>(() =>
            roleAssignments.AssignRolesAsync(
                new AssignUserRolesCommand(
                    sysAdmin.Id,
                    sysAdmin.Id,
                    new AssignUserRolesRequest(Roles: ["DeptAdmin"]),
                    "trace-self-role"),
                CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, selfError.StatusCode);
        Assert.Equal("SELF_ROLE_ASSIGNMENT_FORBIDDEN", selfError.Code);

        var protectedRoleError = await Assert.ThrowsAsync<ApiException>(() =>
            roleAssignments.AssignRolesAsync(
                new AssignUserRolesCommand(
                    deptAdmin.Id,
                    target.Id,
                    new AssignUserRolesRequest(Roles: ["SystemAdmin"]),
                    "trace-protected-role"),
                CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, protectedRoleError.StatusCode);
        Assert.Equal("ROLE_DELEGATION_FORBIDDEN", protectedRoleError.Code);

        var outsideUser = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = "emp.outside",
            DisplayName = "外部门用户",
            Email = "outside@example.local",
            DepartmentId = deptB.Id,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        Assert.True((await userManager.CreateAsync(outsideUser, "InitPass123")).Succeeded);
        var scopeError = await Assert.ThrowsAsync<ApiException>(() =>
            roleAssignments.AssignRolesAsync(
                new AssignUserRolesCommand(
                    deptAdmin.Id,
                    outsideUser.Id,
                    new AssignUserRolesRequest(Roles: ["DeptAdmin"]),
                    "trace-out-of-scope"),
                CancellationToken.None));
        Assert.Equal(StatusCodes.Status404NotFound, scopeError.StatusCode);
        Assert.Equal("USER_NOT_FOUND", scopeError.Code);
    }

    [Fact]
    public async Task CreateAsync_DefaultsMustChangePasswordToTrue_AndRespectsExplicitFalse()
    {
        var (sp, _, _, _, lifecycle, _, _, _, deptA, _, sysAdmin, _, _) = await BuildFixtureAsync();
        await using var _ = sp;

        var defaultCreated = await lifecycle.CreateAsync(
            new CreateUserCommand(sysAdmin.Id,
                new CreateUserRequest("new.default", "默认用户", "new.default@example.local", "ValidPass1", deptA.Id),
                "trace-1"),
            CancellationToken.None);
        Assert.True(defaultCreated.MustChangePassword);
        Assert.Null(defaultCreated.PasswordChangedAtUtc);

        var optOutCreated = await lifecycle.CreateAsync(
            new CreateUserCommand(sysAdmin.Id,
                new CreateUserRequest("new.optout", "免改密用户", "new.optout@example.local", "ValidPass1", deptA.Id, MustChangePassword: false),
                "trace-2"),
            CancellationToken.None);
        Assert.False(optOutCreated.MustChangePassword);
        Assert.NotNull(optOutCreated.PasswordChangedAtUtc);
    }

    [Fact]
    public async Task ResetPasswordAsync_ResetsHash_RotatesStamp_Unlocks_RevokesSessions_AuditsWithoutSecret_AndPublishesRealtime()
    {
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        var (sp, db, userManager, _, _, credentials, realtime, sessionCache, _, _, sysAdmin, _, target) = await BuildFixtureAsync(now);
        await using var _ = sp;

        target.LockoutEnd = now.AddMinutes(15);
        target.AccessFailedCount = 5;
        var originalStamp = target.SecurityStamp;
        var activeSession = new UserSession
        {
            Id = Guid.CreateVersion7(),
            UserId = target.Id,
            DeviceSummary = "Chrome / Windows",
            CreatedAtUtc = now.UtcDateTime.AddHours(-1),
            LastSeenAtUtc = now.UtcDateTime.AddMinutes(-2),
            ExpiresAtUtc = now.UtcDateTime.AddMinutes(30),
            AbsoluteExpiresAtUtc = now.UtcDateTime.AddHours(11)
        };
        db.UserSessions.Add(activeSession);
        await db.SaveChangesAsync();

        await credentials.ResetPasswordAsync(
            new ResetUserPasswordCommand(sysAdmin.Id, target.Id,
                new ResetPasswordRequest("NewStrong9", RequirePasswordChange: true, UnlockAccount: true), "trace-reset"),
            CancellationToken.None);

        var refreshed = await userManager.FindByIdAsync(target.Id.ToString());
        Assert.NotNull(refreshed);
        Assert.True(await userManager.CheckPasswordAsync(refreshed, "NewStrong9"));
        Assert.True(refreshed.MustChangePassword);
        Assert.Null(refreshed.LockoutEnd);
        Assert.Equal(0, refreshed.AccessFailedCount);
        Assert.NotEqual(originalStamp, refreshed.SecurityStamp);

        var revokedSession = await db.UserSessions.SingleAsync(s => s.Id == activeSession.Id);
        Assert.Equal(now.UtcDateTime, revokedSession.RevokedAtUtc);
        Assert.Equal(sysAdmin.Id, revokedSession.RevokedByUserId);
        Assert.Equal("PasswordReset", revokedSession.RevokeReason);

        var audit = await db.AuditEvents.SingleAsync(a => a.Action == "users.reset_password" && a.ResourceId == target.Id.ToString());
        Assert.DoesNotContain("NewStrong9", audit.MetadataJson ?? string.Empty);
        Assert.Contains("requirePasswordChange", audit.MetadataJson ?? string.Empty);
        Assert.Contains("unlocked", audit.MetadataJson ?? string.Empty);

        var evt = Assert.Single(realtime.UserEvents);
        Assert.Equal(target.Id, evt.UserId);
        Assert.Equal(RealtimeChannels.Sessions, evt.Channel);
        Assert.Equal("revoked", evt.EventName);
        Assert.Equal([target.Id], sessionCache.InvalidatedUserIds);
    }

    [Fact]
    public async Task ResetPasswordAsync_EnforcesSelfScopePrivilegeAndPolicyGuardrails()
    {
        var (sp, _, userManager, _, _, credentials, _, _, _, deptB, sysAdmin, deptAdmin, target) = await BuildFixtureAsync();
        await using var _ = sp;

        var outsideUser = new ApplicationUser
        {
            Id = Guid.CreateVersion7(),
            UserName = "emp.b",
            DisplayName = "员工B",
            Email = "empb@example.local",
            DepartmentId = deptB.Id,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        };
        Assert.True((await userManager.CreateAsync(outsideUser, "InitPass123")).Succeeded);

        // Self reset rejected
        var selfEx = await Assert.ThrowsAsync<ApiException>(() =>
            credentials.ResetPasswordAsync(new ResetUserPasswordCommand(sysAdmin.Id, sysAdmin.Id, new ResetPasswordRequest("NewPass123"), "t1"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status400BadRequest, selfEx.StatusCode);
        Assert.Equal("SELF_PASSWORD_RESET_NOT_ALLOWED", selfEx.Code);

        // Non-SystemAdmin cannot reset SystemAdmin
        var sysEx = await Assert.ThrowsAsync<ApiException>(() =>
            credentials.ResetPasswordAsync(new ResetUserPasswordCommand(deptAdmin.Id, sysAdmin.Id, new ResetPasswordRequest("NewPass123"), "t2"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, sysEx.StatusCode);
        Assert.Equal("SYSTEM_ADMIN_PROTECTED", sysEx.Code);

        // Out-of-scope target returns 404
        var scopeEx = await Assert.ThrowsAsync<ApiException>(() =>
            credentials.ResetPasswordAsync(new ResetUserPasswordCommand(deptAdmin.Id, outsideUser.Id, new ResetPasswordRequest("NewPass123"), "t3"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status404NotFound, scopeEx.StatusCode);
        Assert.Equal("USER_NOT_FOUND", scopeEx.Code);

        // Weak password rejected
        var policyEx = await Assert.ThrowsAsync<ApiException>(() =>
            credentials.ResetPasswordAsync(new ResetUserPasswordCommand(sysAdmin.Id, target.Id, new ResetPasswordRequest("weak"), "t4"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status400BadRequest, policyEx.StatusCode);
        Assert.Equal("PASSWORD_POLICY_VIOLATION", policyEx.Code);
    }

    [Fact]
    public async Task UnlockAsync_ClearsLockoutIdempotently_AndEnforcesGuardrails()
    {
        var now = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        var (sp, db, userManager, _, _, credentials, _, _, _, _, sysAdmin, deptAdmin, target) = await BuildFixtureAsync(now);
        await using var _ = sp;

        target.LockoutEnd = now.AddMinutes(15);
        target.AccessFailedCount = 5;
        await db.SaveChangesAsync();

        await credentials.UnlockAsync(new UnlockUserCommand(sysAdmin.Id, target.Id, "trace-unlock-1"), CancellationToken.None);
        var unlocked = await userManager.FindByIdAsync(target.Id.ToString());
        Assert.Null(unlocked!.LockoutEnd);
        Assert.Equal(0, unlocked.AccessFailedCount);

        // Idempotent second call
        await credentials.UnlockAsync(new UnlockUserCommand(sysAdmin.Id, target.Id, "trace-unlock-2"), CancellationToken.None);
        Assert.Equal(2, await db.AuditEvents.CountAsync(a => a.Action == "users.unlock" && a.ResourceId == target.Id.ToString()));

        // Non-SystemAdmin cannot unlock SystemAdmin
        var sysEx = await Assert.ThrowsAsync<ApiException>(() =>
            credentials.UnlockAsync(new UnlockUserCommand(deptAdmin.Id, sysAdmin.Id, "trace-unlock-3"), CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, sysEx.StatusCode);
    }

    [Theory]
    [InlineData("/api/v1/auth/me", true)]
    [InlineData("/api/v1/auth/csrf", true)]
    [InlineData("/api/v1/auth/change-password", true)]
    [InlineData("/api/v1/auth/logout", true)]
    [InlineData("/api/v1/settings/public", true)]
    [InlineData("/api/v1/settings/brand-logo", true)]
    [InlineData("/api/v1/setup/status", true)]
    [InlineData("/api/v1/users", false)]
    [InlineData("/api/v1/roles", false)]
    [InlineData("/api/v1/audit-events", false)]
    public async Task MustChangePasswordMiddleware_BlocksOnlyNonExemptApiPaths(string path, bool shouldPassThrough)
    {
        var userId = Guid.CreateVersion7();
        var nextCalled = false;
        var middleware = new MustChangePasswordMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Path = path;
        httpContext.Response.Body = new MemoryStream();
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId.ToString())],
            authenticationType: "TestCookie"));

        var authScope = new StubAuthScope(new UserAuthContext(
            userId, "emp.a", "员工A", null, null, [], [], [], MustChangePassword: true));

        await middleware.InvokeAsync(httpContext, authScope);

        Assert.Equal(shouldPassThrough, nextCalled);
        if (!shouldPassThrough)
        {
            Assert.Equal(StatusCodes.Status403Forbidden, httpContext.Response.StatusCode);
            httpContext.Response.Body.Position = 0;
            var doc = await JsonDocument.ParseAsync(httpContext.Response.Body);
            Assert.Equal("PASSWORD_CHANGE_REQUIRED", doc.RootElement.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task MustChangePasswordMiddleware_AllowsApiRequests_WhenFlagIsFalse()
    {
        var userId = Guid.CreateVersion7();
        var nextCalled = false;
        var middleware = new MustChangePasswordMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });

        var httpContext = new DefaultHttpContext();
        httpContext.Request.Path = "/api/v1/users";
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, userId.ToString())],
            authenticationType: "TestCookie"));

        var authScope = new StubAuthScope(new UserAuthContext(
            userId, "emp.a", "员工A", null, null, [], [], [], MustChangePassword: false));

        await middleware.InvokeAsync(httpContext, authScope);
        Assert.True(nextCalled);
    }
}
