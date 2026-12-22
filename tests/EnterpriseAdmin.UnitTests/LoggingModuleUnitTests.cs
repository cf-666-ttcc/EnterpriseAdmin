using System.Net;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Logging;
using EnterpriseAdmin.Api.Modules.Logging.Agents;
using EnterpriseAdmin.Api.Modules.Logging.Api;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Entities;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Policies;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Categories;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.GeoIp;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Partitioning;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Queries;
using EnterpriseAdmin.Api.Modules.Logging.Pipeline;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace EnterpriseAdmin.UnitTests;

public sealed class LoggingModuleUnitTests
{
    private sealed class AllowAllAuthScope : IAuthorizationScopeService
    {
        public Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult(new UserAuthContext(userId, "admin", "管理员", null, null, ["SystemAdmin"], [], []));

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

    private sealed class RecordingSink : ILogSink
    {
        public List<ILogEvent> ImmediateEvents { get; } = [];
        public List<ILogEvent> BatchEvents { get; } = [];

        public Task WriteBatchAsync(IReadOnlyList<ILogEvent> events, CancellationToken ct = default)
        {
            BatchEvents.AddRange(events);
            return Task.CompletedTask;
        }

        public Task WriteImmediateAsync(ILogEvent logEvent, CancellationToken ct = default)
        {
            ImmediateEvents.Add(logEvent);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public void SensitiveDataMasker_MasksJsonQueryUrlAndInlineCredentials()
    {
        var maskedJson = SensitiveDataMasker.MaskJsonOrText(
            """{"username":"alice","password":"SuperSecret123!","nested":{"apiKey":"sk-12345","note":"Bearer eyJhbGciOiJIUzI1NiJ9.abc.def"}}""");
        Assert.NotNull(maskedJson);
        Assert.Contains("\"username\":\"alice\"", maskedJson);
        Assert.DoesNotContain("SuperSecret123!", maskedJson);
        Assert.DoesNotContain("sk-12345", maskedJson);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", maskedJson);

        var maskedUrl = SensitiveDataMasker.MaskUrl("https://api.example.com/v1/sync?page=1&access_token=tok_secret&apiKey=key_999");
        Assert.NotNull(maskedUrl);
        Assert.Contains("page=1", maskedUrl);
        Assert.Contains("access_token=***", maskedUrl);
        Assert.Contains("apiKey=***", maskedUrl);
        Assert.DoesNotContain("tok_secret", maskedUrl);
        Assert.DoesNotContain("key_999", maskedUrl);

        Assert.Equal("***", SensitiveDataMasker.MaskFieldValue("PasswordHash", "AQAAAAIAAYag..."));
        Assert.Equal("张三", SensitiveDataMasker.MaskFieldValue("DisplayName", "张三"));
    }

    [Fact]
    public void DeviceClassifier_ClassifiesDesktopMobileBotAndApiClients()
    {
        var edgeWin = DeviceClassifier.Classify("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36 Edg/131.0.0.0");
        Assert.Contains("Edge", edgeWin.Browser);
        Assert.Contains("Windows", edgeWin.OperatingSystem);
        Assert.Equal(DeviceTypes.Desktop, edgeWin.DeviceType);

        var safariIos = DeviceClassifier.Classify("Mozilla/5.0 (iPhone; CPU iPhone OS 18_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.1 Mobile/15E148 Safari/604.1");
        Assert.Contains("Safari", safariIos.Browser);
        Assert.Contains("iOS", safariIos.OperatingSystem);
        Assert.Equal(DeviceTypes.Mobile, safariIos.DeviceType);

        var curl = DeviceClassifier.Classify("curl/8.7.1");
        Assert.Equal(DeviceTypes.ApiClient, curl.DeviceType);
    }

    [Fact]
    public void DefaultIpLocationResolver_ResolvesLoopbackPrivatePublicAndIpv6Offline()
    {
        var resolver = new DefaultIpLocationResolver();
        Assert.Equal("本机回环", resolver.Resolve("127.0.0.1"));
        Assert.Equal("本机回环", resolver.Resolve("::1"));
        Assert.Equal("局域网 (内网)", resolver.Resolve("10.20.30.40"));
        Assert.Equal("局域网 (内网)", resolver.Resolve("::ffff:192.168.1.50"));
        Assert.Equal("公网地址", resolver.Resolve("203.0.113.8"));
        Assert.Equal("局域网 (IPv6 ULA)", resolver.Resolve("fd00::1"));
        Assert.Equal("未知", resolver.Resolve("not-an-ip"));
    }

    [Fact]
    public void DefaultOperationTitleResolver_ResolvesKnownAndFallbackTitles()
    {
        var resolver = new DefaultOperationTitleResolver();

        var known = resolver.Resolve("Users", "Create", "POST", "/api/v1/users");
        Assert.Equal("op.users.create", known.TitleKey);
        Assert.Equal("新建用户", known.LocalizedTitle);
        Assert.Equal("organization", known.ModuleKey);

        var fallback = resolver.Resolve("CustomWidgets", "Archive", "DELETE", "/api/v1/custom-widgets/1");
        Assert.False(string.IsNullOrWhiteSpace(fallback.TitleKey));
        Assert.False(string.IsNullOrWhiteSpace(fallback.LocalizedTitle));
    }

    [Fact]
    public void DefaultOperationTitleResolver_CoversEveryMutationControllerActionInApiAssembly()
    {
        var apiAssembly = typeof(EnterpriseAdmin.Api.Modules.Logging.LoggingModule).Assembly;
        var controllerTypes = apiAssembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t))
            .ToList();

