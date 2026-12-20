using System.Linq.Expressions;
using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Common.Validation;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
#if INCLUDE_EXAMPLE_MODULES
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Validators;
#endif
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Persistence;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Validators;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using EnterpriseAdmin.Api.Modules.System.Entities;
using EnterpriseAdmin.Api.Modules.System.Services;
using EnterpriseAdmin.Api.Modules.System.Persistence;
using EnterpriseAdmin.Api.Modules.System.Validators;
using FluentValidation;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.UnitTests;

public sealed class BackendOptimizationTests
{
    private static AppDbContext CreateInMemoryDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"OptUnit_{Guid.NewGuid():N}")
            .Options);

    private static HybridCache CreateHybridCache()
    {
        var services = new ServiceCollection();
        services.AddMemoryCache();
        services.AddHybridCache();
        return services.BuildServiceProvider().GetRequiredService<HybridCache>();
    }

    private sealed class AllowAllAuthScope : IAuthorizationScopeService
    {
        private readonly UserAuthContext _user = new(
            Guid.NewGuid(), "admin", "Admin", null, null,
            [], [], []);

        private static readonly EffectiveDataScope AllScope =
            new(true, true, true, new HashSet<Guid>());

        public Task<UserAuthContext> GetCurrentUserContextAsync(Guid userId, CancellationToken ct) =>
            Task.FromResult(_user);

        public Task<EffectiveDataScope> RequirePermissionAndScopeAsync(
            PermissionScopeQuery query,
            CancellationToken ct) =>
            Task.FromResult(AllScope);

        public Task<(UserAuthContext Context, EffectiveDataScope Scope)> RequirePermissionWithContextAsync(
            PermissionScopeQuery query,
            CancellationToken ct) =>
            Task.FromResult((_user, AllScope));

        public Task<UserAuthContext> RequireAnyPermissionWithContextAsync(
            AnyPermissionQuery query,
            CancellationToken ct) =>
            Task.FromResult(_user);

        public IQueryable<T> ApplyUserScope<T>(
            IQueryable<T> query,
            Guid currentUserId,
            EffectiveDataScope scope,
            Expression<Func<T, Guid>> userIdSelector,
            Expression<Func<T, Guid?>> departmentIdSelector) =>
            query;

        public Task EnsureCanDelegateRolesAsync(UserAuthContext actor, IReadOnlyCollection<string> targetRoleNames, CancellationToken ct) =>
            Task.CompletedTask;

        public Task<IReadOnlyList<Guid>> FindAuthorizedUsersAsync(
            AuthorizedUsersQuery query,
            CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Guid>>([query.OwnerId]);
    }

    private sealed class NoopAuditWriter : IAuditWriter
    {
        public bool HasRecordedDenial => false;
        public void Stage(AuditEventCommand command) { }
        public Task WriteImmediateAsync(AuditEventCommand command, CancellationToken ct = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task DictionaryService_CachesListAndInvalidatesOnCreate()
    {
        await using var db = CreateInMemoryDb();
        var cache = CreateHybridCache();
        var service = new DictionaryService(db, new AllowAllAuthScope(), new NoopAuditWriter(), cache: cache);

        db.DictionaryTypes.Add(new DictionaryType
        {
            Id = Guid.NewGuid(),
            Code = "cat",
            Name = "Initial",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var first = await service.ListAsync(CancellationToken.None);
        Assert.Single(first);

        // Mutate DB directly without invalidating cache: cached list remains 1
        db.DictionaryTypes.Add(new DictionaryType
        {
            Id = Guid.NewGuid(),
            Code = "direct",
            Name = "Direct",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow,
            UpdatedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var cached = await service.ListAsync(CancellationToken.None);
        Assert.Single(cached);

        // Create via service invalidates cache tag
        await service.CreateAsync(new CreateDictionaryCommand(
            Guid.NewGuid(), "trace-1", new CreateDictionaryRequest("via_svc", "ViaSvc", null)), CancellationToken.None);
        var refreshed = await service.ListAsync(CancellationToken.None);
        Assert.Equal(3, refreshed.Count);
    }

    [Fact]
    public async Task SystemSettingsService_CachesPublicBrandAndInvalidatesExplicitly()
    {
        await using var db = CreateInMemoryDb();
        var cache = CreateHybridCache();
        var validator = new SystemSettingValidator([
            new SettingDefinition(
                SystemSettingValidator.SiteName,
                "企业后台管理框架",
                "string",
                "Site name",
                v => v.Trim(),
                "Invalid",
                SystemSettingValidator.GroupBrand,
                IsPublic: true)
        ]);
        var service = new SystemSettingsService(db, new AllowAllAuthScope(), new NoopAuditWriter(), validator, cache: cache);

        var initial = await service.GetPublicBrandAsync(CancellationToken.None);
        Assert.Equal("企业后台管理框架", initial.SiteName);

        db.SystemSettings.Add(new SystemSetting
        {
            Key = SystemSettingValidator.SiteName,
            Value = "New Brand",
            Description = "Site name",
            UpdatedAtUtc = DateTime.UtcNow,
            UpdatedById = Guid.NewGuid()
        });
        await db.SaveChangesAsync();

        // Still cached
        var cached = await service.GetPublicBrandAsync(CancellationToken.None);
        Assert.Equal("企业后台管理框架", cached.SiteName);

        await service.InvalidatePublicBrandCacheAsync(CancellationToken.None);
        var refreshed = await service.GetPublicBrandAsync(CancellationToken.None);
        Assert.Equal("New Brand", refreshed.SiteName);
    }

    [Fact]
    public async Task SystemBrandFileAccess_UsesTheJobsAdapterForActiveLinksAndContent()
    {
        await using var db = CreateInMemoryDb();
        var now = new DateTime(2026, 12, 19, 12, 0, 0, DateTimeKind.Utc);
        var ownerId = Guid.NewGuid();
        var fileId = Guid.NewGuid();
        var logo = new StoredFile
        {
            Id = fileId,
            StorageKey = "brand/logo.png",
            OriginalFileName = "logo.png",
            ContentType = "image/png",
            SizeBytes = 12,
            OwnerId = ownerId,
            Purpose = SystemSettingValidator.BrandLogoPurpose,
            Status = "Active",
            CreatedAtUtc = now
        };
        db.Files.Add(logo);
        db.FileLinks.Add(new FileLink
        {
            Id = Guid.NewGuid(),
            FileId = fileId,
            ResourceType = SystemSettingValidator.BrandLogoResourceType,
            ResourceId = SystemSettingValidator.BrandLogoResourceId.ToString(),
            Purpose = SystemSettingValidator.BrandLogoPurpose,
            CreatedById = ownerId,
            CreatedAtUtc = now
        });
        db.SystemSettings.Add(new SystemSetting
        {
            Key = SystemSettingValidator.SiteLogoFileId,
            Value = fileId.ToString(),
            Description = "Brand logo",
            UpdatedAtUtc = now,
            UpdatedById = ownerId,
            RowVersion = Guid.NewGuid()
        });
        await db.SaveChangesAsync();

        var storage = new InMemoryBrandFileStorage([1, 2, 3, 4]);
        var validator = new SystemSettingValidator([]);
        var access = new EfSystemBrandFileAccess(db, storage);
        var settings = new SystemSettingsService(
            db,
            new AllowAllAuthScope(),
            new NoopAuditWriter(),
            validator,
            fileStorage: storage,
            brandFileAccess: access);

        var brand = await settings.GetPublicBrandAsync(CancellationToken.None);
        Assert.True(brand.HasCustomLogo);
        Assert.Equal($"/api/v1/settings/brand-logo?v={db.SystemSettings.Single().RowVersion:N}", brand.LogoUrl);

        var (stream, contentType) = await settings.OpenPublishedBrandLogoAsync(CancellationToken.None);
        await using (stream)
        {
            Assert.Equal("image/png", contentType);
            Assert.Equal(4, stream.Length);
        }
    }

    [Fact]
    public async Task SystemSettingAdminService_UpdatesRegisteredValuesAndReturnsResolvedSettings()
    {
        await using var db = CreateInMemoryDb();
        var validator = new SystemSettingValidator([
            new SettingDefinition(
                SystemSettingValidator.SiteName,
                "Default name",
                "string",
                "Site name",
                value => value.Trim(),
                "Invalid",
                SystemSettingValidator.GroupBrand,
                IsPublic: true)
        ]);
        var publicSettings = new SystemSettingsService(db, new AllowAllAuthScope(), new NoopAuditWriter(), validator);
        var admin = new SystemSettingAdminService(
            db,
            new AllowAllAuthScope(),
            new NoopAuditWriter(),
            validator,
            publicSettings,
            TimeProvider.System,
            new EfSystemSettingsReader(db, validator));
        var userId = Guid.NewGuid();

        var updated = await admin.UpdateAsync(new UpdateSettingsCommand(
            userId,
            new UpdateSettingsRequest(
                new Dictionary<string, string> { [SystemSettingValidator.SiteName] = "  Updated name  " },
                new Dictionary<string, string?> { [SystemSettingValidator.SiteName] = null }),
            "trace-settings"), CancellationToken.None);

        var setting = Assert.Single(updated);
        Assert.Equal("Updated name", setting.Value);
        Assert.NotNull(setting.RowVersion);
        Assert.Equal(userId, (await db.SystemSettings.SingleAsync()).UpdatedById);
    }

    [Fact]
    public void RequestValidators_EnforceCrossFieldAndTrimmedRules()
    {
        var createDict = new CreateDictionaryRequestValidator();
        Assert.False(createDict.Validate(new CreateDictionaryRequest("  ", "Name", null)).IsValid);

        var createPos = new CreatePositionRequestValidator();
        Assert.False(createPos.Validate(new CreatePositionRequest("DEV", "Dev", null, Guid.Empty, -1)).IsValid);

#if INCLUDE_EXAMPLE_MODULES
        var createExpense = new CreateExpenseRequestValidator();
        Assert.False(createExpense.Validate(new CreateExpenseRequest("10.00", "CNY", "a")).IsValid);
#endif
    }

    [Fact]
    public void OpenApiStringEnumAttribute_ExtractsEnumAndLiteralValues()
    {
        var jobStatuses = new OpenApiStringEnumAttribute(typeof(BackgroundJobStatus));
        Assert.Equal(["Pending", "Running", "Succeeded", "Failed"], jobStatuses.Values);

#if INCLUDE_EXAMPLE_MODULES
        var fromEnum = new OpenApiStringEnumAttribute(typeof(ExpenseStatus));
        Assert.Equal(["Draft", "PendingApproval", "Approved", "Rejected", "Withdrawn"], fromEnum.Values);
#endif

        var fromLiterals = new OpenApiStringEnumAttribute("CNY", "USD", "EUR");
        Assert.Equal(["CNY", "USD", "EUR"], fromLiterals.Values);
    }

    private sealed class InMemoryBrandFileStorage(byte[] content) : IFileStorage
    {
        public long MaxUploadSizeBytes => 1024 * 1024;
        public string CreateKey(string extension) => $"brand/{Guid.NewGuid():N}{extension}";
        public Task WriteAsync(string storageKey, Stream stream, CancellationToken ct) => Task.CompletedTask;
        public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct) =>
            Task.FromResult<Stream?>(new MemoryStream(content, writable: false));
        public Task DeleteAsync(string storageKey, CancellationToken ct) => Task.CompletedTask;
    }
}
