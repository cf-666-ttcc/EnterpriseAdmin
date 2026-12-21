using System.Net;
using System.Security.Claims;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Middleware;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Persistence;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Auth.Entities;
using EnterpriseAdmin.Api.Modules.Auth.Persistence;
using EnterpriseAdmin.Api.Modules.Auth.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Persistence;
using EnterpriseAdmin.Api.Modules.Monitoring.Entities;
using EnterpriseAdmin.Api.Modules.Monitoring.Persistence;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System;
using EnterpriseAdmin.Api.Modules.System.Application;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using EnterpriseAdmin.Api.Modules.System.Entities;
using EnterpriseAdmin.Api.Modules.System.Persistence;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.UnitTests;

public sealed class Phase6OpsControlUnitTests
{
    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class StaticPolicyProvider(SecurityPolicySnapshot snapshot) : ISecurityPolicyProvider
    {
        public SecurityPolicySnapshot Snapshot { get; set; } = snapshot;
        public Task<SecurityPolicySnapshot> GetSnapshotAsync(CancellationToken ct = default) => Task.FromResult(Snapshot);
        public ValueTask InvalidateAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
    }

    private sealed class AllowAllAuthScope : IAuthorizationScopeService
    {
        public Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult(new UserAuthContext(userId, "admin", "Admin", null, null, ["SystemAdmin"], [], []));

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
            System.Linq.Expressions.Expression<Func<T, Guid?>> departmentIdSelector) => query;

        public Task<IReadOnlyList<Guid>> FindAuthorizedUsersAsync(AuthorizedUsersQuery query, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Guid>>([]);
    }

    private static SystemSettingValidator BuildSystemValidator()
    {
        var services = new ServiceCollection();
        SystemModule.RegisterServices(services);
        using var sp = services.BuildServiceProvider();
        return sp.GetRequiredService<SystemSettingValidator>();
    }

    [Fact]
    public async Task MaintenanceModeMiddleware_EnforcesAllowMatrix()
    {
        var policy = SecurityPolicySnapshot.Default with
        {
            MaintenanceModeEnabled = true,
            MaintenanceMessage = "维护升级至 04:00",
            MaintenanceAllowIps = "10.0.0.0/24,192.168.1.50"
        };
        var provider = new StaticPolicyProvider(policy);
        var services = new ServiceCollection()
            .AddSingleton<ISecurityPolicyProvider>(provider)
            .BuildServiceProvider();

        async Task<(int Status, bool NextCalled, string Body, string? RetryAfter)> RunAsync(
            string path,
            string? ip = "203.0.113.5",
            bool isSysAdmin = false)
        {
            var nextCalled = false;
            var mw = new MaintenanceModeMiddleware(_ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            });

            var ctx = new DefaultHttpContext
            {
                RequestServices = services
            };
            ctx.Request.Path = path;
            ctx.Response.Body = new MemoryStream();
            if (ip is not null)
            {
                ctx.Connection.RemoteIpAddress = IPAddress.Parse(ip);
            }
            if (isSysAdmin)
            {
                ctx.User = new ClaimsPrincipal(new ClaimsIdentity(
                    [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()), new Claim(ClaimTypes.Role, "SystemAdmin")],
                    "TestAuth"));
            }