        var missing = new List<string>();
        foreach (var controller in controllerTypes)
        {
            var controllerName = controller.Name.EndsWith("Controller", StringComparison.Ordinal)
                ? controller.Name[..^"Controller".Length]
                : controller.Name;

            var methods = controller.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            foreach (var method in methods)
            {
                var isMutation = method.GetCustomAttributes(inherit: true).Any(attr =>
                    attr is HttpPostAttribute
                    or HttpPutAttribute
                    or HttpPatchAttribute
                    or HttpDeleteAttribute);

                if (!isMutation)
                {
                    continue;
                }

                var actionName = method.GetCustomAttribute<ActionNameAttribute>()?.Name ?? method.Name;
                if (!DefaultOperationTitleResolver.HasExactTitle(controllerName, actionName))
                {
                    missing.Add($"{controllerName}.{actionName}");
                }
            }
        }

        Assert.True(missing.Count == 0,
            $"DefaultOperationTitleResolver.ExactTitles is missing mappings for: {string.Join(", ", missing.OrderBy(x => x))}");
    }

    [Fact]
    public void Ip2RegionLocationResolver_ResolvesPrivatePublicCityAndGracefullyFallsBack()
    {
        var bundledDbPath = Path.Combine(AppContext.BaseDirectory, Ip2RegionLocationResolver.DefaultV4RelativePath);
        Assert.True(File.Exists(bundledDbPath), $"Expected bundled ip2region_v4.xdb at '{bundledDbPath}'.");

        using var resolver = new Ip2RegionLocationResolver(bundledDbPath);
        Assert.True(resolver.IsV4DatabaseLoaded);

        Assert.Equal("本机回环", resolver.Resolve("127.0.0.1"));
        Assert.Equal("本机回环", resolver.Resolve("::1"));
        Assert.Equal("局域网 (内网)", resolver.Resolve("10.0.0.8"));
        Assert.Equal("局域网 (内网)", resolver.Resolve("::ffff:192.168.1.20"));
        Assert.Equal("未知", resolver.Resolve("not-an-ip"));

        // Real public IPv4 lookup using bundled ip2region_v4.xdb (Alibaba DNS 223.5.5.5)
        var publicLocation = resolver.Resolve("223.5.5.5");
        Assert.NotNull(publicLocation);
        Assert.NotEqual("公网地址", publicLocation);
        Assert.Contains("中国", publicLocation);
        Assert.DoesNotContain("|", publicLocation);
        Assert.DoesNotContain("·0", publicLocation);

        // IPv4-mapped IPv6 public address also resolves via IPv4 XDB
        Assert.Equal(publicLocation, resolver.Resolve("::ffff:223.5.5.5"));

        // Missing XDB path degrades gracefully to DefaultIpLocationResolver without throwing
        var missingPath = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.xdb");
        using var fallbackResolver = new Ip2RegionLocationResolver(missingPath);
        Assert.False(fallbackResolver.IsV4DatabaseLoaded);
        Assert.Equal("公网地址", fallbackResolver.Resolve("223.5.5.5"));
    }

