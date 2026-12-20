using System.ComponentModel.DataAnnotations;
using System.Linq.Expressions;
using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Extensions;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.CacheManagement.Dtos;
using EnterpriseAdmin.Api.Modules.CacheManagement.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System;
using EnterpriseAdmin.Api.Modules.System.Entities;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace EnterpriseAdmin.UnitTests;

public sealed class CacheManagementUnitTests
{
    private static readonly string[] ExpectedRegionKeys =
    [
        "auth.departments",
        "auth.menus",
        "auth.modules",
        "auth.roles",
        "auth.sessions",
        "auth.users",
        "system.dictionaries",
        "system.public-brand",
        "system.security-policy",
    ];

    private sealed class RecordingAuditWriter : IAuditWriter
    {
        public List<(Guid? ActorId, string ActorName, string Action, string ResourceType, string? ResourceId, string Outcome, IDictionary<string, object?>? Metadata)> ImmediateEvents { get; } = [];
        public bool HasRecordedDenial => false;

        public void Stage(AuditEventCommand command) { }

        public Task WriteImmediateAsync(AuditEventCommand command, CancellationToken ct = default)
        {
            ImmediateEvents.Add((command.ActorId, command.ActorName, command.Action, command.ResourceType,
                command.ResourceId, command.Outcome, command.Metadata));
            return Task.CompletedTask;
        }
    }

    private sealed class PermissionFilteringAuthScope(IReadOnlySet<string> grantedPermissions) : IAuthorizationScopeService
    {
        public Guid ActorId { get; } = Guid.NewGuid();

        private UserAuthContext BuildContext() => new(
            ActorId,
            "cache.admin",
            "Cache Admin",
            null,
            null,
            ["SystemAdmin"],
            grantedPermissions.Select(code => new GrantRule(code, DataScopeType.Company, false, [])).ToList(),
            []);

        public Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult(BuildContext());

        public Task<EffectiveDataScope> RequirePermissionAndScopeAsync(
            PermissionScopeQuery query,
            CancellationToken ct)
        {
            if (!grantedPermissions.Contains(query.PermissionCode))
            {
                throw ApiException.Forbidden("PERMISSION_DENIED", $"缺少操作权限：{query.PermissionCode}");
            }

            return Task.FromResult(new EffectiveDataScope(true, true, true, new HashSet<Guid>()));
        }

        public async Task<(UserAuthContext Context, EffectiveDataScope Scope)> RequirePermissionWithContextAsync(
            PermissionScopeQuery query,
            CancellationToken ct)
        {
            var scope = await RequirePermissionAndScopeAsync(query, ct);
            return (BuildContext(), scope);
        }

        public Task<UserAuthContext> RequireAnyPermissionWithContextAsync(
            AnyPermissionQuery query,
            CancellationToken ct)
        {
            if (!query.PermissionCodes.Any(grantedPermissions.Contains))
            {
                throw ApiException.Forbidden("PERMISSION_DENIED", "缺少操作权限");
            }

            return Task.FromResult(BuildContext());
        }

        public IQueryable<T> ApplyUserScope<T>(
            IQueryable<T> query,
            Guid currentUserId,
            EffectiveDataScope scope,
            Expression<Func<T, Guid>> userIdSelector,
            Expression<Func<T, Guid?>> departmentIdSelector) => query;

        public Task EnsureCanDelegateRolesAsync(UserAuthContext actor, IReadOnlyCollection<string> targetRoleNames, CancellationToken ct) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<Guid>> FindAuthorizedUsersAsync(
            AuthorizedUsersQuery query,
            CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Guid>>([]);
    }

    private static ServiceProvider BuildCacheServiceProvider(
        string dbName,
        IReadOnlySet<string>? permissions = null,
        RecordingAuditWriter? auditWriter = null,
        FakeTimeProvider? clock = null)
    {
        var granted = permissions ?? new HashSet<string>(StringComparer.Ordinal)
        {
            SystemModule.CacheRead,
            SystemModule.CacheManage,
        };
        var recorder = auditWriter ?? new RecordingAuditWriter();
        var time = clock ?? new FakeTimeProvider(new DateTimeOffset(2026, 12, 18, 10, 0, 0, TimeSpan.Zero));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cache:Provider"] = "InMemory",
                ["Cache:MemorySizeLimitMb"] = "64",
                ["Cache:DefaultExpirationMinutes"] = "5",
                ["Cache:RegionExpirations:system.dictionaries"] = "12",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment());
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<TimeProvider>(time);
        services.AddSingleton<AppMetrics>();
        services.AddOptions<CacheOptions>().Bind(config.GetSection(CacheOptions.SectionName));
        services.AddMemoryCache(options =>
        {
            options.SizeLimit = 64L * 1024 * 1024;
            options.TrackStatistics = true;
        });
        services.AddHybridCache(options => options.DefaultEntryOptions = new HybridCacheEntryOptions
        {
            LocalCacheExpiration = TimeSpan.FromMinutes(5),
            Flags = HybridCacheEntryFlags.DisableDistributedCache
        });

        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddEnterpriseAdminModules();

