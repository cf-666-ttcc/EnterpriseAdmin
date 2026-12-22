using System.Net;
using System.Security.Claims;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Middleware;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Auth.Entities;
using EnterpriseAdmin.Api.Modules.Auth.Persistence;
using EnterpriseAdmin.Api.Modules.Auth.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Persistence;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Entities;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Categories;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Partitioning;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Queries;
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
using Microsoft.Extensions.Logging.Abstractions;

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

        // Safety floor: OperationLogRetentionDays < 30 and AuthLogRetentionDays < 30 rejected
        Assert.Throws<ApiException>(() => validator.Validate(SystemSettingValidator.OperationLogRetentionDays, "29"));
        Assert.Throws<ApiException>(() => validator.Validate(SystemSettingValidator.AuthLogRetentionDays, "15"));
        Assert.Equal("30", validator.Validate(SystemSettingValidator.OperationLogRetentionDays, "30"));

        var now = new DateTimeOffset(2026, 12, 18, 3, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var utcNow = now.UtcDateTime;

        var dbName = $"Retention_{Guid.NewGuid()}";
        var sp = new ServiceCollection()
            .AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName))
            .BuildServiceProvider();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        // Seed old & recent rows across all 14 retained tables (10 partitioned logging tables + 4 operational tables)
        db.AccessLogs.AddRange(
            new AccessLog { Id = Guid.CreateVersion7(), TraceId = "t", HttpMethod = "GET", RequestPath = "/api/v1/users", StatusCode = 200, DurationMs = 5, CreatedAtUtc = utcNow.AddDays(-60) },
            new AccessLog { Id = Guid.CreateVersion7(), TraceId = "t", HttpMethod = "GET", RequestPath = "/api/v1/users", StatusCode = 200, DurationMs = 5, CreatedAtUtc = utcNow.AddDays(-2) });

        db.OperationLogs.AddRange(
            new OperationLog { Id = Guid.CreateVersion7(), TraceId = "t", ActorName = "a", Action = "users.create", TitleKey = "op.users.create", LocalizedTitle = "新建用户", ModuleKey = "organization", ResourceType = "User", HttpMethod = "POST", RequestPath = "/api/v1/users", StatusCode = 201, Outcome = OperationOutcomes.Success, DurationMs = 10, CreatedAtUtc = utcNow.AddDays(-200) },
            new OperationLog { Id = Guid.CreateVersion7(), TraceId = "t", ActorName = "a", Action = "users.create", TitleKey = "op.users.create", LocalizedTitle = "新建用户", ModuleKey = "organization", ResourceType = "User", HttpMethod = "POST", RequestPath = "/api/v1/users", StatusCode = 201, Outcome = OperationOutcomes.Success, DurationMs = 10, CreatedAtUtc = utcNow.AddDays(-10) });

        db.AuthLogs.AddRange(
            new AuthLog { Id = Guid.CreateVersion7(), TraceId = "t", UserName = "u", EventType = AuthLogEventTypes.LoginSuccess, IsSuccess = true, CreatedAtUtc = utcNow.AddDays(-200) },
            new AuthLog { Id = Guid.CreateVersion7(), TraceId = "t", UserName = "u", EventType = AuthLogEventTypes.LoginSuccess, IsSuccess = true, CreatedAtUtc = utcNow.AddDays(-5) });

        db.ExceptionLogs.AddRange(
            new ExceptionLog { Id = Guid.CreateVersion7(), TraceId = "t", Source = ExceptionSources.Http, Severity = "Error", ExceptionType = "System.Exception", Message = "old", CreatedAtUtc = utcNow.AddDays(-120) },
            new ExceptionLog { Id = Guid.CreateVersion7(), TraceId = "t", Source = ExceptionSources.Http, Severity = "Error", ExceptionType = "System.Exception", Message = "recent", CreatedAtUtc = utcNow.AddDays(-2) });

        db.DataChangeLogs.AddRange(
            new DataChangeLog { Id = Guid.CreateVersion7(), TraceId = "t", EntityType = "User", TableName = "users", EntityId = "1", Operation = DataChangeOperations.Update, ChangedFieldCount = 1, SummaryJson = "[]", CreatedAtUtc = utcNow.AddDays(-200) },
            new DataChangeLog { Id = Guid.CreateVersion7(), TraceId = "t", EntityType = "User", TableName = "users", EntityId = "2", Operation = DataChangeOperations.Update, ChangedFieldCount = 1, SummaryJson = "[]", CreatedAtUtc = utcNow.AddDays(-5) });

        db.FieldChangeLogs.AddRange(
            new FieldChangeLog { Id = Guid.CreateVersion7(), ChangeLogId = Guid.CreateVersion7(), TraceId = "t", EntityType = "User", TableName = "users", EntityId = "1", Operation = DataChangeOperations.Update, FieldName = "DisplayName", BeforeValue = "a", AfterValue = "b", CreatedAtUtc = utcNow.AddDays(-200) },
            new FieldChangeLog { Id = Guid.CreateVersion7(), ChangeLogId = Guid.CreateVersion7(), TraceId = "t", EntityType = "User", TableName = "users", EntityId = "2", Operation = DataChangeOperations.Update, FieldName = "DisplayName", BeforeValue = "c", AfterValue = "d", CreatedAtUtc = utcNow.AddDays(-5) });

        db.PermissionChangeLogs.AddRange(
            new PermissionChangeLog { Id = Guid.CreateVersion7(), TraceId = "t", ChangeCategory = PermissionChangeCategories.RoleGrant, Operation = DataChangeOperations.Update, TargetType = "Role", TargetId = "r1", CreatedAtUtc = utcNow.AddDays(-400) },
            new PermissionChangeLog { Id = Guid.CreateVersion7(), TraceId = "t", ChangeCategory = PermissionChangeCategories.RoleGrant, Operation = DataChangeOperations.Update, TargetType = "Role", TargetId = "r2", CreatedAtUtc = utcNow.AddDays(-5) });

        db.PolicyHitLogs.AddRange(
            new PolicyHitLog { Id = Guid.CreateVersion7(), TraceId = "t", PolicyType = PolicyHitTypes.Permission, Decision = PolicyDecisions.Deny, PolicyName = "users.manage", CreatedAtUtc = utcNow.AddDays(-120) },
            new PolicyHitLog { Id = Guid.CreateVersion7(), TraceId = "t", PolicyType = PolicyHitTypes.Permission, Decision = PolicyDecisions.Deny, PolicyName = "users.manage", CreatedAtUtc = utcNow.AddDays(-2) });

        db.OutboundHttpLogs.AddRange(
            new OutboundHttpLog { Id = Guid.CreateVersion7(), TraceId = "t", HttpMethod = "POST", TargetHost = "api.example.com", TargetUrl = "https://api.example.com/hook", StatusCode = 200, IsSuccess = true, DurationMs = 45, CreatedAtUtc = utcNow.AddDays(-60) },
            new OutboundHttpLog { Id = Guid.CreateVersion7(), TraceId = "t", HttpMethod = "POST", TargetHost = "api.example.com", TargetUrl = "https://api.example.com/hook", StatusCode = 200, IsSuccess = true, DurationMs = 45, CreatedAtUtc = utcNow.AddDays(-2) });

        db.SystemEventLogs.AddRange(
            new SystemEventLog { Id = Guid.CreateVersion7(), TraceId = "t", EventCategory = SystemEventCategories.BackgroundJob, EventName = "export.positions", Direction = SystemEventDirections.Executed, Status = SystemEventStatuses.Succeeded, DurationMs = 120, CreatedAtUtc = utcNow.AddDays(-120) },
            new SystemEventLog { Id = Guid.CreateVersion7(), TraceId = "t", EventCategory = SystemEventCategories.BackgroundJob, EventName = "export.positions", Direction = SystemEventDirections.Executed, Status = SystemEventStatuses.Succeeded, DurationMs = 80, CreatedAtUtc = utcNow.AddDays(-2) });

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

        await db.SaveChangesAsync();

        ILogCategoryHandler[] handlers =
        [
            new AccessLogCategoryHandler(),
            new OperationLogCategoryHandler(),
            new AuthLogCategoryHandler(),
            new ExceptionLogCategoryHandler(),
            new DataChangeLogCategoryHandler(),
            new FieldChangeLogCategoryHandler(),
            new PermissionChangeLogCategoryHandler(),
            new PolicyHitLogCategoryHandler(),
            new OutboundHttpLogCategoryHandler(),
            new SystemEventLogCategoryHandler()
        ];
        var partitionManager = new LogPartitionManager(sp.GetRequiredService<IServiceScopeFactory>(), clock, NullLogger<LogPartitionManager>.Instance);

        var policyProvider = new StaticPolicyProvider(SecurityPolicySnapshot.Default with { RetentionCleanupEnabled = false });
        var svc = new DataRetentionService(policyProvider, new AllowAllAuthScope(),
            [
                new LoggingDataRetentionStore(db, handlers, partitionManager),
                new EfSessionDataRetentionStore(db),
                new EfSystemDataRetentionStore(db),
                new EfJobDataRetentionStore(db),
                new EfMonitoringDataRetentionStore(db)
            ],
            clock);

        // Preview shows 1 eligible row in each of the 14 tables
        var preview = await svc.PreviewAsync(Guid.NewGuid(), CancellationToken.None);
        Assert.False(preview.CleanupEnabled);
        Assert.Equal(14, preview.Tables.Count);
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
        Assert.Equal(14, activeRun.TotalDeleted);

        Assert.Single(await db.AccessLogs.ToListAsync());
        Assert.Single(await db.OperationLogs.ToListAsync());
        Assert.Single(await db.AuthLogs.ToListAsync());
        Assert.Single(await db.ExceptionLogs.ToListAsync());
        Assert.Single(await db.DataChangeLogs.ToListAsync());
        Assert.Single(await db.FieldChangeLogs.ToListAsync());
        Assert.Single(await db.PermissionChangeLogs.ToListAsync());
        Assert.Single(await db.PolicyHitLogs.ToListAsync());
        Assert.Single(await db.OutboundHttpLogs.ToListAsync());
        Assert.Single(await db.SystemEventLogs.ToListAsync());
        Assert.Single(await db.UserSessions.ToListAsync());
        var remainingNotification = Assert.Single(await db.Notifications.ToListAsync());
        Assert.False(remainingNotification.IsRead);
        var remainingJobExec = Assert.Single(await db.JobExecutions.ToListAsync());
        Assert.Equal("Running", remainingJobExec.Status);
        var remainingAlert = Assert.Single(await db.AlertIncidents.ToListAsync());
        Assert.Equal(AlertIncidentStatus.Active, remainingAlert.Status);
    }
}
