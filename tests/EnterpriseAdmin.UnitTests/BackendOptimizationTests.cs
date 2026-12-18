using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Common.Validation;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
#if INCLUDE_EXAMPLE_MODULES
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Validators;
#endif
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Validators;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.Schedules.Dtos;
using EnterpriseAdmin.Api.Modules.Schedules.Entities;
using EnterpriseAdmin.Api.Modules.Schedules.Validators;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Dtos;
using EnterpriseAdmin.Api.Modules.System.Entities;
using EnterpriseAdmin.Api.Modules.System.Services;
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

        public Task<EffectiveDataScope> RequirePermissionAndScopeAsync(Guid userId, string permissionCode, CancellationToken ct) =>
            Task.FromResult(AllScope);

        public Task<(UserAuthContext Context, EffectiveDataScope Scope)> RequirePermissionWithContextAsync(
            Guid userId, string permissionCode, CancellationToken ct) =>
            Task.FromResult((_user, AllScope));

        public Task<UserAuthContext> RequireAnyPermissionWithContextAsync(
            Guid userId, IReadOnlyCollection<string> permissionCodes, CancellationToken ct) =>
            Task.FromResult(_user);

        public IQueryable<ApplicationUser> ApplyUserScope(IQueryable<ApplicationUser> query, Guid currentUserId, EffectiveDataScope scope) =>
            query;

        public Task<IReadOnlyList<Guid>> FindAuthorizedUsersAsync(
            string permissionCode, Guid ownerId, Guid departmentId,
            IReadOnlyList<DepartmentLink> departments, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Guid>>([ownerId]);
    }

    private sealed class NoopAuditWriter : IAuditWriter
    {
        public bool HasRecordedDenial => false;
        public void Stage(Guid? actorId, string actorName, string action, string resourceType, string? resourceId,
            string outcome, string traceId, IDictionary<string, object?>? metadata = null) { }
        public Task WriteImmediateAsync(Guid? actorId, string actorName, string action, string resourceType,
            string? resourceId, string outcome, string traceId, IDictionary<string, object?>? metadata = null,
            CancellationToken ct = default) => Task.CompletedTask;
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
        await service.CreateAsync(Guid.NewGuid(), "trace-1", new CreateDictionaryRequest("via_svc", "ViaSvc", null), CancellationToken.None);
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
    public async Task FluentValidationActionFilter_ReturnsCamelCaseValidationProblem_OnInvalidArgument()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IValidator<SchedulePreviewRequest>, SchedulePreviewRequestValidator>();
        var sp = services.BuildServiceProvider();

        var httpContext = new DefaultHttpContext
        {
            RequestServices = sp,
            TraceIdentifier = "trace-fv-1"
        };
        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        var executingContext = new ActionExecutingContext(
            actionContext,
            [],
            new Dictionary<string, object?>
            {
                ["request"] = new SchedulePreviewRequest("OneShot", null, null, "", 5, null)
            },
            controller: new object());

        var nextCalled = false;
        var filter = new FluentValidationActionFilter();
        await filter.OnActionExecutionAsync(executingContext, () =>
        {
            nextCalled = true;
            return Task.FromResult(new ActionExecutedContext(actionContext, [], new object()));
        });

        Assert.False(nextCalled);
        var badRequest = Assert.IsType<BadRequestObjectResult>(executingContext.Result);
        var problem = Assert.IsType<ProblemDetails>(badRequest.Value);
        Assert.Equal("VALIDATION_ERROR", problem.Extensions["code"]);
        var errors = Assert.IsAssignableFrom<IDictionary<string, string[]>>(problem.Extensions["errors"]);
        Assert.True(errors.ContainsKey("oneShotAtUtc"));
        Assert.True(errors.ContainsKey("timezone"));
    }

    [Fact]
    public void RequestValidators_EnforceCrossFieldAndTrimmedRules()
    {
        var createSchedule = new CreateScheduleRequestValidator();
        Assert.False(createSchedule.Validate(new CreateScheduleRequest(" ", "job", null, null, "Cron", null, null, "UTC", null, null, null)).IsValid);
        Assert.True(createSchedule.Validate(new CreateScheduleRequest("Nightly", "job", null, null, "Cron", "0 2 * * *", null, "UTC", null, "Skip", "CoalesceOnce")).IsValid);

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
        var scheduleStatuses = new OpenApiStringEnumAttribute(typeof(ScheduleStatus));
        Assert.Equal(["Active", "Paused", "Completed", "Expired"], scheduleStatuses.Values);

#if INCLUDE_EXAMPLE_MODULES
        var fromEnum = new OpenApiStringEnumAttribute(typeof(ExpenseStatus));
        Assert.Equal(["Draft", "PendingApproval", "Approved", "Rejected", "Withdrawn"], fromEnum.Values);
#endif

        var fromLiterals = new OpenApiStringEnumAttribute("CNY", "USD", "EUR");
        Assert.Equal(["CNY", "USD", "EUR"], fromLiterals.Values);
    }
}
