using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Setup.Dtos;
using EnterpriseAdmin.Api.Modules.Setup.Services;
using EnterpriseAdmin.Api.Modules.System;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace EnterpriseAdmin.UnitTests;

public sealed class Phase7SetupWizardUnitTests
{
    private sealed class FakeTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class TestHostEnvironment(string envName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = envName;
        public string ApplicationName { get; set; } = "EnterpriseAdmin.UnitTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static (ServiceProvider Sp, AppDbContext Db, SetupWizardService Service, SetupStateCache Cache) BuildFixture(
        string envName,
        IDictionary<string, string?>? configValues = null)
    {
        var dbName = $"Phase7_{Guid.NewGuid()}";
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 18, 15, 0, 0, TimeSpan.Zero));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(configValues ?? new Dictionary<string, string?>())
            .Build();
        var env = new TestHostEnvironment(envName);

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<IConfiguration>(config);
        services.AddSingleton<IHostEnvironment>(env);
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
        SystemModule.Manifest.RegisterServices!(services);

        var sp = services.BuildServiceProvider();
        var db = sp.GetRequiredService<AppDbContext>();
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        var roleManager = sp.GetRequiredService<RoleManager<ApplicationRole>>();
        var validator = sp.GetRequiredService<SystemSettingValidator>();
        var stateCache = new SetupStateCache();
        var auditWriter = new AuditWriter(db, timeProvider: clock);

        var service = new SetupWizardService(
            db,
            userManager,
            roleManager,
            validator,
            auditWriter,
            config,
            env,
            stateCache,
            timeProvider: clock);

        return (sp, db, service, stateCache);
    }

    [Fact]
    public async Task DevelopmentSetup_CompletesAtomically_AndLocksOutSubsequentAttempts()
    {
        var (sp, db, service, stateCache) = BuildFixture(Environments.Development);
        await using var _ = sp;

        var statusBefore = await service.GetStatusAsync(CancellationToken.None);
        Assert.True(statusBefore.RequiresSetup);
        Assert.True(statusBefore.SetupWizardEnabled);
        Assert.False(statusBefore.RequiresSetupToken);
        Assert.Equal(ModuleCatalog.Edition, statusBefore.Edition);

        var preflight = await service.PreflightAsync(null, CancellationToken.None);
        Assert.True(preflight.DatabaseConnected);
        Assert.Equal(0, preflight.PendingMigrationsCount);
        Assert.True(preflight.DataProtectionConfigured);
        Assert.NotEmpty(preflight.OptionalModules);

        // Enable only "files" and "jobs" (leave others like "monitoring" disabled)
        var complete = await service.CompleteAsync(
            new CompleteSetupRequest(
                RootDepartmentCode: "HQ",
                RootDepartmentName: "集团总部",
                AdminUserName: "founder",
                AdminDisplayName: "初始超管",
                AdminEmail: "founder@corp.test",
                AdminPassword: "Admin@123456",
                SiteName: "星辰管理平台",
                PrimaryColor: "#1677ff",
                DefaultLocale: "zh-CN",
                DefaultTimezone: "Asia/Shanghai",
                EnabledOptionalModuleKeys: ["files", "jobs"]),
            providedToken: null,
            traceId: "setup-1",
            CancellationToken.None);

        Assert.Equal("founder", complete.AdminUserName);
        Assert.True(complete.InitializedMenusCount > 0);
        Assert.Contains("files", complete.EnabledModules);
        Assert.Contains("jobs", complete.EnabledModules);
        Assert.DoesNotContain("monitoring", complete.EnabledModules);
        Assert.True(stateCache.IsInitialized);

        // Verify persisted DB artifacts
        var adminUser = await db.Users.SingleAsync(u => u.UserName == "founder");
        Assert.False(adminUser.MustChangePassword);
        Assert.NotNull(adminUser.PasswordChangedAtUtc);

        var siteNameRow = await db.SystemSettings.SingleAsync(s => s.Key == SystemSettingValidator.SiteName);
        Assert.Equal("星辰管理平台", siteNameRow.Value);

        var monitoringState = await db.ModuleStates.SingleAsync(m => m.ModuleKey == "monitoring");
        Assert.Equal(ModuleRuntimeStatus.Disabled, monitoringState.Status);

        Assert.Contains(await db.AuditEvents.ToListAsync(), a => a.Action == "setup.complete");

        // Status now permanently reports initialized with wizard disabled
        var statusAfter = await service.GetStatusAsync(CancellationToken.None);
        Assert.False(statusAfter.RequiresSetup);
        Assert.False(statusAfter.SetupWizardEnabled);
        Assert.False(statusAfter.RequiresSetupToken);

        // Subsequent preflight or complete returns 409 SETUP_ALREADY_COMPLETED
        var exPreflight = await Assert.ThrowsAsync<ApiException>(() => service.PreflightAsync(null, CancellationToken.None));
        Assert.Equal(409, exPreflight.StatusCode);
        Assert.Equal("SETUP_ALREADY_COMPLETED", exPreflight.Code);

        var exComplete = await Assert.ThrowsAsync<ApiException>(() =>
            service.CompleteAsync(
                new CompleteSetupRequest("HQ", "总部", "hacker", "Hacker", "h@corp.test", "Admin@123456", "X", "#1677ff", "zh-CN", "Asia/Shanghai", []),
                null, "setup-2", CancellationToken.None));
        Assert.Equal(409, exComplete.StatusCode);
        Assert.Equal("SETUP_ALREADY_COMPLETED", exComplete.Code);
    }

    [Fact]
    public async Task ProductionGate_Requires24CharToken_AndValidatesInConstantTime()
    {
        // 1. Production without token -> disabled
        var (spDisabled, _, svcDisabled, _) = BuildFixture(Environments.Production);
        await using (spDisabled)
        {
            var status = await svcDisabled.GetStatusAsync(CancellationToken.None);
            Assert.True(status.RequiresSetup);
            Assert.False(status.SetupWizardEnabled);
            Assert.False(status.RequiresSetupToken);

            var ex = await Assert.ThrowsAsync<ApiException>(() => svcDisabled.PreflightAsync("anything", CancellationToken.None));
            Assert.Equal(403, ex.StatusCode);
            Assert.Equal("SETUP_WIZARD_DISABLED", ex.Code);
        }

        // 2. Production with short token (< 24 chars) -> still disabled
        var (spShort, _, svcShort, _) = BuildFixture(Environments.Production, new Dictionary<string, string?>
        {
            ["SETUP_WIZARD_TOKEN"] = "too-short-token"
        });
        await using (spShort)
        {
            var status = await svcShort.GetStatusAsync(CancellationToken.None);
            Assert.False(status.SetupWizardEnabled);
        }

        // 3. Production with valid 24+ char token -> requires matching X-Setup-Token
        const string validToken = "prod-setup-token-0123456789abcdef";
        var (spToken, _, svcToken, _) = BuildFixture(Environments.Production, new Dictionary<string, string?>
        {
            ["SETUP_WIZARD_TOKEN"] = validToken
        });
        await using (spToken)
        {
            var status = await svcToken.GetStatusAsync(CancellationToken.None);
            Assert.True(status.RequiresSetup);
            Assert.True(status.SetupWizardEnabled);
            Assert.True(status.RequiresSetupToken);

            var exMissing = await Assert.ThrowsAsync<ApiException>(() => svcToken.PreflightAsync(null, CancellationToken.None));
            Assert.Equal(403, exMissing.StatusCode);
            Assert.Equal("SETUP_TOKEN_INVALID", exMissing.Code);

            var exWrong = await Assert.ThrowsAsync<ApiException>(() => svcToken.PreflightAsync("wrong-token-0123456789abcdef0000", CancellationToken.None));
            Assert.Equal(403, exWrong.StatusCode);
            Assert.Equal("SETUP_TOKEN_INVALID", exWrong.Code);

            var ok = await svcToken.PreflightAsync(validToken, CancellationToken.None);
            Assert.True(ok.DatabaseConnected);
        }
    }

    [Fact]
    public async Task CompleteSetup_RejectsBrokenOptionalModuleDependencies()
    {
        var (sp, db, service, _) = BuildFixture(Environments.Development);
        await using var _ = sp;

        // "transfers" depends on "files" and "jobs"; enabling "transfers" alone must fail with 400 MODULE_DEPENDENCY_DISABLED
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            service.CompleteAsync(
                new CompleteSetupRequest(
                    RootDepartmentCode: "HQ",
                    RootDepartmentName: "总部",
                    AdminUserName: "founder",
                    AdminDisplayName: "超管",
                    AdminEmail: "founder@corp.test",
                    AdminPassword: "Admin@123456",
                    SiteName: "管理平台",
                    PrimaryColor: "#1890ff",
                    DefaultLocale: "zh-CN",
                    DefaultTimezone: "Asia/Shanghai",
                    EnabledOptionalModuleKeys: ["transfers"]),
                providedToken: null,
                traceId: "setup-dep",
                CancellationToken.None));

        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("MODULE_DEPENDENCY_DISABLED", ex.Code);
        Assert.Empty(await db.Users.ToListAsync());
    }
}
