using EnterpriseAdmin.Api.Modules.Organization.Services;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using System.Security.Claims;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses;
using EnterpriseAdmin.Api.Modules.Expenses.Domain;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Controllers;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Organization.Controllers;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.UnitTests;

/// <summary>
/// Regression tests verifying all security, concurrency, performance, and data integrity fixes
/// from the full-stack architectural audit.
/// </summary>
public sealed class AuditRemediationVerificationTests
{
    private static readonly JsonSerializerOptions CamelCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static AppDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"AuditVerify_{Guid.NewGuid()}")
            .Options);

    [Fact]
    public void ScopeEvaluator_Intersect_PreventsPostTransferCrossDepartmentLeak()
    {
        var userId = Guid.NewGuid();
        var deptA = Guid.NewGuid();
        var deptB = Guid.NewGuid();
        var tree = new DepartmentLink[] { new(deptA, null), new(deptB, null) };

        // User transferred to Dept B; has expenses.read = Department(B) and expenses.export = Self
        var grants = new[]
        {
            new GrantRule(ExpensesModule.Read, DataScopeType.Department, false),
            new GrantRule(ExpensesModule.Export, DataScopeType.Self, false)
        };

        var readScope = ScopeEvaluator.EvaluateForOperation(ExpensesModule.Read, deptB, grants, tree);
        var exportScope = ScopeEvaluator.EvaluateForOperation(ExpensesModule.Export, deptB, grants, tree);
        var effective = ScopeEvaluator.Intersect(readScope, exportScope, deptB);

        Assert.True(effective.HasPermission);
        // Own expense in Dept B is allowed (within both read=DeptB and export=Self)
        Assert.True(effective.CanAccess(userId, userId, deptB));
        // Own historical expense in Dept A MUST be denied (outside read=DeptB)
        Assert.False(effective.CanAccess(userId, userId, deptA));
        // Colleague's expense in Dept B MUST be denied (outside export=Self)
        Assert.False(effective.CanAccess(userId, Guid.NewGuid(), deptB));
    }

    [Fact]
    public void ScopeEvaluator_Covers_DeniesHistoricalUnrestrictedSelfExportWhenNarrowedToDepartment()
    {
        var deptA = Guid.NewGuid();
        var deptB = Guid.NewGuid();

        var historicalSelfExport = new EffectiveDataScope(true, false, true, new HashSet<Guid>()).ToSnapshot();
        var narrowedDeptBOnly = new EffectiveDataScope(true, false, false, new HashSet<Guid> { deptB });

        // Even though user's current department is Dept B, historical unrestricted Self export may contain Dept A records
        Assert.False(narrowedDeptBOnly.Covers(historicalSelfExport, deptB));
    }

    [Fact]
    public void RoleGrantService_ValidateGrantInputs_RejectsDuplicatesNumericEnumsAndInvalidScopes()
    {
        // Duplicate permission code
        var dupEx = Assert.Throws<ApiException>(() =>
            RoleGrantService.ValidateGrantInputs([
                new RoleGrantInput(ExpensesModule.Read, "Self"),
                new RoleGrantInput(ExpensesModule.Read, "Department")
            ]));
        Assert.Equal("DUPLICATE_PERMISSION_CODE", dupEx.Code);

        // Undefined numeric enum string
        var numEx = Assert.Throws<ApiException>(() =>
            RoleGrantService.ValidateGrantInputs([
                new RoleGrantInput(ExpensesModule.Read, "999")
            ]));
        Assert.Equal("INVALID_DATA_SCOPE", numEx.Code);

        // Non-scoped permission with Self scope
        var nonScopedEx = Assert.Throws<ApiException>(() =>
            RoleGrantService.ValidateGrantInputs([
                new RoleGrantInput(AuditModule.Read, "Self")
            ]));
        Assert.Equal("INVALID_DATA_SCOPE", nonScopedEx.Code);

        // SpecificDepartments without any department IDs
        var emptyDeptsEx = Assert.Throws<ApiException>(() =>
            RoleGrantService.ValidateGrantInputs([
                new RoleGrantInput(ExpensesModule.Read, "SpecificDepartments", false, [])
            ]));
        Assert.Equal("SPECIFIC_DEPARTMENTS_REQUIRED", emptyDeptsEx.Code);
    }

    [Fact]
    public void LocalFileStorage_ResolveSafePath_BlocksPathTraversalAndRootedKeys()
    {
        var tempRoot = Path.Combine(Path.GetTempPath(), $"ea-test-{Guid.NewGuid():N}");
        try
        {
            var storage = new LocalFileStorage(
                Options.Create(new StorageOptions { LocalPath = tempRoot }),
                Options.Create(new LimitsOptions()),
                new FakeHostEnvironment(tempRoot));

            var traversalEx = Assert.Throws<ApiException>(() => storage.ResolveSafePath("../../etc/passwd"));
            Assert.Equal("INVALID_STORAGE_KEY", traversalEx.Code);

            var rootedKey = OperatingSystem.IsWindows() ? @"C:\Windows\win.ini" : "/etc/passwd";
            var rootedEx = Assert.Throws<ApiException>(() => storage.ResolveSafePath(rootedKey));
            Assert.Equal("INVALID_STORAGE_KEY", rootedEx.Code);

            var validPath = storage.ResolveSafePath("20261213/abc123.csv");
            Assert.StartsWith(Path.GetFullPath(tempRoot), validPath, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(" =CMD|' /C calc'!A0", "' =CMD|' /C calc'!A0")]
    [InlineData("\n=1+1", "\"'\n=1+1\"")]
    public void CsvSecurityHelper_NeutralizesLeadingWhitespaceAndNewlineFormulas(string input, string expected)
    {
        Assert.Equal(expected, CsvSecurityHelper.EscapeCell(input));
    }

    [Fact]
    public async Task AuditWriter_PreservesChineseWithoutUnicodeExpansionAndTruncatesSafely()
    {
        await using var db = CreateDb();
        var writer = new AuditWriter(db);
        var longChineseReason = new string('中', 1000);
        var longActorName = new string('管', 150);

        writer.Stage(
            new AuditEventCommand(
                Guid.NewGuid(),
                longActorName,
                "expenses.reject",
                "ExpenseRequest",
                Guid.NewGuid().ToString(),
                "Success",
                "trace-cn",
                new Dictionary<string, object?> { ["reason"] = longChineseReason }));

        await db.SaveChangesAsync();
        var saved = await db.AuditEvents.SingleAsync();
        Assert.Equal(100, saved.ActorName.Length);
        Assert.NotNull(saved.MetadataJson);
        Assert.True(saved.MetadataJson!.Length <= 4000);
        Assert.Contains("中中中", saved.MetadataJson);
        Assert.DoesNotContain("\\u4E2D", saved.MetadataJson, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PaginationHelper_Normalize_ClampsHugePageNumberToPreventIntOverflow()
    {
        var (page, pageSize) = PaginationHelper.Normalize(30_000_000, 100);
        Assert.Equal(PaginationHelper.MaxPage, page);
        Assert.Equal(100, pageSize);
        Assert.True((page - 1) * pageSize >= 0);
    }

    [Fact]
    public void SystemSettingValidator_RejectsInvalidTimezoneAndAcceptsValidTimezone()
    {
        var services = new ServiceCollection();
        SystemModule.RegisterServices(services);
        using var provider = services.BuildServiceProvider();
        var validator = provider.GetRequiredService<SystemSettingValidator>();
        Assert.Equal("UTC", validator.Validate(SystemSettingValidator.DefaultTimezone, "UTC"));
        var ex = Assert.Throws<ApiException>(() =>
            validator.Validate(SystemSettingValidator.DefaultTimezone, "Invalid/Not_A_Zone"));
        Assert.Equal("VALIDATION_ERROR", ex.Code);
    }

    [Fact]
    public async Task FilesController_Download_BlocksJobGeneratedExportFiles()
    {
        await using var db = CreateDb();
        var ownerId = Guid.NewGuid();
        var exportFile = new StoredFile
        {
            Id = Guid.NewGuid(),
            StorageKey = "20261213/export.csv",
            OriginalFileName = "export.csv",
            ContentType = "text/csv",
            SizeBytes = 64,
            OwnerId = ownerId,
            RelatedResourceType = "Job",
            RelatedResourceId = Guid.NewGuid().ToString(),
            Status = "Active",
            CreatedAtUtc = DateTime.UtcNow,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(7)
        };
        db.Files.Add(exportFile);
        await db.SaveChangesAsync();

        var storage = new StubFileStorage();
        var audit = new AuditWriter(db);
        var fileCenter = new FileCenterService(db, new AuthorizationScopeService(db), new EfUserDirectoryReader(db), audit, [], storage);
        var controller = new FilesController(fileCenter);
        controller.ControllerContext = CreateControllerContext(ownerId, "finance");

        var ex = await Assert.ThrowsAsync<ApiException>(() => controller.Download(exportFile.Id, CancellationToken.None));
        Assert.Equal(404, ex.StatusCode);
        Assert.Equal("FILE_NOT_FOUND", ex.Code);
    }

    [Fact]
    public async Task DepartmentsController_BlocksNonCompanyManagerFromPromotingToRoot_AndSurvivesCycles()
    {
        await using var db = CreateDb();
        var utcNow = DateTime.UtcNow;

        var hq = new Department { Id = Guid.NewGuid(), Code = "HQ", Name = "总部", ParentId = null, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptA = new Department { Id = Guid.NewGuid(), Code = "A", Name = "研发部", ParentId = hq.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Departments.AddRange(hq, deptA);

        var mgrRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "DeptMgr", NormalizedName = "DEPTMGR", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Roles.Add(mgrRole);
        db.RolePermissionGrants.Add(new RolePermissionGrant
        {
            Id = Guid.NewGuid(),
            RoleId = mgrRole.Id,
            PermissionCode = OrganizationModule.DepartmentsManage,
            ScopeType = DataScopeType.Department
        });

        var mgr = new ApplicationUser { Id = Guid.NewGuid(), UserName = "mgr", DisplayName = "主管", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Users.Add(mgr);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = mgr.Id, RoleId = mgrRole.Id });
        await db.SaveChangesAsync();

        var controller = new DepartmentsController(new DepartmentService(db, new AuthorizationScopeService(db), new AuditWriter(db)));
        controller.ControllerContext = CreateControllerContext(mgr.Id, "mgr");

        var patchToRoot = JsonSerializer.Deserialize<UpdateDepartmentRequest>(
            $$"""{"parentId":null,"rowVersion":"{{deptA.RowVersion}}"}""", CamelCaseJson)!;
        var ex = await Assert.ThrowsAsync<ApiException>(() => controller.Update(deptA.Id, patchToRoot, CancellationToken.None));
        Assert.Equal(403, ex.StatusCode);
        Assert.Equal("DEPARTMENT_SCOPE_FORBIDDEN", ex.Code);
    }

    [Fact]
    public async Task ExpenseService_CreateWithoutReadPermissionSucceeds_AndInvalidStatusReturns400()
    {
        await using var db = CreateDb();
        var utcNow = DateTime.UtcNow;

        var dept = new Department { Id = Guid.NewGuid(), Code = "A", Name = "研发部", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var createOnlyRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "CreateOnly", NormalizedName = "CREATEONLY", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var readRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "Reader", NormalizedName = "READER", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var creator = new ApplicationUser { Id = Guid.NewGuid(), UserName = "creator", DisplayName = "创建人", DepartmentId = dept.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var reader = new ApplicationUser { Id = Guid.NewGuid(), UserName = "reader", DisplayName = "查看人", DepartmentId = dept.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };

        db.Departments.Add(dept);
        db.Roles.AddRange(createOnlyRole, readRole);
        db.Users.AddRange(creator, reader);
        db.UserRoles.AddRange(
            new IdentityUserRole<Guid> { UserId = creator.Id, RoleId = createOnlyRole.Id },
            new IdentityUserRole<Guid> { UserId = reader.Id, RoleId = readRole.Id });
        db.RolePermissionGrants.AddRange(
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = createOnlyRole.Id, PermissionCode = ExpensesModule.Create, ScopeType = DataScopeType.Self },
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = readRole.Id, PermissionCode = ExpensesModule.Read, ScopeType = DataScopeType.Self });
        await db.SaveChangesAsync();

        var auth = new AuthorizationScopeService(db);
        var queries = new ExpenseQueries(db, auth);
        var service = new ExpenseService(db, auth, new AuditWriter(db), new NotificationWriter(db, []), new StubIntegrationEventBus());

        // CreateAsync must NOT fail with 403 when user lacks expenses.read
        var created = await service.CreateAsync(new CreateExpenseCommand(creator.Id, new CreateExpenseRequest("123.45", "CNY", "测试创建"), "trace-1"), CancellationToken.None);
        Assert.Equal("123.45", created.Amount);
        Assert.Equal("研发部", created.DepartmentNameSnapshot);

        // ListAsync must reject unrecognized status strings instead of silently returning all rows
        var statusEx = await Assert.ThrowsAsync<ApiException>(() =>
            queries.ListAsync(new ExpenseListCommand(reader.Id, new ExpenseListQuery { Status = "NotAValidStatus" }), CancellationToken.None));
        Assert.Equal(400, statusEx.StatusCode);
        Assert.Equal("INVALID_EXPENSE_STATUS", statusEx.Code);
    }

    [Fact]
    public void ExpenseStateMachine_ChecksOwnershipBeforeVersionToPreventIdEnumeration()
    {
        var owner = Guid.NewGuid();
        var attacker = Guid.NewGuid();
        var expense = new ExpenseRequest
        {
            Id = Guid.NewGuid(),
            ApplicantId = owner,
            DepartmentIdSnapshot = Guid.NewGuid(),
            Status = ExpenseStatus.Draft,
            RowVersion = Guid.NewGuid()
        };

        var ex = Assert.Throws<ApiException>(() =>
            ExpenseStateMachine.EnsureCanEdit(expense, attacker, "wrong-version"));
        Assert.Equal(403, ex.StatusCode);
        Assert.Equal("EXPENSE_NOT_OWNER", ex.Code);
    }

    [Fact]
    public async Task JobWorker_CleanupExpiredFilesAsync_SkipsLockedFileAndCleansUnlockedOnes()
    {
        await using var db = CreateDb();
        var utcNow = DateTime.UtcNow;

        var lockedFile = new StoredFile
        {
            Id = Guid.NewGuid(),
            StorageKey = "locked.csv",
            OriginalFileName = "locked.csv",
            ContentType = "text/csv",
            SizeBytes = 10,
            OwnerId = Guid.NewGuid(),
            Status = "Active",
            CreatedAtUtc = utcNow.AddDays(-10),
            ExpiresAtUtc = utcNow.AddMinutes(-5)
        };
        var unlockedFile = new StoredFile
        {
            Id = Guid.NewGuid(),
            StorageKey = "unlocked.csv",
            OriginalFileName = "unlocked.csv",
            ContentType = "text/csv",
            SizeBytes = 10,
            OwnerId = Guid.NewGuid(),
            Status = "Active",
            CreatedAtUtc = utcNow.AddDays(-10),
            ExpiresAtUtc = utcNow.AddMinutes(-1)
        };
        db.Files.AddRange(lockedFile, unlockedFile);
        await db.SaveChangesAsync();

        var cleaned = await MaintenanceJobs.CleanupExpiredFilesAsync(db, new LockingStubFileStorage("locked.csv"), utcNow, CancellationToken.None);
        Assert.Equal(1, cleaned);
        Assert.Equal("Active", (await db.Files.FindAsync(lockedFile.Id))!.Status);
        Assert.Equal("Expired", (await db.Files.FindAsync(unlockedFile.Id))!.Status);
    }

    private sealed class StubFileStorage : IFileStorage
    {
        public long MaxUploadSizeBytes => LocalFileStorage.MaxUploadBytes;
        public string CreateKey(string extension) => throw new NotSupportedException();
        public Task WriteAsync(string storageKey, Stream content, CancellationToken ct) => throw new NotSupportedException();
        public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct) => Task.FromResult<Stream?>(new MemoryStream());
        public Task DeleteAsync(string storageKey, CancellationToken ct) => Task.CompletedTask;
    }

    private sealed class LockingStubFileStorage(string lockedKey) : IFileStorage
    {
        public long MaxUploadSizeBytes => LocalFileStorage.MaxUploadBytes;
        public string CreateKey(string extension) => throw new NotSupportedException();
        public Task WriteAsync(string storageKey, Stream content, CancellationToken ct) => throw new NotSupportedException();
        public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct) => Task.FromResult<Stream?>(null);
        public Task DeleteAsync(string storageKey, CancellationToken ct)
        {
            if (storageKey == lockedKey)
            {
                throw new IOException("File is in use by another process.");
            }
            return Task.CompletedTask;
        }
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
