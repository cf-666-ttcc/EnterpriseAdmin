using EnterpriseAdmin.Api.Modules.Organization.Services;
using System.Security.Claims;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Middleware;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Organization.Controllers;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.UnitTests;

public sealed class RemediationTests
{
    private static readonly JsonSerializerOptions CamelCaseJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static AppDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"Remediation_{Guid.NewGuid()}")
            .Options);

    [Fact]
    public void OptionalField_DistinguishesOmittedFromExplicitNullAndValue()
    {
        var omitted = JsonSerializer.Deserialize<UpdateDepartmentRequest>("{\"isActive\":false}", CamelCaseJson)!;
        Assert.False(omitted.ParentId.IsSpecified);
        Assert.Equal(false, omitted.IsActive);

        var explicitNull = JsonSerializer.Deserialize<UpdateDepartmentRequest>("{\"parentId\":null}", CamelCaseJson)!;
        Assert.True(explicitNull.ParentId.IsSpecified);
        Assert.Null(explicitNull.ParentId.Value);

        var expectedId = Guid.NewGuid();
        var explicitValue = JsonSerializer.Deserialize<UpdateDepartmentRequest>($"{{\"parentId\":\"{expectedId}\"}}", CamelCaseJson)!;
        Assert.True(explicitValue.ParentId.IsSpecified);
        Assert.Equal(expectedId, explicitValue.ParentId.Value);
    }

    [Fact]
    public void EffectiveDataScope_Covers_DetectsNarrowedExportScope()
    {
        var deptA = Guid.NewGuid();
        var deptB = Guid.NewGuid();

        var companyScope = new EffectiveDataScope(true, true, false, new HashSet<Guid>());
        var deptAScope = new EffectiveDataScope(true, false, false, new HashSet<Guid> { deptA });
        var deptABScope = new EffectiveDataScope(true, false, false, new HashSet<Guid> { deptA, deptB });

        // Narrowed from Company -> DeptA must be denied
        Assert.False(deptAScope.Covers(companyScope.ToSnapshot(), deptA));
        // Narrowed from [DeptA, DeptB] -> [DeptA] must be denied
        Assert.False(deptAScope.Covers(deptABScope.ToSnapshot(), deptA));
        // Same scope or broadened scope is allowed
        Assert.True(deptAScope.Covers(deptAScope.ToSnapshot(), deptA));
        Assert.True(companyScope.Covers(deptAScope.ToSnapshot(), deptA));
        Assert.True(deptABScope.Covers(deptAScope.ToSnapshot(), deptA));
    }

    [Fact]
    public async Task DepartmentsController_GetTree_FiltersByDataScope_AndPatchWithoutParentIdPreservesParent()
    {
        await using var db = CreateDb();
        var utcNow = DateTime.UtcNow;

        var hq = new Department { Id = Guid.NewGuid(), Code = "HQ", Name = "总部", ParentId = null, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptA = new Department { Id = Guid.NewGuid(), Code = "DEPT-A", Name = "研发部", ParentId = hq.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptB = new Department { Id = Guid.NewGuid(), Code = "DEPT-B", Name = "市场部", ParentId = hq.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Departments.AddRange(hq, deptA, deptB);

        var mgrRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "DeptManager", NormalizedName = "DEPTMANAGER", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var adminRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "SystemAdmin", NormalizedName = "SYSTEMADMIN", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Roles.AddRange(mgrRole, adminRole);

        db.RolePermissionGrants.AddRange(
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = mgrRole.Id, PermissionCode = OrganizationModule.DepartmentsRead, ScopeType = DataScopeType.Department },
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = adminRole.Id, PermissionCode = OrganizationModule.DepartmentsManage, ScopeType = DataScopeType.Company }
        );

        var mgrA = new ApplicationUser { Id = Guid.NewGuid(), UserName = "mgr.a", DisplayName = "A主管", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var admin = new ApplicationUser { Id = Guid.NewGuid(), UserName = "sysadmin", DisplayName = "管理员", DepartmentId = hq.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Users.AddRange(mgrA, admin);
        db.UserRoles.AddRange(
            new IdentityUserRole<Guid> { UserId = mgrA.Id, RoleId = mgrRole.Id },
            new IdentityUserRole<Guid> { UserId = admin.Id, RoleId = adminRole.Id }
        );
        await db.SaveChangesAsync();

        var controller = new DepartmentsController(new DepartmentService(db, new AuthorizationScopeService(db), new AuditWriter(db)));

        // 1. DeptManager only sees Dept A in tree
        controller.ControllerContext = CreateControllerContext(mgrA.Id, mgrA.UserName!);
        var treeResult = await controller.GetTree(CancellationToken.None);
        var okTree = Assert.IsType<OkObjectResult>(treeResult.Result);
        var nodes = Assert.IsAssignableFrom<IReadOnlyList<DepartmentNodeDto>>(okTree.Value);
        Assert.Single(nodes);
        Assert.Equal(deptA.Id, nodes[0].Id);

        // 2. PATCH department toggling IsActive without ParentId preserves existing ParentId (HQ)
        controller.ControllerContext = CreateControllerContext(admin.Id, admin.UserName!);
        var patchBody = JsonSerializer.Deserialize<UpdateDepartmentRequest>(
            $$"""{"isActive":false,"rowVersion":"{{deptB.RowVersion}}"}""", CamelCaseJson)!;
        var patchResult = await controller.Update(deptB.Id, patchBody, CancellationToken.None);
        var okUpdated = Assert.IsType<OkObjectResult>(patchResult.Result);
        var updatedDto = Assert.IsType<DepartmentNodeDto>(okUpdated.Value);
        Assert.False(updatedDto.IsActive);
        Assert.Equal(hq.Id, updatedDto.ParentId);
    }

    [Fact]
    public async Task ExpenseService_UpdateAsync_WritesAuditEvent()
    {
        await using var db = CreateDb();
        var utcNow = DateTime.UtcNow;

        var dept = new Department { Id = Guid.NewGuid(), Code = "A", Name = "研发部", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var role = new ApplicationRole { Id = Guid.NewGuid(), Name = "Employee", NormalizedName = "EMPLOYEE", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var user = new ApplicationUser { Id = Guid.NewGuid(), UserName = "emp.a", DisplayName = "A员工", DepartmentId = dept.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Departments.Add(dept);
        db.Roles.Add(role);
        db.Users.Add(user);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = user.Id, RoleId = role.Id });
        db.RolePermissionGrants.AddRange(
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = role.Id, PermissionCode = ExpensesModule.Create, ScopeType = DataScopeType.Self },
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = role.Id, PermissionCode = ExpensesModule.Read, ScopeType = DataScopeType.Self }
        );
        await db.SaveChangesAsync();

        var service = new ExpenseService(db, new AuthorizationScopeService(db), new AuditWriter(db), new NotificationWriter(db, []), new OutboxWriter(db, System.Threading.Channels.Channel.CreateBounded<bool>(1)));
        var created = await service.CreateAsync(user.Id, new CreateExpenseRequest("100.00", "CNY", "初始事由"), "trace-create", CancellationToken.None);
        var updated = await service.UpdateAsync(user.Id, created.Id, new UpdateExpenseRequest("250.00", "CNY", "更新后的事由", created.RowVersion), "trace-update", CancellationToken.None);

        Assert.Equal("250.00", updated.Amount);
        Assert.True(await db.AuditEvents.AnyAsync(a => a.Action == "expenses.update" && a.ResourceId == created.Id.ToString() && a.TraceId == "trace-update"));
    }

    [Fact]
    public async Task JobWorker_TryClaimNextJobAsync_RespectsRetryBackoffAndExpiredLeases()
    {
        using var metrics = new AppMetrics();
        await using var db = CreateDb();
        var utcNow = DateTime.UtcNow;

        var backedOffJob = new BackgroundJob
        {
            Id = Guid.NewGuid(),
            JobType = "ExpenseExport",
            OwnerId = Guid.NewGuid(),
            Status = BackgroundJobStatus.Pending,
            Attempts = 1,
            MaxAttempts = 3,
            LeaseUntilUtc = utcNow.AddSeconds(30),
            CreatedAtUtc = utcNow.AddMinutes(-2),
            UpdatedAtUtc = utcNow
        };
        var expiredRunningJob = new BackgroundJob
        {
            Id = Guid.NewGuid(),
            JobType = "ExpenseExport",
            OwnerId = Guid.NewGuid(),
            Status = BackgroundJobStatus.Running,
            Attempts = 1,
            MaxAttempts = 3,
            LeaseUntilUtc = utcNow.AddSeconds(-10),
            CreatedAtUtc = utcNow.AddMinutes(-1),
            UpdatedAtUtc = utcNow.AddMinutes(-6)
        };
        db.Jobs.AddRange(backedOffJob, expiredRunningJob);
        await db.SaveChangesAsync();

        var claimed = await JobProcessor.TryClaimNextJobAsync(db, utcNow, metrics, CancellationToken.None);
        Assert.NotNull(claimed);
        Assert.Equal(expiredRunningJob.Id, claimed!.Id);
        Assert.Equal(BackgroundJobStatus.Running, claimed.Status);
        Assert.Equal(2, claimed.Attempts);

        // Backed-off pending job is not eligible yet
        var none = await JobProcessor.TryClaimNextJobAsync(db, utcNow, metrics, CancellationToken.None);
        Assert.Null(none);

        // After backoff expires, it becomes claimable
        var claimedLater = await JobProcessor.TryClaimNextJobAsync(db, utcNow.AddSeconds(31), metrics, CancellationToken.None);
        Assert.NotNull(claimedLater);
        Assert.Equal(backedOffJob.Id, claimedLater!.Id);
    }

    [Fact]
    public void CorrelationIdMiddleware_Normalize_RejectsUnsafeCharacters()
    {
        Assert.Equal("req-2026_01.trace:99", CorrelationIdMiddleware.Normalize("req-2026_01.trace:99", "fallback-id"));
        Assert.Equal("fallback-id", CorrelationIdMiddleware.Normalize("bad\r\nX-Injected: 1", "fallback-id"));
        Assert.Equal("fallback-id", CorrelationIdMiddleware.Normalize("has space", "fallback-id"));
        Assert.Equal("fallback-id", CorrelationIdMiddleware.Normalize(new string('a', 129), "fallback-id"));
    }

    [Fact]
    public async Task ExpenseService_SubmitAsync_NotifiesOnlyInScopeApprovers()
    {
        await using var db = CreateDb();
        var utcNow = DateTime.UtcNow;

        var deptA = new Department { Id = Guid.NewGuid(), Code = "A", Name = "A部门", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptB = new Department { Id = Guid.NewGuid(), Code = "B", Name = "B部门", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Departments.AddRange(deptA, deptB);

        var empRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "Employee", NormalizedName = "EMPLOYEE", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var mgrRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "DeptManager", NormalizedName = "DEPTMANAGER", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Roles.AddRange(empRole, mgrRole);

        db.RolePermissionGrants.AddRange(
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = empRole.Id, PermissionCode = ExpensesModule.Create, ScopeType = DataScopeType.Self },
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = empRole.Id, PermissionCode = ExpensesModule.Read, ScopeType = DataScopeType.Self },
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = mgrRole.Id, PermissionCode = ExpensesModule.Approve, ScopeType = DataScopeType.Department }
        );

        var empA = new ApplicationUser { Id = Guid.NewGuid(), UserName = "emp.a", DisplayName = "A员工", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var mgrA = new ApplicationUser { Id = Guid.NewGuid(), UserName = "mgr.a", DisplayName = "A主管", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var mgrB = new ApplicationUser { Id = Guid.NewGuid(), UserName = "mgr.b", DisplayName = "B主管", DepartmentId = deptB.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Users.AddRange(empA, mgrA, mgrB);
        db.UserRoles.AddRange(
            new IdentityUserRole<Guid> { UserId = empA.Id, RoleId = empRole.Id },
            new IdentityUserRole<Guid> { UserId = mgrA.Id, RoleId = mgrRole.Id },
            new IdentityUserRole<Guid> { UserId = mgrB.Id, RoleId = mgrRole.Id }
        );
        await db.SaveChangesAsync();

        var service = new ExpenseService(db, new AuthorizationScopeService(db), new AuditWriter(db), new NotificationWriter(db, []), new OutboxWriter(db, System.Threading.Channels.Channel.CreateBounded<bool>(1)));
        var draft = await service.CreateAsync(empA.Id, new CreateExpenseRequest("500.00", "CNY", "差旅"), "t1", CancellationToken.None);
        await service.SubmitAsync(empA.Id, draft.Id, new ExpenseActionRequest(draft.RowVersion), "t2", CancellationToken.None);

        Assert.Empty(await db.Notifications.ToListAsync());
        var message = await db.OutboxMessages.SingleAsync();
        empA.DisplayName = "Renamed";
        var expense = await db.ExpenseRequests.SingleAsync();
        expense.Amount = 900m;
        await db.SaveChangesAsync();
        var handler = new ExpenseSubmittedHandler(db, new AuthorizationScopeService(db), new NotificationWriter(db, []));
        await handler.HandleAsync(message.PayloadJson, message.CreatedAtUtc, CancellationToken.None);
        await db.SaveChangesAsync();
        await handler.HandleAsync(message.PayloadJson, message.CreatedAtUtc, CancellationToken.None);
        await db.SaveChangesAsync();
        var notification = await db.Notifications.SingleAsync();
        Assert.Equal(mgrA.Id, notification.RecipientId);
        Assert.Equal(message.CreatedAtUtc, notification.CreatedAtUtc);
        Assert.Equal($"/expenses/{draft.Id}", notification.LinkUrl);
        var submitted = JsonSerializer.Deserialize<NotificationMessage>(notification.MessageJson!)!;
        Assert.Equal("expense.submitted", submitted.Key);
        Assert.Equal("A员工", submitted.Parameters["applicantName"]);
        Assert.Equal("500.00", submitted.Parameters["amount"]);
        Assert.Equal("CNY", submitted.Parameters["currency"]);

        await service.RejectAsync(mgrA.Id, draft.Id, new ExpenseActionRequest(expense.RowVersion.ToString(), "private"), "t3", default);
        var rejected = await db.Notifications.SingleAsync(n => n.RecipientId == empA.Id);
        var rejection = JsonSerializer.Deserialize<NotificationMessage>(rejected.MessageJson!)!;
        Assert.Equal("expense.rejected", rejection.Key);
        Assert.Empty(rejection.Parameters);
        Assert.Equal(notification.LinkUrl, rejected.LinkUrl);
    }

    [Fact]
    public async Task JobWorker_CleanupExpiredFilesAsync_DeletesExpiredAndKeepsActive()
    {
        await using var db = CreateDb();
        var utcNow = DateTime.UtcNow;

        var expired = new StoredFile
        {
            Id = Guid.NewGuid(),
            StorageKey = "20261201/expired.csv",
            OriginalFileName = "expired.csv",
            ContentType = "text/csv",
            SizeBytes = 100,
            OwnerId = Guid.NewGuid(),
            Status = "Active",
            CreatedAtUtc = utcNow.AddDays(-10),
            ExpiresAtUtc = utcNow.AddMinutes(-1)
        };
        var active = new StoredFile
        {
            Id = Guid.NewGuid(),
            StorageKey = "20261213/active.csv",
            OriginalFileName = "active.csv",
            ContentType = "text/csv",
            SizeBytes = 100,
            OwnerId = Guid.NewGuid(),
            Status = "Active",
            CreatedAtUtc = utcNow,
            ExpiresAtUtc = utcNow.AddDays(7)
        };
        db.Files.AddRange(expired, active);
        await db.SaveChangesAsync();

        var fakeStorage = new InMemoryFileStorage();
        var cleaned = await JobWorkerService.CleanupExpiredFilesAsync(db, fakeStorage, utcNow, CancellationToken.None);

        Assert.Equal(1, cleaned);
        Assert.Contains("20261201/expired.csv", fakeStorage.DeletedKeys);
        Assert.Equal("Expired", (await db.Files.FindAsync(expired.Id))!.Status);
        Assert.Equal("Active", (await db.Files.FindAsync(active.Id))!.Status);
    }

    private sealed class InMemoryFileStorage : IFileStorage
    {
        public long MaxUploadSizeBytes => LocalFileStorage.MaxUploadBytes;
        public List<string> DeletedKeys { get; } = [];
        public string CreateKey(string extension) => throw new NotSupportedException();
        public Task WriteAsync(string storageKey, Stream content, CancellationToken ct) => throw new NotSupportedException();
        public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct) => Task.FromResult<Stream?>(null);
        public Task DeleteAsync(string storageKey, CancellationToken ct)
        {
            DeletedKeys.Add(storageKey);
            return Task.CompletedTask;
        }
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