    [Fact]
    public void Ip2RegionLocationResolver_FormatsRawRegionsAndStripsZeroAndDuplicates()
    {
        Assert.Equal("中国·浙江省·杭州市·阿里云", Ip2RegionLocationResolver.FormatIp2RegionResult("中国|0|浙江省|杭州市|阿里云"));
        Assert.Equal("中国·北京市·电信", Ip2RegionLocationResolver.FormatIp2RegionResult("中国|0|北京市|北京市|电信"));
        Assert.Null(Ip2RegionLocationResolver.FormatIp2RegionResult("0|0|0|0|0"));
    }

    [Fact]
    public async Task LogPipeline_EnrichesFiltersAndRedactsBeforeSink()
    {
        var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 12, 20, 8, 0, 0, TimeSpan.Zero));
        var actorId = Guid.CreateVersion7();
        var sessionId = Guid.CreateVersion7();

        var httpContext = new DefaultHttpContext
        {
            TraceIdentifier = "trace-pipe-1"
        };
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.168.10.25");
        httpContext.Request.Headers.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/131.0.0.0 Safari/537.36";
        httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, actorId.ToString()),
            new Claim("display_name", "系统管理员"),
            new Claim("sid", sessionId.ToString())
        ], "TestAuth"));

        var accessor = new HttpContextAccessor { HttpContext = httpContext };
        var policyHolder = new LogRuntimePolicyHolder();
        policyHolder.Update(new LogRuntimePolicy { AccessLogMode = "mutations_and_errors" });

        var sink = new RecordingSink();
        var services = new ServiceCollection()
            .AddSingleton<ILogSink>(sink)
            .BuildServiceProvider();

        using var metrics = new AppMetrics();
        var channel = new LogIngestionChannel(metrics, capacity: 16);
        var pipeline = new LogPipeline(
            [new HttpContextLogEnricher(accessor, new DefaultIpLocationResolver(), fakeTime)],
            [new RuntimePolicyLogFilter(policyHolder)],
            [new SensitiveLogRedactor(policyHolder)],
            services,
            channel,
            metrics);

        // 1. Healthy GET under mutations_and_errors -> filtered out
        pipeline.Publish(new AccessLogEvent
        {
            HttpMethod = "GET",
            RequestPath = "/api/v1/users",
            StatusCode = 200,
            DurationMs = 12
        });
        Assert.False(channel.Reader.TryRead(out _));

        // 2. Mutation with secret query/body -> enriched + redacted + persisted immediately
        var opEvent = new OperationLogEvent
        {
            Action = "users.create",
            TitleKey = "op.users.create",
            LocalizedTitle = "新建用户",
            ModuleKey = "organization",
            ResourceType = "User",
            HttpMethod = "POST",
            RequestPath = "/api/v1/users",
            StatusCode = 201,
            Outcome = OperationOutcomes.Success,
            DurationMs = 35,
            RequestSummary = """{"userName":"bob","password":"RawPassword9!"}"""
        };
        await pipeline.PublishImmediateAsync(opEvent, CancellationToken.None);

        var saved = Assert.Single(sink.ImmediateEvents);
        var savedOp = Assert.IsType<OperationLogEvent>(saved);
        Assert.Equal("trace-pipe-1", savedOp.TraceId);
        Assert.Equal(actorId, savedOp.ActorId);
        Assert.Equal("系统管理员", savedOp.ActorName);
        Assert.Equal(sessionId, savedOp.SessionId);
        Assert.Equal("192.168.10.25", savedOp.ClientIp);
        Assert.Equal("局域网 (内网)", savedOp.IpLocation);
        Assert.Contains("Chrome", savedOp.Browser);
        Assert.Equal(DeviceTypes.Desktop, savedOp.DeviceType);
        Assert.Equal(fakeTime.GetUtcNow().UtcDateTime, savedOp.CreatedAtUtc);
        Assert.DoesNotContain("RawPassword9!", savedOp.RequestSummary);
        Assert.Contains("***", savedOp.RequestSummary);

        // 3. SystemEventLogEvent with sensitive text in summary & errorMessage -> redacted
        await pipeline.PublishImmediateAsync(new SystemEventLogEvent
        {
            EventCategory = SystemEventCategories.IntegrationEvent,
            EventName = "enterprise.sync",
            Direction = SystemEventDirections.Published,
            Status = SystemEventStatuses.Failed,
            Target = "enterprise.sync",
            DurationMs = 25,
            Summary = """{"apiKey":"sk-secret-value"}""",
            ErrorMessage = "Failed with Bearer eyJhbGciOiJIUzI1NiJ9.payload.sig"
        }, CancellationToken.None);

        var savedSysEvent = Assert.IsType<SystemEventLogEvent>(sink.ImmediateEvents[1]);
        Assert.DoesNotContain("sk-secret-value", savedSysEvent.Summary ?? string.Empty);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", savedSysEvent.ErrorMessage ?? string.Empty);
    }

    [Fact]
    public async Task LogCorrelationService_AggregatesMultiCategoryTimelineAndFlowGraph_AndRequiresDimension()
    {
        var now = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var fakeTime = new FakeTimeProvider(now);
        var utcNow = now.UtcDateTime;
        var actorId = Guid.CreateVersion7();
        var sessionId = Guid.CreateVersion7();
        const string traceId = "trace-corr-001";
        const string clientIp = "10.0.0.88";

        var dbOpts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Corr_{Guid.NewGuid()}")
            .Options;
        await using var db = new AppDbContext(dbOpts);

        db.AccessLogs.Add(new AccessLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            HttpMethod = "POST",
            RequestPath = "/api/v1/users",
            StatusCode = 201,
            DurationMs = 80,
            ActorId = actorId,
            ActorName = "管理员",
            SessionId = sessionId,
            ClientIp = clientIp,
            IpLocation = "局域网 (内网)",
            Browser = "Chrome 131",
            OperatingSystem = "Windows 11",
            DeviceType = DeviceTypes.Desktop,
            CreatedAtUtc = utcNow.AddSeconds(-5)
        });
        db.OperationLogs.Add(new OperationLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            Action = "users.create",
            TitleKey = "op.users.create",
            LocalizedTitle = "新建用户",
            ModuleKey = "organization",
            ResourceType = "User",
            ResourceId = "u-1",
            HttpMethod = "POST",
            RequestPath = "/api/v1/users",
            StatusCode = 201,
            Outcome = OperationOutcomes.Success,
            DurationMs = 72,
            ActorId = actorId,
            ActorName = "管理员",
            SessionId = sessionId,
            ClientIp = clientIp,
            CreatedAtUtc = utcNow.AddSeconds(-4)
        });
        db.PolicyHitLogs.Add(new PolicyHitLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            PolicyType = PolicyHitTypes.Permission,
            PolicyName = "users.manage",
            Decision = PolicyDecisions.Allow,
            ActorId = actorId,
            ActorName = "管理员",
            SessionId = sessionId,
            ClientIp = clientIp,
            CreatedAtUtc = utcNow.AddSeconds(-3)
        });
        db.DataChangeLogs.Add(new DataChangeLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            EntityType = "ApplicationUser",
            TableName = "users",
            EntityId = "u-1",
            Operation = DataChangeOperations.Insert,
            ChangedFieldCount = 2,
            SummaryJson = "[]",
            ActorId = actorId,
            ActorName = "管理员",
            SessionId = sessionId,
            ClientIp = clientIp,
            CreatedAtUtc = utcNow.AddSeconds(-2)
        });
        db.OutboundHttpLogs.Add(new OutboundHttpLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            ClientName = "webhook",
            HttpMethod = "POST",
            TargetHost = "hooks.internal",
            TargetUrl = "https://hooks.internal/notify",
            StatusCode = 502,
            IsSuccess = false,
            DurationMs = 310,
            ActorId = actorId,
            ActorName = "管理员",
            SessionId = sessionId,
            ClientIp = clientIp,
            CreatedAtUtc = utcNow.AddSeconds(-1)
        });
        db.SystemEventLogs.Add(new SystemEventLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            EventCategory = SystemEventCategories.IntegrationEvent,
            EventName = "enterprise.user.created",
            Direction = SystemEventDirections.Published,
            Status = SystemEventStatuses.Succeeded,
            Target = "enterprise.user.created",
            DurationMs = 14,
            Summary = "Published user created event",
            ActorId = actorId,
            ActorName = "管理员",
            SessionId = sessionId,
            ClientIp = clientIp,
            CreatedAtUtc = utcNow
        });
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

        var service = new LogCorrelationService(db, new AllowAllAuthScope(), handlers, fakeTime);

        // Missing all dimensions -> 400 CORRELATION_DIMENSION_REQUIRED
        var badEx = await Assert.ThrowsAsync<ApiException>(() =>
            service.CorrelateAsync(actorId, new LogCorrelationRequest(), CancellationToken.None));
        Assert.Equal("CORRELATION_DIMENSION_REQUIRED", badEx.Code);

        // By TraceId -> chronological timeline + layered flow graph
        var byTrace = await service.CorrelateAsync(actorId, new LogCorrelationRequest(TraceId: traceId), CancellationToken.None);
        Assert.Equal(6, byTrace.Summary.TotalEvents);
        Assert.Equal(1, byTrace.Summary.ErrorEvents);
        Assert.Equal(1, byTrace.Summary.DistinctTraceCount);
        Assert.Equal(6, byTrace.Timeline.Count);
        Assert.True(byTrace.Timeline[0].TimestampUtc <= byTrace.Timeline[^1].TimestampUtc);
        Assert.Contains(byTrace.FlowGraph.Nodes, n => n.Kind == "SystemEvent");
        Assert.NotEmpty(byTrace.FlowGraph.Edges);

        // By UserId, SessionId, and ClientIp each find the correlated events
        var byUser = await service.CorrelateAsync(actorId, new LogCorrelationRequest(UserId: actorId), CancellationToken.None);
        var bySession = await service.CorrelateAsync(actorId, new LogCorrelationRequest(SessionId: sessionId), CancellationToken.None);
        var byIp = await service.CorrelateAsync(actorId, new LogCorrelationRequest(ClientIp: clientIp), CancellationToken.None);
        Assert.Equal(6, byUser.Summary.TotalEvents);
        Assert.Equal(6, bySession.Summary.TotalEvents);
        Assert.Equal(6, byIp.Summary.TotalEvents);
    }

    [Fact]
    public void LogPartitionManager_FormatPartitionName_AndTableCatalogAreComplete()
    {
        Assert.Equal(10, LogTableNames.All.Count);
        Assert.Contains(LogTableNames.SystemEvents, LogTableNames.All);
        Assert.Equal("log_access_y2026m12", LogPartitionManager.FormatPartitionName(LogTableNames.Access, 2026, 12));
        Assert.Equal("log_outbound_http_y2027m01", LogPartitionManager.FormatPartitionName(LogTableNames.OutboundHttp, 2027, 1));
        Assert.Equal("log_system_events_y2027m02", LogPartitionManager.FormatPartitionName(LogTableNames.SystemEvents, 2027, 2));
    }

    private sealed class StaticPermissionAuthScope(params string[] permissions) : IAuthorizationScopeService
    {
        private readonly string[] _permissions = permissions;

        public Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult(new UserAuthContext(
                userId,
                "analyst",
                "日志分析员",
                null,
                null,
                ["Auditor"],
                _permissions.Select(p => new GrantRule(p, DataScopeType.Company, false)).ToList(),
                []));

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

    private sealed class StubAgentUserContext(Guid userId, params string[] permissions) : IAgentUserContext
    {
        private readonly HashSet<string> _permissions = new(permissions, StringComparer.Ordinal);
        public Guid UserId => userId;
        public string UserName => "analyst";
        public string DisplayName => "日志分析员";
        public string TenantId => "default";
        public Guid? DepartmentId => null;
        public string TraceId => "trace-test";
        public IReadOnlySet<string> Permissions => _permissions;
        public bool HasPermission(string permissionCode) => _permissions.Contains(permissionCode);
    }

    [Fact]
    public async Task LogAnalystAgent_RegistersReadOnlyTools_EnforcesRbac_AndQueriesAllTenCategories()
    {
        var now = new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero);
        var fakeTime = new FakeTimeProvider(now);
        var utcNow = now.UtcDateTime;
        var actorId = Guid.CreateVersion7();
        const string traceId = "trace-agent-log-001";

        // 1. Verify LoggingModule registers built-in log-analyst agent and 9 read-only tools
        var services = new ServiceCollection();
        LoggingModule.RegisterServices(services);
        var registrations = services
            .Where(d => d.ServiceType == typeof(AgentRegistration) && d.ImplementationInstance is AgentRegistration)
            .Select(d => (AgentRegistration)d.ImplementationInstance!)
            .ToList();

        var analystReg = Assert.Single(registrations, r => r.Definition.Name == LoggingAgentToolProvider.AnalystAgentSlug);
        Assert.Equal("logging", analystReg.OwnerModuleKey);
        Assert.Equal(LoggingModule.Read, analystReg.Definition.RequiredPermission);
        Assert.Equal(9, LoggingAgentToolProvider.DeclaredSpecs.Count);
        Assert.All(LoggingAgentToolProvider.DeclaredSpecs, spec =>
        {
            Assert.False(spec.IsWriteOperation);
            Assert.Equal(LoggingModule.Read, spec.RequiredPermission);
        });

        // 2. Seed representative records across all 10 partitioned log tables
        var dbOpts = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"LogAgent_{Guid.NewGuid()}")
            .Options;
        await using var db = new AppDbContext(dbOpts);

        var exId = Guid.CreateVersion7();
        var sysEventId = Guid.CreateVersion7();

        db.AccessLogs.Add(new AccessLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            HttpMethod = "POST",
            RequestPath = "/api/v1/users",
            StatusCode = 500,
            DurationMs = 1850,
            ActorId = actorId,
            ActorName = "管理员",
            ClientIp = "223.5.5.5",
            IpLocation = "中国·浙江省·杭州市·阿里云",
            Browser = "Chrome 131",
            DeviceType = DeviceTypes.Desktop,
            CreatedAtUtc = utcNow.AddMinutes(-10)
        });
        db.OperationLogs.Add(new OperationLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            Action = "Users.Create",
            TitleKey = "op.users.create",
            LocalizedTitle = "新建用户",
            ModuleKey = "organization",
            ResourceType = "User",
            ResourceId = "u-99",
            HttpMethod = "POST",
            RequestPath = "/api/v1/users",
            StatusCode = 500,
            Outcome = OperationOutcomes.Failure,
            FailureCode = "INTERNAL_ERROR",
            DurationMs = 1800,
            ActorId = actorId,
            ActorName = "管理员",
            ClientIp = "223.5.5.5",
            IpLocation = "中国·浙江省·杭州市·阿里云",
            CreatedAtUtc = utcNow.AddMinutes(-10)
        });
        db.AuthLogs.Add(new AuthLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            UserName = "sysadmin",
            EventType = AuthLogEventTypes.LoginFailure,
            IsSuccess = false,
            FailureCode = "INVALID_CREDENTIALS",
            Reason = "密码错误",
            ClientIp = "223.5.5.5",
            IpLocation = "中国·浙江省·杭州市·阿里云",
            CreatedAtUtc = utcNow.AddMinutes(-9)
        });
        db.ExceptionLogs.Add(new ExceptionLog
        {
            Id = exId,
            TraceId = traceId,
            Source = ExceptionSources.Http,
            Severity = "Error",
            HttpMethod = "POST",
            RequestPath = "/api/v1/users",
            StatusCode = 500,
            ExceptionType = "Npgsql.NpgsqlException",
            Message = "Connection pool exhausted",
            StackTrace = "at EnterpriseAdmin.Api.UsersController.Create()",
            ActorName = "管理员",
            ClientIp = "223.5.5.5",
            CreatedAtUtc = utcNow.AddMinutes(-9)
        });
        db.DataChangeLogs.Add(new DataChangeLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            EntityType = "ApplicationUser",
            TableName = "users",
            EntityId = "u-99",
            Operation = DataChangeOperations.Update,
            ChangedFieldCount = 1,
            SummaryJson = "[]",
            ActorName = "管理员",
            CreatedAtUtc = utcNow.AddMinutes(-8)
        });
        db.FieldChangeLogs.Add(new FieldChangeLog
        {
            Id = Guid.CreateVersion7(),
            ChangeLogId = Guid.CreateVersion7(),
            TraceId = traceId,
            EntityType = "ApplicationUser",
            TableName = "users",
            EntityId = "u-99",
            Operation = DataChangeOperations.Update,
            FieldName = "IsActive",
            BeforeValue = "true",
            AfterValue = "false",
            ActorName = "管理员",
            CreatedAtUtc = utcNow.AddMinutes(-8)
        });
        db.PermissionChangeLogs.Add(new PermissionChangeLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            ChangeCategory = PermissionChangeCategories.RoleGrant,
            Operation = DataChangeOperations.Update,
            TargetType = "Role",
            TargetId = "r-1",
            TargetName = "OpsAdmin",
            ActorName = "管理员",
            ClientIp = "223.5.5.5",
            CreatedAtUtc = utcNow.AddMinutes(-7)
        });
        db.PolicyHitLogs.Add(new PolicyHitLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            PolicyType = PolicyHitTypes.Permission,
            PolicyName = "users.manage",
            Decision = PolicyDecisions.Deny,
            DenyReasonCode = "FORBIDDEN",
            RequestPath = "/api/v1/users",
            ActorName = "访客",
            ClientIp = "223.5.5.5",
            CreatedAtUtc = utcNow.AddMinutes(-6)
        });
        db.OutboundHttpLogs.Add(new OutboundHttpLog
        {
            Id = Guid.CreateVersion7(),
            TraceId = traceId,
            ClientName = "erp-sync",
            HttpMethod = "POST",
            TargetHost = "erp.internal",
            TargetUrl = "https://erp.internal/api/sync",
            StatusCode = 503,
            IsSuccess = false,
            DurationMs = 2400,
            ErrorMessage = "Service Unavailable",
            CreatedAtUtc = utcNow.AddMinutes(-5)
        });
        db.SystemEventLogs.Add(new SystemEventLog
        {
            Id = sysEventId,
            TraceId = traceId,
            EventCategory = SystemEventCategories.IntegrationEvent,
            EventName = "enterprise.user.created",
            Direction = SystemEventDirections.Consumed,
            Status = SystemEventStatuses.Failed,
            DurationMs = 350,
            Target = "UserCreatedHandler",
            ErrorCode = "CAP_HANDLER_FAILED",
            ErrorMessage = "Downstream timeout",
            CreatedAtUtc = utcNow.AddMinutes(-4)
        });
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

        // 3. Denied user without logging.read cannot query tools or create tool descriptors
        var deniedScope = new StaticPermissionAuthScope();
        var deniedUser = new StubAgentUserContext(actorId);
        var deniedTools = new LoggingAgentTools(db, deniedScope, new LogCorrelationService(db, deniedScope, handlers, fakeTime), fakeTime);
        var deniedSummary = await deniedTools.GetLogHealthSummaryAsync(deniedUser, 24, 1000, CancellationToken.None);
        Assert.Contains("Access denied", deniedSummary);
        Assert.Empty(new LoggingAgentToolProvider(deniedTools).CreateTools(deniedUser, null, true));

        // 4. Authorized user with logging.read gets all 9 tools and accurate cross-category results
        var allowedScope = new StaticPermissionAuthScope(LoggingModule.Read);
        var allowedUser = new StubAgentUserContext(actorId, LoggingModule.Read);
        var tools = new LoggingAgentTools(db, allowedScope, new LogCorrelationService(db, allowedScope, handlers, fakeTime), fakeTime);
        Assert.Equal(9, new LoggingAgentToolProvider(tools).CreateTools(allowedUser, null, true).Count);

        using (var healthDoc = JsonDocument.Parse(await tools.GetLogHealthSummaryAsync(allowedUser, 24, 1000, CancellationToken.None)))
        {
            Assert.Equal("Critical", healthDoc.RootElement.GetProperty("healthLevel").GetString());
            Assert.Equal(10, healthDoc.RootElement.GetProperty("totalEvents").GetInt32());
            Assert.Equal(7, healthDoc.RootElement.GetProperty("totalAbnormal").GetInt32());
            Assert.Equal(1, healthDoc.RootElement.GetProperty("topExceptions").GetArrayLength());
            Assert.Equal(1, healthDoc.RootElement.GetProperty("topSlowRoutes").GetArrayLength());
            Assert.Equal(1, healthDoc.RootElement.GetProperty("topFailedAuthIps").GetArrayLength());
            Assert.Equal(1, healthDoc.RootElement.GetProperty("topFailedSystemEvents").GetArrayLength());
        }

        Assert.Contains("NpgsqlException", await tools.SearchExceptionLogsAsync(allowedUser, "Npgsql", null, null, null, null, 24, 10, CancellationToken.None));
        var accessOutbound = await tools.SearchAccessAndOutboundLogsAsync(allowedUser, "both", null, null, 1000, true, null, 24, 10, CancellationToken.None);
        Assert.Contains("/api/v1/users", accessOutbound);
        Assert.Contains("erp.internal", accessOutbound);

        var secAuth = await tools.SearchSecurityAndAuthLogsAsync(allowedUser, "all", "223.5.5.5", null, true, null, 24, 10, CancellationToken.None);
        Assert.Contains("INVALID_CREDENTIALS", secAuth);
        Assert.Contains("FORBIDDEN", secAuth);
        Assert.Contains("OpsAdmin", secAuth);

        var dataField = await tools.SearchDataAndFieldChangesAsync(allowedUser, "users", null, "u-99", "IsActive", null, null, null, 24, 10, CancellationToken.None);
        Assert.Contains("IsActive", dataField);
        Assert.Contains("false", dataField);

        var sysEvents = await tools.SearchSystemEventLogsAsync(allowedUser, SystemEventCategories.IntegrationEvent, null, SystemEventStatuses.Failed, null, null, 24, 10, CancellationToken.None);
        Assert.Contains("enterprise.user.created", sysEvents);

        var correlated = await tools.CorrelateLogsMultiDimAsync(allowedUser, traceId, null, null, null, 24, 40, CancellationToken.None);
        Assert.Contains("\"totalEvents\":9", correlated);
        Assert.Contains("enterprise.user.created", correlated);

        // 5. Context enricher handles ExceptionLog, SystemEventLog, and ClientIp
        var enricher = new LoggingAgentContextEnricher(db, allowedScope);
        Assert.True(enricher.CanHandle("ExceptionLog"));
        Assert.True(enricher.CanHandle("SystemEventLog"));
        Assert.True(enricher.CanHandle("ClientIp"));

        var exSnippet = await enricher.EnrichAsync(new AgentPageContext("logging", "/logging/exceptions", "ExceptionLog", exId.ToString("D")), allowedUser, CancellationToken.None);
        Assert.NotNull(exSnippet);
        Assert.Contains("NpgsqlException", exSnippet!.SummaryMarkdown);

        var sysSnippet = await enricher.EnrichAsync(new AgentPageContext("logging", "/logging/system-events", "SystemEventLog", sysEventId.ToString("D")), allowedUser, CancellationToken.None);
        Assert.NotNull(sysSnippet);
        Assert.Contains("enterprise.user.created", sysSnippet!.SummaryMarkdown);

        var ipSnippet = await enricher.EnrichAsync(new AgentPageContext("logging", "/logging/correlation", "ClientIp", "223.5.5.5"), allowedUser, CancellationToken.None);
        Assert.NotNull(ipSnippet);
        Assert.Contains("AuthFailures: 1", ipSnippet!.SummaryMarkdown);
    }
}
