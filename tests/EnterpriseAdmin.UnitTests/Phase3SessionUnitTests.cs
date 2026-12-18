using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Realtime;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Auth.Services;
using EnterpriseAdmin.Api.Modules.CacheManagement.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.UnitTests;

public sealed class Phase3SessionUnitTests
{
    private sealed class MutableTimeProvider(DateTimeOffset initial) : TimeProvider
    {
        private DateTimeOffset _now = initial;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now = _now.Add(delta);
    }

    private sealed class CapturingRealtimePublisher : IRealtimePublisher
    {
        public List<(Guid UserId, string Channel, string EventName, object? Payload)> UserEvents { get; } = [];

        public Task PublishToUserAsync(Guid userId, string channel, string eventName, object? payload = null, CancellationToken ct = default)
        {
            UserEvents.Add((userId, channel, eventName, payload));
            return Task.CompletedTask;
        }

        public Task PublishToUsersAsync(IEnumerable<Guid> userIds, string channel, string eventName, object? payload = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task PublishToGroupAsync(string group, string channel, string eventName, object? payload = null, CancellationToken ct = default) => Task.CompletedTask;
        public Task PublishToAllAsync(string channel, string eventName, object? payload = null, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static async Task<(
        ServiceProvider Services,
        AppDbContext Db,
        UserSessionService Sessions,
        MutableTimeProvider Clock,
        CapturingRealtimePublisher Realtime,
        ApplicationUser SysAdmin,
        ApplicationUser DeptAdmin,
        ApplicationUser EmpA,
        ApplicationUser EmpB)> BuildFixtureAsync()
    {
        var dbName = $"Phase3_{Guid.NewGuid():N}";
        var clock = new MutableTimeProvider(new DateTimeOffset(2026, 12, 18, 14, 0, 0, TimeSpan.Zero));
        var realtime = new CapturingRealtimePublisher();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(clock);
        services.AddOptions<CacheOptions>();
        services.AddMemoryCache();
        services.AddHybridCache();
        services.AddSingleton<ICacheTelemetryTracker, CacheTelemetryTracker>();
        services.AddSingleton<IAppCache, HybridAppCache>();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddIdentityCore<ApplicationUser>()
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<AppDbContext>();

        var sp = services.BuildServiceProvider();
        var db = sp.GetRequiredService<AppDbContext>();
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = sp.GetRequiredService<RoleManager<ApplicationRole>>();
        var utcNow = clock.GetUtcNow().UtcDateTime;

        var deptA = new Department { Id = Guid.CreateVersion7(), Code = "A", Name = "研发部", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptB = new Department { Id = Guid.CreateVersion7(), Code = "B", Name = "市场部", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Departments.AddRange(deptA, deptB);

        var sysAdminRole = new ApplicationRole { Id = Guid.CreateVersion7(), Name = "SystemAdmin", IsSystemProtected = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptAdminRole = new ApplicationRole { Id = Guid.CreateVersion7(), Name = "DeptSessionAdmin", IsSystemProtected = false, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        Assert.True((await roleManager.CreateAsync(sysAdminRole)).Succeeded);
        Assert.True((await roleManager.CreateAsync(deptAdminRole)).Succeeded);

        db.RolePermissionGrants.AddRange(
            new RolePermissionGrant { Id = Guid.CreateVersion7(), RoleId = deptAdminRole.Id, PermissionCode = SystemModule.SessionsRead, ScopeType = DataScopeType.Department, IncludeSubDepartments = false },
            new RolePermissionGrant { Id = Guid.CreateVersion7(), RoleId = deptAdminRole.Id, PermissionCode = SystemModule.SessionsManage, ScopeType = DataScopeType.Department, IncludeSubDepartments = false });
        await db.SaveChangesAsync();

        var sysAdmin = new ApplicationUser { Id = Guid.CreateVersion7(), UserName = "sysadmin", DisplayName = "系统管理员", Email = "sys@local", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptAdmin = new ApplicationUser { Id = Guid.CreateVersion7(), UserName = "deptadmin", DisplayName = "部门管理员", Email = "dept@local", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var empA = new ApplicationUser { Id = Guid.CreateVersion7(), UserName = "emp.a", DisplayName = "员工A", Email = "empa@local", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var empB = new ApplicationUser { Id = Guid.CreateVersion7(), UserName = "emp.b", DisplayName = "员工B", Email = "empb@local", DepartmentId = deptB.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };

        foreach (var u in new[] { sysAdmin, deptAdmin, empA, empB })
        {
            Assert.True((await userManager.CreateAsync(u, "ValidPass1!")).Succeeded);
        }
        Assert.True((await userManager.AddToRoleAsync(sysAdmin, "SystemAdmin")).Succeeded);
        Assert.True((await userManager.AddToRoleAsync(deptAdmin, "DeptSessionAdmin")).Succeeded);

        var authScope = new AuthorizationScopeService(db);
        var audit = new AuditWriter(db, timeProvider: clock);
        var appCache = sp.GetRequiredService<IAppCache>();
        var sessionSvc = new UserSessionService(db, authScope, audit, appCache, realtime, clock);

        return (sp, db, sessionSvc, clock, realtime, sysAdmin, deptAdmin, empA, empB);
    }

    [Fact]
    public void UserAgentParser_ParsesCommonBrowsersAndOperatingSystems()
    {
        var chromeWin = UserAgentParser.Parse("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/132.0.0.0 Safari/537.36");
        Assert.Equal("Chrome 132", chromeWin.Browser);
        Assert.Equal("Windows", chromeWin.OperatingSystem);
        Assert.Equal("Chrome 132 / Windows", chromeWin.DeviceSummary);

        var edgeMac = UserAgentParser.Parse("Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0");
        Assert.Equal("Edge 131", edgeMac.Browser);
        Assert.Equal("macOS", edgeMac.OperatingSystem);

        var empty = UserAgentParser.Parse(null);
        Assert.Equal("Unknown / Unknown", empty.DeviceSummary);
    }

    [Fact]
    public async Task CreateValidateTouch_ThrottlesWritesFor60Seconds_AndExpiresProperly()
    {
        var (sp, db, sessions, clock, _, _, _, empA, _) = await BuildFixtureAsync();
        await using var _ = sp;

        var created = await sessions.CreateSessionAsync(
            empA.Id,
            "10.0.0.1",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/132.0.0.0 Safari/537.36",
            TimeSpan.FromMinutes(30),
            TimeSpan.FromHours(12),
            CancellationToken.None);

        var initialSeen = created.LastSeenAtUtc;

        // 30s later: valid, throttled (no DB update)
        clock.Advance(TimeSpan.FromSeconds(30));
        Assert.True(await sessions.ValidateAndTouchAsync(created.Id, empA.Id, "10.0.0.2", TimeSpan.FromMinutes(30), CancellationToken.None));
        var after30s = await db.UserSessions.AsNoTracking().SingleAsync(s => s.Id == created.Id);
        Assert.Equal(initialSeen, after30s.LastSeenAtUtc);
        Assert.Equal("10.0.0.1", after30s.LastSeenIp);

        // 65s total: valid, touches LastSeenAtUtc and LastSeenIp
        clock.Advance(TimeSpan.FromSeconds(35));
        Assert.True(await sessions.ValidateAndTouchAsync(created.Id, empA.Id, "10.0.0.2", TimeSpan.FromMinutes(30), CancellationToken.None));
        var after65s = await db.UserSessions.AsNoTracking().SingleAsync(s => s.Id == created.Id);
        Assert.Equal(clock.GetUtcNow().UtcDateTime, after65s.LastSeenAtUtc);
        Assert.Equal("10.0.0.2", after65s.LastSeenIp);

        // Wrong user ID rejected
        Assert.False(await sessions.ValidateAndTouchAsync(created.Id, Guid.CreateVersion7(), "10.0.0.2", TimeSpan.FromMinutes(30), CancellationToken.None));

        // After idle timeout passes -> rejected
        clock.Advance(TimeSpan.FromMinutes(31));
        Assert.False(await sessions.ValidateAndTouchAsync(created.Id, empA.Id, "10.0.0.2", TimeSpan.FromMinutes(30), CancellationToken.None));
    }

    [Fact]
    public async Task AdminRevoke_InvalidatesCacheImmediately_PublishesRealtime_AndEnforcesGuardrails()
    {
        var (sp, _, sessions, _, realtime, sysAdmin, deptAdmin, empA, empB) = await BuildFixtureAsync();
        await using var _ = sp;

        var adminSession = await sessions.CreateSessionAsync(sysAdmin.Id, "10.0.0.1", "Chrome/132", TimeSpan.FromMinutes(30), TimeSpan.FromHours(12), CancellationToken.None);
        var empASession = await sessions.CreateSessionAsync(empA.Id, "10.0.0.2", "Chrome/132", TimeSpan.FromMinutes(30), TimeSpan.FromHours(12), CancellationToken.None);
        var empBSession = await sessions.CreateSessionAsync(empB.Id, "10.0.0.3", "Chrome/132", TimeSpan.FromMinutes(30), TimeSpan.FromHours(12), CancellationToken.None);

        // Cannot revoke own current session
        var selfErr = await Assert.ThrowsAsync<ApiException>(() =>
            sessions.AdminRevokeSessionAsync(sysAdmin.Id, adminSession.Id, adminSession.Id, "t-self", CancellationToken.None));
        Assert.Equal(StatusCodes.Status400BadRequest, selfErr.StatusCode);
        Assert.Equal("CANNOT_REVOKE_CURRENT_SESSION", selfErr.Code);

        // Non-SystemAdmin cannot kick SystemAdmin
        var sysErr = await Assert.ThrowsAsync<ApiException>(() =>
            sessions.AdminRevokeSessionAsync(deptAdmin.Id, adminSession.Id, null, "t-sys", CancellationToken.None));
        Assert.Equal(StatusCodes.Status403Forbidden, sysErr.StatusCode);
        Assert.Equal("SYSTEM_ADMIN_PROTECTED", sysErr.Code);

        // Out-of-scope session returns 404
        var scopeErr = await Assert.ThrowsAsync<ApiException>(() =>
            sessions.AdminRevokeSessionAsync(deptAdmin.Id, empBSession.Id, null, "t-scope", CancellationToken.None));
        Assert.Equal(StatusCodes.Status404NotFound, scopeErr.StatusCode);

        // Valid kick immediately invalidates cached session and emits SignalR event
        Assert.True(await sessions.ValidateAndTouchAsync(empASession.Id, empA.Id, "10.0.0.2", TimeSpan.FromMinutes(30), CancellationToken.None));
        await sessions.AdminRevokeSessionAsync(deptAdmin.Id, empASession.Id, null, "t-ok", CancellationToken.None);
        Assert.False(await sessions.ValidateAndTouchAsync(empASession.Id, empA.Id, "10.0.0.2", TimeSpan.FromMinutes(30), CancellationToken.None));
        Assert.Contains(realtime.UserEvents, e => e.UserId == empA.Id && e.Channel == RealtimeChannels.Sessions && e.EventName == "revoked");
    }

    [Fact]
    public async Task SelfRevokeOthers_RevokesOtherDevicesOnly_AndKeepsCurrentSessionActive()
    {
        var (sp, _, sessions, _, _, _, _, empA, _) = await BuildFixtureAsync();
        await using var _ = sp;

        var current = await sessions.CreateSessionAsync(empA.Id, "10.0.0.1", "Chrome/132", TimeSpan.FromMinutes(30), TimeSpan.FromHours(12), CancellationToken.None);
        var other1 = await sessions.CreateSessionAsync(empA.Id, "10.0.0.2", "Firefox/130", TimeSpan.FromMinutes(30), TimeSpan.FromHours(12), CancellationToken.None);
        var other2 = await sessions.CreateSessionAsync(empA.Id, "10.0.0.3", "Safari", TimeSpan.FromMinutes(30), TimeSpan.FromHours(12), CancellationToken.None);

        var result = await sessions.RevokeMyOtherSessionsAsync(empA.Id, current.Id, "t-others", CancellationToken.None);
        Assert.Equal(2, result.RevokedCount);
        Assert.True(await sessions.ValidateAndTouchAsync(current.Id, empA.Id, "10.0.0.1", TimeSpan.FromMinutes(30), CancellationToken.None));
        Assert.False(await sessions.ValidateAndTouchAsync(other1.Id, empA.Id, "10.0.0.2", TimeSpan.FromMinutes(30), CancellationToken.None));
        Assert.False(await sessions.ValidateAndTouchAsync(other2.Id, empA.Id, "10.0.0.3", TimeSpan.FromMinutes(30), CancellationToken.None));
    }
}