        services.AddSingleton<ICacheTelemetryTracker, CacheTelemetryTracker>();
        services.AddSingleton<IAppCache, HybridAppCache>();
        services.AddSingleton<AuthCache>();
        services.AddSingleton<IAuthCacheInvalidator>(sp => sp.GetRequiredService<AuthCache>());
        services.AddSingleton<IAuthCacheDiagnostics>(sp => sp.GetRequiredService<AuthCache>());
        services.AddSingleton<ICacheBackendDiagnostics, InMemoryCacheBackendDiagnostics>();
        services.AddSingleton<ICacheRegionRegistry, CacheRegionRegistry>();
        services.AddSingleton(recorder);
        services.AddScoped<IAuditWriter>(_ => recorder);
        services.AddScoped<IAuthorizationScopeService>(_ => new PermissionFilteringAuthScope(granted));
        services.AddScoped<AuthorizationScopeService>(sp =>
            new AuthorizationScopeService(sp.GetRequiredService<AppDbContext>(), sp.GetRequiredService<AuthCache>()));

        return services.BuildServiceProvider();
    }

    [Fact]
    public void CacheOptions_Validate_RejectsUnsupportedProviderAndOutOfRangeValues()
    {
        var valid = new CacheOptions
        {
            Provider = "InMemory",
            MemorySizeLimitMb = 128,
            DefaultExpirationMinutes = 5,
            RegionExpirations = new Dictionary<string, int>(StringComparer.Ordinal) { ["system.dictionaries"] = 15 }
        };
        Assert.Empty(valid.Validate(new ValidationContext(valid)));
        Assert.Equal(TimeSpan.FromMinutes(15), valid.ResolveExpiration("system.dictionaries"));
        Assert.Equal(TimeSpan.FromMinutes(5), valid.ResolveExpiration("auth.menus"));

        var invalidProvider = new CacheOptions { Provider = "HybridRedis" };
        Assert.NotEmpty(invalidProvider.Validate(new ValidationContext(invalidProvider)));

        var invalidRegion = new CacheOptions
        {
            RegionExpirations = new Dictionary<string, int>(StringComparer.Ordinal) { ["auth.users"] = 2000 }
        };
        Assert.NotEmpty(invalidRegion.Validate(new ValidationContext(invalidRegion)));
    }

    [Fact]
    public async Task AllSevenRegionsAreRegistered_AndOverviewReflectsTelemetryAndAuthDiagnostics()
    {
        await using var sp = BuildCacheServiceProvider($"CacheUnit_{Guid.NewGuid():N}");
        using var scope = sp.CreateScope();
        var registry = scope.ServiceProvider.GetRequiredService<ICacheRegionRegistry>();
        Assert.Equal(ExpectedRegionKeys, registry.All.Select(r => r.Descriptor.Key).OrderBy(k => k, StringComparer.Ordinal));

        var appCache = scope.ServiceProvider.GetRequiredService<IAppCache>();
        var callCount = 0;
        var v1 = await appCache.GetOrCreateAsync("system.dictionaries", "unit:k1", _ =>
        {
            callCount++;
            return ValueTask.FromResult("value-1");
        }, ["unit:tag"]);
        var v2 = await appCache.GetOrCreateAsync("system.dictionaries", "unit:k1", _ =>
        {
            callCount++;
            return ValueTask.FromResult("value-2");
        }, ["unit:tag"]);

        Assert.Equal("value-1", v1);
        Assert.Equal("value-1", v2);
        Assert.Equal(1, callCount);

        var service = scope.ServiceProvider.GetRequiredService<CacheManagementService>();
        var overview = await service.GetOverviewAsync(Guid.NewGuid(), CancellationToken.None);

        Assert.Equal("InMemory", overview.Backend.Provider);
        Assert.False(overview.Backend.IsDistributed);
        Assert.Equal(64, overview.Backend.MemorySizeLimitMb);
        Assert.Equal(9, overview.Regions.Count);

        var dictRegion = overview.Regions.Single(r => r.Key == "system.dictionaries");
        Assert.Equal(12, dictRegion.ExpirationMinutes);
        Assert.Equal(1, dictRegion.Hits);
        Assert.Equal(1, dictRegion.Misses);
        Assert.Equal(50d, dictRegion.HitRatioPercent);
    }