            await mw.InvokeAsync(ctx);
            ctx.Response.Body.Position = 0;
            var body = await new StreamReader(ctx.Response.Body).ReadToEndAsync();
            var retryAfter = ctx.Response.Headers.RetryAfter.ToString();
            return (ctx.Response.StatusCode, nextCalled, body, string.IsNullOrEmpty(retryAfter) ? null : retryAfter);
        }

        // Regular user on business API -> 503 SERVICE_IN_MAINTENANCE
        var blocked = await RunAsync("/api/v1/users");
        Assert.Equal(503, blocked.Status);
        Assert.False(blocked.NextCalled);
        Assert.Equal("300", blocked.RetryAfter);
        using (var doc = JsonDocument.Parse(blocked.Body))
        {
            Assert.Equal("SERVICE_IN_MAINTENANCE", doc.RootElement.GetProperty("code").GetString());
            Assert.Equal("维护升级至 04:00", doc.RootElement.GetProperty("detail").GetString());
        }

        // Exempt paths allowed
        Assert.True((await RunAsync("/api/v1/auth/login")).NextCalled);
        Assert.True((await RunAsync("/api/v1/settings/public")).NextCalled);
        Assert.True((await RunAsync("/api/v1/setup/status")).NextCalled);

        // SystemAdmin allowed
        Assert.True((await RunAsync("/api/v1/users", isSysAdmin: true)).NextCalled);

        // Allowlisted CIDR / IP allowed
        Assert.True((await RunAsync("/api/v1/users", ip: "10.0.0.42")).NextCalled);
        Assert.True((await RunAsync("/api/v1/users", ip: "192.168.1.50")).NextCalled);

        // Non-API path allowed
        Assert.True((await RunAsync("/health/live")).NextCalled);
    }

    [Fact]
    public void DynamicPasswordValidator_AppliesPolicyDynamically()
    {
        var defaultRes = DynamicPasswordValidator.Evaluate("Admin123", SecurityPolicySnapshot.Default);
        Assert.True(defaultRes.Succeeded);

        var strictPolicy = SecurityPolicySnapshot.Default with
        {
            PasswordMinLength = 12,
            PasswordRequireNonAlphanumeric = true
        };

        var tooShortNoSpecial = DynamicPasswordValidator.Evaluate("Admin123", strictPolicy);
        Assert.False(tooShortNoSpecial.Succeeded);
        Assert.Contains(tooShortNoSpecial.Errors, e => e.Code == "PasswordTooShort");
        Assert.Contains(tooShortNoSpecial.Errors, e => e.Code == "PasswordRequiresNonAlphanumeric");

        var strictOk = DynamicPasswordValidator.Evaluate("Admin@123456", strictPolicy);
        Assert.True(strictOk.Succeeded);
    }

    [Fact]
    public async Task IpAllowlist_CidrMatching_BypassSwitch_AndSelfLockoutPrevention()
    {
        Assert.True(ClientNetworkHelper.TryNormalizeIpAllowlist("10.0.0.0/24, ::1, 192.168.1.10", 10, out var normalized));
        Assert.Equal("10.0.0.0/24,::1,192.168.1.10", normalized);
        Assert.False(ClientNetworkHelper.TryNormalizeIpAllowlist("not-an-ip", 10, out _));
        Assert.False(ClientNetworkHelper.TryNormalizeIpAllowlist("10.0.0.1/33", 10, out _));
        Assert.True(ClientNetworkHelper.IsIpAllowed("10.0.0.99", normalized));
        Assert.True(ClientNetworkHelper.IsIpAllowed("::ffff:10.0.0.99", normalized));
        Assert.False(ClientNetworkHelper.IsIpAllowed("10.0.1.1", normalized));

        // Middleware blocks non-matching IP unless Security:BypassIpAllowlist=true
        var provider = new StaticPolicyProvider(SecurityPolicySnapshot.Default with { AdminIpAllowlist = "10.0.0.0/24" });
        var sp = new ServiceCollection().AddSingleton<ISecurityPolicyProvider>(provider).BuildServiceProvider();

        var normalConfig = new ConfigurationBuilder().Build();
        var nextBlocked = false;
        var mw = new IpAllowlistMiddleware(_ => { nextBlocked = true; return Task.CompletedTask; }, normalConfig);
        var ctx = new DefaultHttpContext { RequestServices = sp };
        ctx.Request.Path = "/api/v1/users";
        ctx.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.10");
        ctx.Response.Body = new MemoryStream();
        await mw.InvokeAsync(ctx);
        Assert.False(nextBlocked);
        Assert.Equal(403, ctx.Response.StatusCode);

        // Escape hatch bypasses allowlist
        var bypassConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Security:BypassIpAllowlist"] = "true" })
            .Build();
        var nextBypassed = false;
        var mwBypass = new IpAllowlistMiddleware(_ => { nextBypassed = true; return Task.CompletedTask; }, bypassConfig);
        var ctxBypass = new DefaultHttpContext { RequestServices = sp };
        ctxBypass.Request.Path = "/api/v1/users";
        ctxBypass.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.10");
        await mwBypass.InvokeAsync(ctxBypass);
        Assert.True(nextBypassed);

        // Self-lockout protection in SystemSettingsService.PatchGroupAsync
        var dbOpts = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"SelfLock_{Guid.NewGuid()}").Options;
        await using var db = new AppDbContext(dbOpts);
        var validator = BuildSystemValidator();
        var httpContext = new DefaultHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.55");
        var httpAccessor = new HttpContextAccessor { HttpContext = httpContext };
        var settingsService = new SystemSettingsService(
            db,
            new AllowAllAuthScope(),
            new AuditWriter(db),
            validator,
            new SystemSettingsHistoryQueries(new EfSystemSettingRevisionHistoryReader(db)),
            new SystemSettingsGroupQueries(validator, new EfSystemSettingsGroupReader(db)),
            httpContextAccessor: httpAccessor);

        var exLockout = await Assert.ThrowsAsync<ApiException>(() =>
            settingsService.PatchGroupAsync(new PatchSettingGroupCommand(
                Guid.NewGuid(),
                SystemSettingValidator.GroupSecurity,
                new PatchSettingGroupRequest(0, "Restrict IPs", new Dictionary<string, string?>
                {
                    [SystemSettingValidator.AdminIpAllowlist] = "10.0.0.0/24"
                }),
                "trace-lockout"), CancellationToken.None));
        Assert.Equal(400, exLockout.StatusCode);
        Assert.Equal("SECURITY_POLICY_SELF_LOCKOUT", exLockout.Code);

        // Including current IP succeeds
        var savedGroup = await settingsService.PatchGroupAsync(
            new PatchSettingGroupCommand(
            Guid.NewGuid(),
            SystemSettingValidator.GroupSecurity,
            new PatchSettingGroupRequest(0, "Allow own CIDR", new Dictionary<string, string?>
            {
                [SystemSettingValidator.AdminIpAllowlist] = "10.0.0.0/24,203.0.113.0/24"
            }),
            "trace-ok"),
            CancellationToken.None);
        Assert.Equal(1, savedGroup.VersionNumber);
    }

    [Fact]
    public async Task DataRetention_EnforcesSafetyFloor_DryRunPreview_AndBatchCleanup()
    {
        var validator = BuildSystemValidator();

        // Safety floor: AuditRetentionDays < 30 and LoginLogRetentionDays < 30 rejected
        Assert.Throws<ApiException>(() => validator.Validate(SystemSettingValidator.AuditRetentionDays, "29"));
        Assert.Throws<ApiException>(() => validator.Validate(SystemSettingValidator.LoginLogRetentionDays, "15"));
        Assert.Equal("30", validator.Validate(SystemSettingValidator.AuditRetentionDays, "30"));

        var now = new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var utcNow = now.UtcDateTime;

        var dbOpts = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"Retention_{Guid.NewGuid()}").Options;
        await using var db = new AppDbContext(dbOpts);

        // Seed old & recent rows across all 12 retained tables
        db.AuditEvents.AddRange(
            new AuditEvent { Id = Guid.CreateVersion7(), ActorName = "a", Action = "old", ResourceType = "R", Outcome = "Success", TraceId = "t", CreatedAtUtc = utcNow.AddDays(-200) },
            new AuditEvent { Id = Guid.CreateVersion7(), ActorName = "a", Action = "recent", ResourceType = "R", Outcome = "Success", TraceId = "t", CreatedAtUtc = utcNow.AddDays(-10) });

        db.LoginLogs.AddRange(
            new LoginLog { Id = Guid.CreateVersion7(), UserName = "u", EventType = LoginEventTypes.LoginSuccess, TraceId = "t", CreatedAtUtc = utcNow.AddDays(-200) },
            new LoginLog { Id = Guid.CreateVersion7(), UserName = "u", EventType = LoginEventTypes.LoginSuccess, TraceId = "t", CreatedAtUtc = utcNow.AddDays(-5) });

        var userId = Guid.CreateVersion7();
        db.UserSessions.AddRange(
            new UserSession { Id = Guid.CreateVersion7(), UserId = userId, DeviceSummary = "Chrome", CreatedAtUtc = utcNow.AddDays(-50), LastSeenAtUtc = utcNow.AddDays(-50), ExpiresAtUtc = utcNow.AddDays(-49), AbsoluteExpiresAtUtc = utcNow.AddDays(-49), RevokedAtUtc = utcNow.AddDays(-45) },
            new UserSession { Id = Guid.CreateVersion7(), UserId = userId, DeviceSummary = "Chrome", CreatedAtUtc = utcNow.AddHours(-1), LastSeenAtUtc = utcNow, ExpiresAtUtc = utcNow.AddHours(1), AbsoluteExpiresAtUtc = utcNow.AddHours(12) });

        db.Notifications.AddRange(
            new Notification { Id = Guid.CreateVersion7(), RecipientId = userId, Title = "old-read", IsRead = true, CreatedAtUtc = utcNow.AddDays(-120), ReadAtUtc = utcNow.AddDays(-100) },
            new Notification { Id = Guid.CreateVersion7(), RecipientId = userId, Title = "old-unread", IsRead = false, CreatedAtUtc = utcNow.AddDays(-200) });

        db.JobExecutions.AddRange(
            new JobExecution { Id = Guid.CreateVersion7(), JobId = Guid.CreateVersion7(), Status = "Succeeded", StartedAtUtc = utcNow.AddDays(-100), FinishedAtUtc = utcNow.AddDays(-100) },
            new JobExecution { Id = Guid.CreateVersion7(), JobId = Guid.CreateVersion7(), Status = "Running", StartedAtUtc = utcNow.AddDays(-100) });

        db.AlertIncidents.AddRange(
            new AlertIncident { Id = Guid.CreateVersion7(), RuleId = Guid.CreateVersion7(), RuleKey = "r", RuleName = "r", Scope = "s", MetricKey = "m", Unit = "u", DataSource = "d", Status = AlertIncidentStatus.Resolved, TriggeredAtUtc = utcNow.AddDays(-50), ResolvedAtUtc = utcNow.AddDays(-40), LastSampleAtUtc = utcNow.AddDays(-40), LastObservedAtUtc = utcNow.AddDays(-40), CreatedAtUtc = utcNow.AddDays(-50), UpdatedAtUtc = utcNow.AddDays(-40) },
            new AlertIncident { Id = Guid.CreateVersion7(), RuleId = Guid.CreateVersion7(), RuleKey = "r", RuleName = "r", Scope = "s", MetricKey = "m", Unit = "u", DataSource = "d", Status = AlertIncidentStatus.Active, TriggeredAtUtc = utcNow.AddDays(-50), LastSampleAtUtc = utcNow, LastObservedAtUtc = utcNow, CreatedAtUtc = utcNow.AddDays(-50), UpdatedAtUtc = utcNow });

        db.ExceptionLogs.AddRange(
            new ExceptionLog { Id = Guid.CreateVersion7(), TraceId = "t", Source = ExceptionLogSources.Http, Severity = "Error", ExceptionType = "System.Exception", Message = "old", CreatedAtUtc = utcNow.AddDays(-120) },
            new ExceptionLog { Id = Guid.CreateVersion7(), TraceId = "t", Source = ExceptionLogSources.Http, Severity = "Error", ExceptionType = "System.Exception", Message = "recent", CreatedAtUtc = utcNow.AddDays(-2) });

        db.DataDiffLogs.AddRange(
            new DataDiffLog { Id = Guid.CreateVersion7(), TraceId = "t", EntityType = "User", TableName = "users", EntityId = "1", Operation = DiffLogOperations.Update, ChangedFieldCount = 1, ChangesJson = "[]", CreatedAtUtc = utcNow.AddDays(-200) },
            new DataDiffLog { Id = Guid.CreateVersion7(), TraceId = "t", EntityType = "User", TableName = "users", EntityId = "2", Operation = DiffLogOperations.Update, ChangedFieldCount = 1, ChangesJson = "[]", CreatedAtUtc = utcNow.AddDays(-5) });

        db.RequestLogs.AddRange(
            new RequestLog { Id = Guid.CreateVersion7(), TraceId = "t", HttpMethod = "POST", RequestPath = "/api/v1/users", StatusCode = 200, DurationMs = 10, CreatedAtUtc = utcNow.AddDays(-45) },
            new RequestLog { Id = Guid.CreateVersion7(), TraceId = "t", HttpMethod = "POST", RequestPath = "/api/v1/users", StatusCode = 200, DurationMs = 10, CreatedAtUtc = utcNow.AddDays(-2) });

        db.MessageLogs.AddRange(
            new MessageLog { Id = Guid.CreateVersion7(), TraceId = "t", Channel = MessageLogChannels.InApp, Category = "system", Title = "old", Status = MessageLogStatuses.Sent, CreatedAtUtc = utcNow.AddDays(-120) },
            new MessageLog { Id = Guid.CreateVersion7(), TraceId = "t", Channel = MessageLogChannels.InApp, Category = "system", Title = "recent", Status = MessageLogStatuses.Sent, CreatedAtUtc = utcNow.AddDays(-2) });

        db.EventLogs.AddRange(
            new AppEventLog { Id = Guid.CreateVersion7(), TraceId = "t", EventType = EventLogTypes.BackgroundJob, EventName = "test.job", Direction = EventLogDirections.Executed, Status = EventLogStatuses.Succeeded, CreatedAtUtc = utcNow.AddDays(-120) },
            new AppEventLog { Id = Guid.CreateVersion7(), TraceId = "t", EventType = EventLogTypes.BackgroundJob, EventName = "test.job", Direction = EventLogDirections.Executed, Status = EventLogStatuses.Succeeded, CreatedAtUtc = utcNow.AddDays(-2) });

        db.FileLogs.AddRange(
            new FileLog { Id = Guid.CreateVersion7(), TraceId = "t", OriginalFileName = "old.pdf", Action = FileLogActions.Download, Outcome = FileLogOutcomes.Success, SizeBytes = 10, CreatedAtUtc = utcNow.AddDays(-200) },
            new FileLog { Id = Guid.CreateVersion7(), TraceId = "t", OriginalFileName = "recent.pdf", Action = FileLogActions.Download, Outcome = FileLogOutcomes.Success, SizeBytes = 10, CreatedAtUtc = utcNow.AddDays(-2) });

        await db.SaveChangesAsync();

        var policyProvider = new StaticPolicyProvider(SecurityPolicySnapshot.Default with { RetentionCleanupEnabled = false });
        var svc = new DataRetentionService(policyProvider, new AllowAllAuthScope(),
            [
                new EfAuditDataRetentionStore(db),
                new EfSessionDataRetentionStore(db),
                new EfSystemDataRetentionStore(db),
                new EfJobDataRetentionStore(db),
                new EfMonitoringDataRetentionStore(db)
            ],
            clock);

        // Preview shows 1 eligible row in each of the 12 tables
        var preview = await svc.PreviewAsync(Guid.NewGuid(), CancellationToken.None);
        Assert.False(preview.CleanupEnabled);
        Assert.Equal(12, preview.Tables.Count);
        Assert.All(preview.Tables, t => Assert.Equal(1L, t.EligibleCount));

        // Disabled -> RunCleanupAsync skips without deleting
        var skippedRun = await svc.RunCleanupAsync(force: false, ct: CancellationToken.None);
        Assert.True(skippedRun.Skipped);
        Assert.Equal(0, skippedRun.TotalDeleted);
        Assert.Equal(2, await db.Notifications.CountAsync());

        // Enabled -> deletes only eligible expired rows, preserves unread notifications / active sessions / active alerts
        policyProvider.Snapshot = SecurityPolicySnapshot.Default with { RetentionCleanupEnabled = true };
        var activeRun = await svc.RunCleanupAsync(force: false, batchSize: 1, ct: CancellationToken.None);
        Assert.False(activeRun.Skipped);
        Assert.Equal(12, activeRun.TotalDeleted);

        Assert.Single(await db.LoginLogs.ToListAsync());
        Assert.Single(await db.UserSessions.ToListAsync());
        Assert.Single(await db.ExceptionLogs.ToListAsync());
        Assert.Single(await db.DataDiffLogs.ToListAsync());
        Assert.Single(await db.RequestLogs.ToListAsync());
        Assert.Single(await db.MessageLogs.ToListAsync());
        Assert.Single(await db.EventLogs.ToListAsync());
        Assert.Single(await db.FileLogs.ToListAsync());
        var remainingNotification = Assert.Single(await db.Notifications.ToListAsync());
        Assert.False(remainingNotification.IsRead);
        var remainingJobExec = Assert.Single(await db.JobExecutions.ToListAsync());
        Assert.Equal("Running", remainingJobExec.Status);
        var remainingAlert = Assert.Single(await db.AlertIncidents.ToListAsync());
        Assert.Equal(AlertIncidentStatus.Active, remainingAlert.Status);
    }
}
