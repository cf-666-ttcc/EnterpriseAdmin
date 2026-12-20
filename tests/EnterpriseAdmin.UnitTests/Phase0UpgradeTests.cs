using EnterpriseAdmin.Api.Modules.Organization.Services;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using System.Diagnostics;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Extensions;
using EnterpriseAdmin.Api.Common.Middleware;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Assets.Entities;
using EnterpriseAdmin.Api.Modules.Audit;
using EnterpriseAdmin.Api.Modules.Audit.Application;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Controllers;
using EnterpriseAdmin.Api.Modules.Audit.Persistence;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Controllers;
using EnterpriseAdmin.Api.Modules.Jobs.Dtos;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Services;
using EnterpriseAdmin.Api.Modules.System.Persistence;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Organization.Controllers;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace EnterpriseAdmin.UnitTests;

public sealed class Phase0UpgradeTests
{
    private static readonly JsonSerializerOptions CamelCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static AppDbContext CreateDb(string? dbName = null) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName ?? $"Phase0_{Guid.NewGuid()}")
            .Options);

    [Fact]
    public async Task DataScopeQueryableExtensions_EnforcesSelfRestrictedDepartmentIds_OnAssetsAndUsers()
    {
        await using var db = CreateDb();
        var userId = Guid.CreateVersion7();
        var otherUserId = Guid.CreateVersion7();
        var deptA = Guid.CreateVersion7();
        var deptB = Guid.CreateVersion7();
        var now = new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc);

        var ownDeptA = new AssetItem { Id = Guid.CreateVersion7(), AssetCode = "A-OWN", Name = "Own A", Category = "IT", DepartmentId = deptA, OwnerUserId = userId, RowVersion = Guid.NewGuid(), CreatedAtUtc = now, UpdatedAtUtc = now };
        var ownDeptB = new AssetItem { Id = Guid.CreateVersion7(), AssetCode = "B-OWN", Name = "Own B", Category = "IT", DepartmentId = deptB, OwnerUserId = userId, RowVersion = Guid.NewGuid(), CreatedAtUtc = now, UpdatedAtUtc = now };
        var otherDeptB = new AssetItem { Id = Guid.CreateVersion7(), AssetCode = "B-OTHER", Name = "Other B", Category = "IT", DepartmentId = deptB, OwnerUserId = otherUserId, RowVersion = Guid.NewGuid(), CreatedAtUtc = now, UpdatedAtUtc = now };
        db.Assets.AddRange(ownDeptA, ownDeptB, otherDeptB);

        var selfInDeptA = new ApplicationUser { Id = userId, UserName = "u.self", DisplayName = "Self", DepartmentId = deptA, IsActive = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        var otherInDeptB = new ApplicationUser { Id = otherUserId, UserName = "u.other", DisplayName = "Other", DepartmentId = deptB, IsActive = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        db.Users.AddRange(selfInDeptA, otherInDeptB);
        await db.SaveChangesAsync();

        var restrictedSelfScope = new EffectiveDataScope(
            HasPermission: true,
            IsCompanyWide: false,
            IncludeSelf: true,
            AllowedDepartmentIds: new HashSet<Guid>(),
            SelfRestrictedDepartmentIds: new HashSet<Guid> { deptB });

        var visibleAssets = await db.Assets.AsNoTracking()
            .ApplyDataScope(userId, restrictedSelfScope, a => a.OwnerUserId, a => a.DepartmentId)
            .Select(a => a.AssetCode)
            .ToListAsync();

        Assert.Equal(["B-OWN"], visibleAssets);

        // User belongs to deptA, so self restricted to deptB must NOT match selfInDeptA or otherInDeptB
        var visibleUsers = await db.Users.AsNoTracking()
            .ApplyDataScope(userId, restrictedSelfScope, u => u.Id, u => u.DepartmentId)
            .ToListAsync();

        Assert.Empty(visibleUsers);
    }

    [Fact]
    public async Task AuditWriter_RetainsModuleRegisteredMetadataKeys_AndDropsUnregisteredSecrets()
    {
        await using var db = CreateDb();
        var writer = new AuditWriter(db);

        writer.Stage(
            new AuditEventCommand(
                Guid.CreateVersion7(),
                "管理员",
                "menus.create",
                "MenuItem",
                "m-1",
                "Success",
                "trace-meta",
                new Dictionary<string, object?>
                {
                    ["code"] = "menu.custom",
                    ["type"] = "Menu",
                    ["isActive"] = true,
                    ["grantCount"] = 5,
                    ["menuCount"] = 12,
                    ["fileName"] = "report.pdf",
                    ["sizeBytes"] = 2048,
                    ["password"] = "SHOULD_BE_STRIPPED",
                    ["secretToken"] = "SHOULD_BE_STRIPPED"
                }));

        await db.SaveChangesAsync();
        var saved = await db.AuditEvents.SingleAsync();
        Assert.NotNull(saved.MetadataJson);
        Assert.Contains("\"code\":\"menu.custom\"", saved.MetadataJson);
        Assert.Contains("\"type\":\"Menu\"", saved.MetadataJson);
        Assert.Contains("\"isActive\":true", saved.MetadataJson);
        Assert.Contains("\"grantCount\":5", saved.MetadataJson);
        Assert.Contains("\"menuCount\":12", saved.MetadataJson);
        Assert.Contains("\"fileName\":\"report.pdf\"", saved.MetadataJson);
        Assert.Contains("\"sizeBytes\":2048", saved.MetadataJson);
        Assert.DoesNotContain("SHOULD_BE_STRIPPED", saved.MetadataJson);
        Assert.DoesNotContain("password", saved.MetadataJson);
    }

    [Fact]
    public async Task AuditWriter_WriteImmediateAsync_PersistsIndependentlyOfOuterUncommittedContext()
    {
        var dbName = $"IsolatedAudit_{Guid.NewGuid()}";
        var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(opt => opt.UseInMemoryDatabase(dbName));
        services.AddSingleton<TimeProvider>(fakeTime);
        services.AddScoped<IAuditWriter, AuditWriter>();
        await using var provider = services.BuildServiceProvider();

        using var outerScope = provider.CreateScope();
        var outerDb = outerScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var writer = outerScope.ServiceProvider.GetRequiredService<IAuditWriter>();

        // Stage an entity on the outer context that is NEVER saved (simulating rollback / exception).
        outerDb.Departments.Add(new Department
        {
            Id = Guid.CreateVersion7(),
            Code = "UNSAVED",
            Name = "未提交部门",
            CreatedAtUtc = fakeTime.GetUtcNow().UtcDateTime,
            UpdatedAtUtc = fakeTime.GetUtcNow().UtcDateTime
        });

        await writer.WriteImmediateAsync(
            new AuditEventCommand(
                null,
                "anonymous",
                "security.csrf_rejected",
                "HttpRequest",
                "/api/v1/expenses",
                "Denied",
                "trace-csrf",
                new Dictionary<string, object?> { ["failureCode"] = "CSRF_VALIDATION_FAILED" }));

        await using var verifyDb = CreateDb(dbName);
        Assert.Empty(await verifyDb.Departments.ToListAsync());
        var audit = await verifyDb.AuditEvents.SingleAsync();
        Assert.Equal("security.csrf_rejected", audit.Action);
        Assert.Equal("Denied", audit.Outcome);
        Assert.Equal(fakeTime.GetUtcNow().UtcDateTime, audit.CreatedAtUtc);
        Assert.Equal(7, audit.Id.Version);
    }

    [Fact]
    public void GlobalExceptionHandler_MapsPostgres40001SerializationFailure_To409()
    {
        var pgEx = new PostgresException(
            messageText: "could not serialize access due to read/write dependencies among transactions",
            severity: "ERROR",
            invariantSeverity: "ERROR",
            sqlState: PostgresErrorCodes.SerializationFailure);

        var direct = GlobalExceptionHandler.MapException(pgEx, "trace-40001-a");
        Assert.Equal(StatusCodes.Status409Conflict, direct.Status);
        Assert.Equal("CONCURRENCY_CONFLICT", direct.Extensions["code"]);

        var wrapped = GlobalExceptionHandler.MapException(new DbUpdateException("wrap", pgEx), "trace-40001-b");
        Assert.Equal(StatusCodes.Status409Conflict, wrapped.Status);
        Assert.Equal("CONCURRENCY_CONFLICT", wrapped.Extensions["code"]);
    }

    [Fact]
    public async Task DepartmentsController_Update_DetectsCycleFromLiveDbEvenWhenDepartmentCacheIsStale()
    {
        await using var db = CreateDb();
        var services = new ServiceCollection();
        services.AddHybridCache();
        using var provider = services.BuildServiceProvider();
        var cache = new AuthCache(provider.GetRequiredService<HybridCache>());
        var now = new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc);

        var deptA = new Department { Id = Guid.CreateVersion7(), Code = "A", Name = "部门A", ParentId = null, IsActive = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        var deptB = new Department { Id = Guid.CreateVersion7(), Code = "B", Name = "部门B", ParentId = null, IsActive = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        db.Departments.AddRange(deptA, deptB);

        var adminRole = new ApplicationRole { Id = Guid.CreateVersion7(), Name = "SystemAdmin", NormalizedName = "SYSTEMADMIN", CreatedAtUtc = now, UpdatedAtUtc = now };
        var admin = new ApplicationUser { Id = Guid.CreateVersion7(), UserName = "admin", DisplayName = "管理员", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = now, UpdatedAtUtc = now };
        db.Roles.Add(adminRole);
        db.Users.Add(admin);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = admin.Id, RoleId = adminRole.Id });
        db.RolePermissionGrants.Add(new RolePermissionGrant
        {
            Id = Guid.CreateVersion7(),
            RoleId = adminRole.Id,
            PermissionCode = OrganizationModule.DepartmentsManage,
            ScopeType = DataScopeType.Company
        });
        await db.SaveChangesAsync();

        var authScope = new AuthorizationScopeService(db, cache);
        // Prime the 5-minute department cache while both A and B are roots.
        _ = await authScope.GetCurrentUserContextAsync(admin.Id, CancellationToken.None);

        // Concurrently reparent B under A directly in DB WITHOUT invalidating the cache.
        deptB.ParentId = deptA.Id;
        await db.SaveChangesAsync();

        var controller = new DepartmentsController(new DepartmentService(db, authScope, new AuditWriter(db)))
        {
            ControllerContext = CreateControllerContext(admin.Id, "admin")
        };

        // Attempting to move A under B must still detect the cycle from fresh DB rows.
        var patch = JsonSerializer.Deserialize<UpdateDepartmentRequest>(
            $$"""{"parentId":"{{deptB.Id}}","rowVersion":"{{deptA.RowVersion}}"}""", CamelCaseJson)!;
        var ex = await Assert.ThrowsAsync<ApiException>(() => controller.Update(deptA.Id, patch, CancellationToken.None));
        Assert.Equal("DEPARTMENT_CYCLE_DETECTED", ex.Code);
    }

    [Fact]
    public void RequestMetricsMiddleware_ResolveRouteTemplate_UsesCanonicalRoutePattern()
    {
        var routeEndpoint = new RouteEndpoint(
            _ => Task.CompletedTask,
            RoutePatternFactory.Parse("api/v1/expenses/{id:guid}"),
            0,
            EndpointMetadataCollection.Empty,
            "EnterpriseAdmin.Api.Modules.Expenses.Controllers.ExpensesController.GetById (EnterpriseAdmin.Api)");

        Assert.Equal("/api/v1/expenses/{id:guid}", RequestMetricsMiddleware.ResolveRouteTemplate(routeEndpoint));
        Assert.Equal("unmatched", RequestMetricsMiddleware.ResolveRouteTemplate(null));
    }

    [Fact]
    public async Task UserJobDispatcher_And_JobExecutionHelper_PropagateCorrelationId()
    {
        var dbName = $"OtelJob_{Guid.NewGuid()}";
        var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 8, 30, 0, TimeSpan.Zero));
        var exportedActivities = new List<Activity>();

        using var tracerProvider = Sdk.CreateTracerProviderBuilder()
            .AddSource(AppMetrics.MeterName)
            .AddInMemoryExporter(exportedActivities)
            .Build();

        var hangfire = new StubBackgroundJobClient();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(fakeTime);
        services.AddSingleton<AppMetrics>();
        services.AddSingleton<Hangfire.IBackgroundJobClient>(hangfire);
        services.AddDbContext<AppDbContext>(opt => opt.UseInMemoryDatabase(dbName));
        services.AddScoped<IAuditWriter, AuditWriter>();
        services.AddSingleton(new SystemSettingValidator([]));
        services.AddScoped<ISystemSettingsReader, EfSystemSettingsReader>();
        services.AddScoped<UserJobDispatcher>();
        services.AddScoped<JobExecutionHelper>();

        await using var provider = services.BuildServiceProvider();

        Guid jobId;
        using (var scope = provider.CreateScope())
        {
            var dispatcher = scope.ServiceProvider.GetRequiredService<UserJobDispatcher>();
            jobId = await dispatcher.EnqueueAsync<Phase0TraceEchoJob>(
                Guid.CreateVersion7(),
                "TraceEcho",
                new { ok = true },
                null,
                (j, id, ct) => Phase0TraceEchoJob.RunAsync(id, ct),
                CancellationToken.None,
                "corr-otel-1");
            Assert.Equal(7, jobId.Version);
            Assert.Single(hangfire.Created);
        }

        using (var scope = provider.CreateScope())
        {
            var runner = scope.ServiceProvider.GetRequiredService<JobExecutionHelper>();
            var auditWriter = scope.ServiceProvider.GetRequiredService<IAuditWriter>();
            await runner.RunAsync(jobId, (job, _) =>
            {
                auditWriter.Stage(
                    new AuditEventCommand(
                        job.OwnerId,
                        "worker",
                        "jobs.trace_echo",
                        "BackgroundJob",
                        job.Id.ToString(),
                        "Success",
                        job.CorrelationId ?? job.Id.ToString()));
                return Task.FromResult<JobFile?>(null);
            }, CancellationToken.None);
        }

        var jobSpan = Assert.Single(exportedActivities, a => a.DisplayName == "job.execute TraceEcho");
        Assert.Equal("corr-otel-1", jobSpan.GetTagItem("correlation.id"));

        await using var verifyDb = CreateDb(dbName);
        var audit = await verifyDb.AuditEvents.SingleAsync(a => a.Action == "jobs.trace_echo");
        Assert.Equal("corr-otel-1", audit.TraceId);
    }

    [Fact]
    public async Task AuditEventsController_UsesInjectedTimeProviderFor90DayRangeValidation()
    {
        await using var db = CreateDb();
        var fixedNow = new DateTimeOffset(2026, 12, 15, 0, 0, 0, TimeSpan.Zero);
        var fakeTime = new FakeTimeProvider(fixedNow);

        var role = new ApplicationRole { Id = Guid.CreateVersion7(), Name = "Auditor", NormalizedName = "AUDITOR" };
        var auditor = new ApplicationUser { Id = Guid.CreateVersion7(), UserName = "auditor", DisplayName = "审计员", IsActive = true };
        db.Roles.Add(role);
        db.Users.Add(auditor);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = auditor.Id, RoleId = role.Id });
        db.RolePermissionGrants.Add(new RolePermissionGrant
        {
            Id = Guid.CreateVersion7(),
            RoleId = role.Id,
            PermissionCode = AuditModule.Read,
            ScopeType = DataScopeType.Company
        });
        await db.SaveChangesAsync();

        var authScope = new AuthorizationScopeService(db);
        var controller = new AuditEventsController(
            new AuditEventQueries(new EfAuditEventReader(db), authScope, fakeTime),
            authScope,
            new AuditTraceService(db, []),
            null)
        {
            ControllerContext = CreateControllerContext(auditor.Id, "auditor")
        };

        var from89DaysAgo = fixedNow.UtcDateTime.AddDays(-89);
        var okResult = await controller.List(
            new AuditEventListFilters(Page: 1, PageSize: 20, FromUtc: from89DaysAgo),
            CancellationToken.None);
        Assert.IsType<OkObjectResult>(okResult.Result);

        // Advance FakeTimeProvider by 2 days -> from89DaysAgo is now 91 days old -> must fail deterministically
        fakeTime.Advance(TimeSpan.FromDays(2));
        var rangeEx = await Assert.ThrowsAsync<ApiException>(() =>
            controller.List(
                new AuditEventListFilters(Page: 1, PageSize: 20, FromUtc: from89DaysAgo),
                CancellationToken.None));
        Assert.Equal("AUDIT_RANGE_TOO_LARGE", rangeEx.Code);
    }

    [Fact]
    public void OptionsValidation_RejectsInvalidOtlpEndpointAndOutOfRangeTimeout()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=dev;Username=u;Password=p",
                ["Observability:OtlpEndpoint"] = "not-a-valid-uri",
                ["Timeouts:DefaultSeconds"] = "0"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(config);
        services.AddEnterpriseAdminCore(config, new FakeHostEnvironment(Path.GetTempPath()));
        using var provider = services.BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<ObservabilityOptions>>().Value);
        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<TimeoutsOptions>>().Value);
    }

    [Fact]
    public async Task LocalFileStorage_ValidateUploadContentAsync_EnforcesMagicBytesAndUtf8()
    {
        // Valid PDF, PNG, JPEG, UTF-8 CSV
        await using var pdf = new MemoryStream("%PDF-1.7\nbody"u8.ToArray());
        await LocalFileStorage.ValidateUploadContentAsync(pdf, ".pdf", CancellationToken.None);
        Assert.Equal(0, pdf.Position);

        await using var png = new MemoryStream([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00]);
        await LocalFileStorage.ValidateUploadContentAsync(png, ".png", CancellationToken.None);
        Assert.Equal(0, png.Position);

        await using var jpg = new MemoryStream([0xFF, 0xD8, 0xFF, 0xE0, 0x00]);
        await LocalFileStorage.ValidateUploadContentAsync(jpg, ".jpg", CancellationToken.None);
        Assert.Equal(0, jpg.Position);

        await using var csv = new MemoryStream(Encoding.UTF8.GetBytes("金额,事由\n100.00,差旅报销\n"));
        await LocalFileStorage.ValidateUploadContentAsync(csv, ".csv", CancellationToken.None);
        Assert.Equal(0, csv.Position);

        // Spoofed PDF containing plain HTML/text
        await using var fakePdf = new MemoryStream("<html>not a pdf</html>"u8.ToArray());
        var pdfEx = await Assert.ThrowsAsync<ApiException>(() =>
            LocalFileStorage.ValidateUploadContentAsync(fakePdf, ".pdf", CancellationToken.None));
        Assert.Equal("FILE_CONTENT_MISMATCH", pdfEx.Code);

        // Spoofed CSV containing binary NUL bytes
        await using var binaryCsv = new MemoryStream([0x41, 0x00, 0x42]);
        var csvEx = await Assert.ThrowsAsync<ApiException>(() =>
            LocalFileStorage.ValidateUploadContentAsync(binaryCsv, ".csv", CancellationToken.None));
        Assert.Equal("FILE_CONTENT_MISMATCH", csvEx.Code);

        // Invalid UTF-8 bytes in TXT
        await using var invalidUtf8 = new MemoryStream([0xFF, 0xFE, 0x80]);
        var txtEx = await Assert.ThrowsAsync<ApiException>(() =>
            LocalFileStorage.ValidateUploadContentAsync(invalidUtf8, ".txt", CancellationToken.None));
        Assert.Equal("FILE_CONTENT_MISMATCH", txtEx.Code);
    }

    [Fact]
    public async Task FilesController_Upload_ValidatesMagicBytes_AndStagesUploadAudit()
    {
        await using var db = CreateDb();
        var userId = Guid.CreateVersion7();
        var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
        var storage = new CapturingFileStorage();
        var auditWriter = new AuditWriter(db, timeProvider: fakeTime);
        var fileCenter = new FileCenterService(db, new AuthorizationScopeService(db), new EfUserDirectoryReader(db), auditWriter, [], storage, fakeTime);
        var controller = new FilesController(fileCenter)
        {
            ControllerContext = CreateControllerContext(userId, "emp.a")
        };

        db.Users.Add(new ApplicationUser { Id = userId, UserName = "emp.a", DisplayName = "员工甲", IsActive = true });
        await db.SaveChangesAsync();
        using var services = new ServiceCollection().AddSingleton<IAuthorizationScopeService>(new AuthorizationScopeService(db)).BuildServiceProvider();
        controller.HttpContext.RequestServices = services;

        // 1. Valid PNG succeeds and records files.upload audit with allowlisted metadata
        var pngBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02 };
        var validFormFile = new FormFile(new MemoryStream(pngBytes), 0, pngBytes.Length, "file", "receipt.png");
        var uploadResult = await controller.Upload(validFormFile, CancellationToken.None);
        var created = Assert.IsType<CreatedResult>(uploadResult.Result);
        var dto = Assert.IsType<StoredFileDto>(created.Value);
        Assert.Equal(7, dto.Id.Version);
        Assert.Equal(fakeTime.GetUtcNow().UtcDateTime, dto.CreatedAtUtc);

        var audit = await db.AuditEvents.SingleAsync(a => a.Action == "files.upload");
        Assert.NotNull(audit.MetadataJson);
        Assert.Equal("员工甲", audit.ActorName);
        Assert.Contains("\"fileName\":\"receipt.png\"", audit.MetadataJson);
        Assert.Contains("\"sizeBytes\":10", audit.MetadataJson);

        // 2. Spoofed PNG fails BEFORE saving to storage
        var fakePngBytes = "plain text masquerading as png"u8.ToArray();
        var fakeFormFile = new FormFile(new MemoryStream(fakePngBytes), 0, fakePngBytes.Length, "file", "fake.png");
        var ex = await Assert.ThrowsAsync<ApiException>(() => controller.Upload(fakeFormFile, CancellationToken.None));
        Assert.Equal("FILE_CONTENT_MISMATCH", ex.Code);
        Assert.Equal(1, storage.SaveCount);
    }

    private sealed class Phase0TraceEchoJob
    {
        public static Task RunAsync(Guid jobId, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class CapturingFileStorage : IFileStorage
    {
        public int SaveCount { get; private set; }
        public long MaxUploadSizeBytes => LocalFileStorage.MaxUploadBytes;

        public string CreateKey(string extension) => $"20261215/{Guid.CreateVersion7():N}{extension}";

        public Task WriteAsync(string storageKey, Stream content, CancellationToken ct)
        {
            SaveCount++;
            return Task.CompletedTask;
        }

        public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct) => Task.FromResult<Stream?>(null);
        public Task DeleteAsync(string storageKey, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class FakeHostEnvironment(string contentRootPath) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = contentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private static ControllerContext CreateControllerContext(Guid userId, string userName)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
            new Claim(ClaimTypes.Name, userName)
        ], "TestAuth");

        return new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(identity),
                TraceIdentifier = "test-trace"
            }
        };
    }
}