    [Fact]
    public async Task Preview_BlocksSensitiveAuthRegions_AndReturnsSanitizedPublicSummaries()
    {
        var dbName = $"CachePreview_{Guid.NewGuid():N}";
        await using var sp = BuildCacheServiceProvider(dbName);
        using (var seedScope = sp.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.Departments.Add(new Department
            {
                Id = Guid.NewGuid(),
                Code = "HQ",
                Name = "总部",
                IsActive = true,
                SortOrder = 1,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });
            db.DictionaryTypes.Add(new DictionaryType
            {
                Id = Guid.NewGuid(),
                Code = "expense_category",
                Name = "报销类别",
                IsActive = true,
                CreatedAtUtc = DateTime.UtcNow,
                UpdatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        using var scope = sp.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<CacheManagementService>();

        var usersErr = await Assert.ThrowsAsync<ApiException>(() =>
            service.PreviewRegionAsync(new CacheRegionCommand(Guid.NewGuid(), "auth.users"), CancellationToken.None));
        Assert.Equal("CACHE_PREVIEW_NOT_SUPPORTED", usersErr.Code);

        var rolesErr = await Assert.ThrowsAsync<ApiException>(() =>
            service.PreviewRegionAsync(new CacheRegionCommand(Guid.NewGuid(), "auth.roles"), CancellationToken.None));
        Assert.Equal("CACHE_PREVIEW_NOT_SUPPORTED", rolesErr.Code);

        var sessionsErr = await Assert.ThrowsAsync<ApiException>(() =>
            service.PreviewRegionAsync(new CacheRegionCommand(Guid.NewGuid(), "auth.sessions"), CancellationToken.None));
        Assert.Equal("CACHE_PREVIEW_NOT_SUPPORTED", sessionsErr.Code);

        var missingErr = await Assert.ThrowsAsync<ApiException>(() =>
            service.PreviewRegionAsync(new CacheRegionCommand(Guid.NewGuid(), "nonexistent.region"), CancellationToken.None));
        Assert.Equal("CACHE_REGION_NOT_FOUND", missingErr.Code);

        foreach (var publicKey in new[] { "auth.departments", "auth.menus", "auth.modules", "system.dictionaries", "system.public-brand", "system.security-policy" })
        {
            var preview = await service.PreviewRegionAsync(new CacheRegionCommand(Guid.NewGuid(), publicKey), CancellationToken.None);
            Assert.Equal(publicKey, preview.RegionKey);
            Assert.NotEmpty(preview.Summary);
            Assert.DoesNotContain(preview.Items, i =>
                i.Key.Contains("SecurityStamp", StringComparison.OrdinalIgnoreCase)
                || i.Key.Contains("Password", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task EvictTarget_Warmup_AndEvictAll_ValidateInputs_IncrementGeneration_AndWriteAudit()
    {
        var audit = new RecordingAuditWriter();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 18, 12, 30, 0, TimeSpan.Zero));
        await using var sp = BuildCacheServiceProvider($"CacheOps_{Guid.NewGuid():N}", auditWriter: audit, clock: clock);
        using var scope = sp.CreateScope();

        var service = scope.ServiceProvider.GetRequiredService<CacheManagementService>();
        var authCache = scope.ServiceProvider.GetRequiredService<AuthCache>();
        var genBefore = authCache.Generation;

        var badGuid = await Assert.ThrowsAsync<ApiException>(() =>
            service.EvictTargetAsync(new EvictCacheTargetCommand(Guid.NewGuid(), "auth.users", new EvictCacheTargetRequest("not-a-guid"), "trace-1"), CancellationToken.None));
        Assert.Equal("CACHE_TARGET_INVALID", badGuid.Code);

        var unsupportedTarget = await Assert.ThrowsAsync<ApiException>(() =>
            service.EvictTargetAsync(new EvictCacheTargetCommand(Guid.NewGuid(), "auth.menus", new EvictCacheTargetRequest("anything"), "trace-2"), CancellationToken.None));
        Assert.Equal("CACHE_TARGET_EVICTION_NOT_SUPPORTED", unsupportedTarget.Code);

        var unsupportedWarmup = await Assert.ThrowsAsync<ApiException>(() =>
            service.WarmupRegionAsync(new CacheRegionCommand(Guid.NewGuid(), "auth.users", "trace-3"), CancellationToken.None));
        Assert.Equal("CACHE_WARMUP_NOT_SUPPORTED", unsupportedWarmup.Code);

        var targetUserId = Guid.NewGuid().ToString();
        var targetResult = await service.EvictTargetAsync(new EvictCacheTargetCommand(
            Guid.NewGuid(), "auth.users", new EvictCacheTargetRequest(targetUserId), "trace-4"), CancellationToken.None);
        Assert.Equal("evict_target", targetResult.Operation);
        Assert.Equal(targetUserId, targetResult.TargetId);
        Assert.True(authCache.Generation > genBefore);

        var warmupAllResult = await service.WarmupAllAsync(new CacheOperationCommand(Guid.NewGuid(), "trace-5"), CancellationToken.None);
        Assert.Equal("warmup_all", warmupAllResult.Operation);
        Assert.Equal(6, warmupAllResult.AffectedRegions.Count);

        var genBeforeEvictAll = authCache.Generation;
        var evictAllResult = await service.EvictAllAsync(new CacheOperationCommand(Guid.NewGuid(), "trace-6"), CancellationToken.None);
        Assert.Equal("evict_all", evictAllResult.Operation);
        Assert.Equal(9, evictAllResult.AffectedRegions.Count);
        Assert.True(authCache.Generation > genBeforeEvictAll);

        Assert.Contains(audit.ImmediateEvents, e => e.Action == "cache.evict_target");
        Assert.Contains(audit.ImmediateEvents, e => e.Action == "cache.warmup_all");
        Assert.Contains(audit.ImmediateEvents, e => e.Action == "cache.evict_all");
    }

    [Fact]
    public async Task UnauthorizedAndReadOnlyUsers_AreRejectedWith403()
    {
        var readOnlyPerms = new HashSet<string>(StringComparer.Ordinal) { SystemModule.CacheRead };
        await using var sp = BuildCacheServiceProvider($"CacheAuth_{Guid.NewGuid():N}", permissions: readOnlyPerms);
        using var scope = sp.CreateScope();

        var service = scope.ServiceProvider.GetRequiredService<CacheManagementService>();

        var overview = await service.GetOverviewAsync(Guid.NewGuid(), CancellationToken.None);
        Assert.Equal(9, overview.Regions.Count);

        var forbidden = await Assert.ThrowsAsync<ApiException>(() =>
            service.EvictAllAsync(new CacheOperationCommand(Guid.NewGuid(), "trace-denied"), CancellationToken.None));
        Assert.Equal("PERMISSION_DENIED", forbidden.Code);

        var noPermsSp = BuildCacheServiceProvider($"CacheNoPerm_{Guid.NewGuid():N}", permissions: new HashSet<string>(StringComparer.Ordinal));
        using var noPermScope = noPermsSp.CreateScope();
        var deniedService = noPermScope.ServiceProvider.GetRequiredService<CacheManagementService>();
        var readDenied = await Assert.ThrowsAsync<ApiException>(() =>
            deniedService.GetOverviewAsync(Guid.NewGuid(), CancellationToken.None));
        Assert.Equal("PERMISSION_DENIED", readDenied.Code);
    }

    [Fact]
    public void SystemAdminBootstrapIncludesCacheAndAuditPermissions()
    {
        Assert.Contains(SystemModule.CacheRead, ProductionAdminBootstrap.SystemAdminPermissions);
        Assert.Contains(SystemModule.CacheManage, ProductionAdminBootstrap.SystemAdminPermissions);
        Assert.Contains("audit.read", ProductionAdminBootstrap.SystemAdminPermissions);
        Assert.Contains("monitoring.read", ProductionAdminBootstrap.SystemAdminPermissions);
        Assert.Contains("menu.cache", SystemModule.Manifest.BuiltInRoleMenus!["SYSTEMADMIN"]);
        Assert.Contains("btn.cache.manage", SystemModule.Manifest.BuiltInRoleMenus!["SYSTEMADMIN"]);
        Assert.False(PermissionCatalog.ByCode[SystemModule.CacheRead].SupportsDataScope);
        Assert.False(PermissionCatalog.ByCode[SystemModule.CacheManage].SupportsDataScope);
    }

    [Fact]
    public void CacheRegionRegistry_RejectsDuplicateRegionKeys()
    {
        var reg = new FakeRegion("dup.key");
        Assert.Throws<InvalidOperationException>(() => new CacheRegionRegistry([reg, reg]));
    }

    private sealed class FakeRegion(string key) : ICacheRegionRegistration
    {
        public CacheRegionDescriptor Descriptor { get; } = new(key, key, "system", key, key, key);
        public ValueTask EvictAllAsync(IServiceProvider services, CancellationToken ct) => ValueTask.CompletedTask;
    }

    private sealed class TestHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "EnterpriseAdmin.UnitTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
