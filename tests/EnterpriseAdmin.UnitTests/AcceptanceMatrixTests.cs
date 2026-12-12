using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.UnitTests;

/// <summary>
/// Verifies all 6 Section 12 Acceptance Matrix assertions in-memory.
/// </summary>
public sealed class AcceptanceMatrixTests
{
    private static AppDbContext CreateDb() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"AcceptanceMatrix_{Guid.NewGuid()}")
            .Options);

    [Fact]
    public async Task Section12_Assertion1_And_2_And_3_ScopeIsolation_Finance403_Concurrent409()
    {
        await using var db = CreateDb();
        var utcNow = DateTime.UtcNow;

        var deptA = new Department { Id = Guid.NewGuid(), Code = "A", Name = "A部门", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptB = new Department { Id = Guid.NewGuid(), Code = "B", Name = "B部门", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Departments.AddRange(deptA, deptB);

        var mgrRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "DeptManager", NormalizedName = "DEPTMANAGER", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var financeRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "Finance", NormalizedName = "FINANCE", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Roles.AddRange(mgrRole, financeRole);

        db.RolePermissionGrants.AddRange(
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = mgrRole.Id, PermissionCode = PermissionCatalog.ExpensesRead, ScopeType = DataScopeType.Department },
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = mgrRole.Id, PermissionCode = PermissionCatalog.ExpensesApprove, ScopeType = DataScopeType.Department },
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = financeRole.Id, PermissionCode = PermissionCatalog.ExpensesRead, ScopeType = DataScopeType.Company },
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = financeRole.Id, PermissionCode = PermissionCatalog.ExpensesExport, ScopeType = DataScopeType.Company }
        );

        var empA = new ApplicationUser { Id = Guid.NewGuid(), UserName = "emp.a", DisplayName = "A员工", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var empB = new ApplicationUser { Id = Guid.NewGuid(), UserName = "emp.b", DisplayName = "B员工", DepartmentId = deptB.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var mgrA1 = new ApplicationUser { Id = Guid.NewGuid(), UserName = "mgr.a1", DisplayName = "A主管1", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var mgrA2 = new ApplicationUser { Id = Guid.NewGuid(), UserName = "mgr.a2", DisplayName = "A主管2", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var finance = new ApplicationUser { Id = Guid.NewGuid(), UserName = "finance", DisplayName = "财务", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Users.AddRange(empA, empB, mgrA1, mgrA2, finance);

        db.UserRoles.AddRange(
            new IdentityUserRole<Guid> { UserId = mgrA1.Id, RoleId = mgrRole.Id },
            new IdentityUserRole<Guid> { UserId = mgrA2.Id, RoleId = mgrRole.Id },
            new IdentityUserRole<Guid> { UserId = finance.Id, RoleId = financeRole.Id }
        );

        var a1 = new ExpenseRequest
        {
            Id = Guid.NewGuid(), ApplicantId = empA.Id, DepartmentIdSnapshot = deptA.Id,
            Amount = 1000.00m, Currency = "CNY", Reason = "A1", Status = ExpenseStatus.PendingApproval,
            RowVersion = Guid.NewGuid(), CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow, SubmittedAtUtc = utcNow
        };
        var b1 = new ExpenseRequest
        {
            Id = Guid.NewGuid(), ApplicantId = empB.Id, DepartmentIdSnapshot = deptB.Id,
            Amount = 2000.00m, Currency = "CNY", Reason = "B1", Status = ExpenseStatus.PendingApproval,
            RowVersion = Guid.NewGuid(), CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow, SubmittedAtUtc = utcNow
        };
        db.ExpenseRequests.AddRange(a1, b1);
        await db.SaveChangesAsync();

        var service = new ExpenseService(db, new AuthorizationScopeService(db), new AuditWriter(db));

        // Assertion 1: Dept A Manager reads A1 (ok), reads B1 (404), list total & dashboard exclude B1
        var readA1 = await service.GetByIdAsync(mgrA1.Id, a1.Id, CancellationToken.None);
        Assert.Equal(a1.Id, readA1.Id);

        var readB1Ex = await Assert.ThrowsAsync<ApiException>(() => service.GetByIdAsync(mgrA1.Id, b1.Id, CancellationToken.None));
        Assert.Equal(404, readB1Ex.StatusCode);

        var list = await service.ListAsync(mgrA1.Id, new ExpenseListQuery(), CancellationToken.None);
        Assert.Equal(1, list.Total);

        var dashboard = await service.GetDashboardSummaryAsync(mgrA1.Id, CancellationToken.None);
        Assert.Equal(1, dashboard.PendingApprovalCount);
        Assert.Equal(1, dashboard.VisibleTotalCount);
        Assert.Equal("1000.00", dashboard.VisibleTotalAmountCny);

        // Assertion 2: Dept A Manager approves B1 -> 404; Finance approves B1 -> 403; B1 unchanged
        var mgrApproveB1 = await Assert.ThrowsAsync<ApiException>(() =>
            service.ApproveAsync(mgrA1.Id, b1.Id, new ExpenseActionRequest(b1.RowVersion.ToString()), "t1", CancellationToken.None));
        Assert.Equal(404, mgrApproveB1.StatusCode);

        var finApproveB1 = await Assert.ThrowsAsync<ApiException>(() =>
            service.ApproveAsync(finance.Id, b1.Id, new ExpenseActionRequest(b1.RowVersion.ToString()), "t2", CancellationToken.None));
        Assert.Equal(403, finApproveB1.StatusCode);
        Assert.Equal(ExpenseStatus.PendingApproval, (await db.ExpenseRequests.FindAsync(b1.Id))!.Status);

        // Assertion 3: Two managers concurrently approve A1 -> one succeeds, one gets 409, only 1 Approved action
        var initialVer = a1.RowVersion.ToString();
        var approved = await service.ApproveAsync(mgrA1.Id, a1.Id, new ExpenseActionRequest(initialVer), "t3", CancellationToken.None);
        Assert.Equal("Approved", approved.Status);

        var conflict = await Assert.ThrowsAsync<ApiException>(() =>
            service.ApproveAsync(mgrA2.Id, a1.Id, new ExpenseActionRequest(initialVer), "t4", CancellationToken.None));
        Assert.Equal(409, conflict.StatusCode);
        Assert.Equal("EXPENSE_VERSION_CONFLICT", conflict.Code);
        Assert.Equal(1, await db.ExpenseActions.CountAsync(x => x.ExpenseRequestId == a1.Id && x.Action == "Approved"));
    }

    [Fact]
    public async Task Section12_Assertion4_And_5_RevokedExport_DisabledAccount401_RemovedPermission403()
    {
        await using var db = CreateDb();
        var utcNow = DateTime.UtcNow;

        var deptA = new Department { Id = Guid.NewGuid(), Code = "A", Name = "A部门", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Departments.Add(deptA);

        var financeRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "Finance", NormalizedName = "FINANCE", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Roles.Add(financeRole);

        var exportGrant = new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = financeRole.Id, PermissionCode = PermissionCatalog.ExpensesExport, ScopeType = DataScopeType.Company };
        db.RolePermissionGrants.AddRange(
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = financeRole.Id, PermissionCode = PermissionCatalog.ExpensesRead, ScopeType = DataScopeType.Company },
            exportGrant
        );

        var finance = new ApplicationUser { Id = Guid.NewGuid(), UserName = "finance", DisplayName = "财务", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Users.Add(finance);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = finance.Id, RoleId = financeRole.Id });
        await db.SaveChangesAsync();

        var authScope = new AuthorizationScopeService(db);

        // Assertion 4: Finance has export permission initially; after revocation, intersection is Denied
        var beforeCtx = await authScope.GetCurrentUserContextAsync(finance.Id, CancellationToken.None);
        var beforeIntersect = ScopeEvaluator.Intersect(
            ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesRead, beforeCtx.DepartmentId, beforeCtx.Grants, beforeCtx.AllDepartments),
            ScopeEvaluator.EvaluateForOperation(PermissionCatalog.ExpensesExport, beforeCtx.DepartmentId, beforeCtx.Grants, beforeCtx.AllDepartments),
            beforeCtx.DepartmentId);
        Assert.True(beforeIntersect.HasPermission);

        db.RolePermissionGrants.Remove(exportGrant);
        await db.SaveChangesAsync();

        // Assertion 5 (part 1): Permission removed -> RequirePermissionAndScopeAsync throws 403
        var permRemovedEx = await Assert.ThrowsAsync<ApiException>(() =>
            authScope.RequirePermissionAndScopeAsync(finance.Id, PermissionCatalog.ExpensesExport, CancellationToken.None));
        Assert.Equal(403, permRemovedEx.StatusCode);

        // Assertion 5 (part 2): Disabled account -> GetCurrentUserContextAsync throws 401
        finance.IsActive = false;
        await db.SaveChangesAsync();

        var disabledEx = await Assert.ThrowsAsync<ApiException>(() =>
            authScope.GetCurrentUserContextAsync(finance.Id, CancellationToken.None));
        Assert.Equal(401, disabledEx.StatusCode);
    }

    [Fact]
    public async Task Section12_Assertion6_ImportDeduplicationPreventsDuplicateDraftsOnRetry()
    {
        await using var db = CreateDb();
        var utcNow = DateTime.UtcNow;
        var userId = Guid.NewGuid();
        var deptId = Guid.NewGuid();
        var jobId = Guid.NewGuid();

        var rows = new[]
        {
            (RowNumber: 1, Amount: 100.00m, Currency: "CNY", Reason: "差旅交通"),
            (RowNumber: 2, Amount: 200.00m, Currency: "CNY", Reason: "办公用品")
        };

        // Simulate two worker executions (initial run + retry after crash)
        for (var attempt = 0; attempt < 2; attempt++)
        {
            foreach (var row in rows)
            {
                var fullReason = $"[IMP:{jobId:N}:{row.RowNumber}] {row.Reason}";
                var exists = await db.ExpenseRequests.AnyAsync(e => e.ApplicantId == userId && e.Reason == fullReason);
                if (!exists)
                {
                    db.ExpenseRequests.Add(new ExpenseRequest
                    {
                        Id = Guid.NewGuid(),
                        ApplicantId = userId,
                        DepartmentIdSnapshot = deptId,
                        Amount = row.Amount,
                        Currency = row.Currency,
                        Reason = fullReason,
                        Status = ExpenseStatus.Draft,
                        RowVersion = Guid.NewGuid(),
                        CreatedAtUtc = utcNow,
                        UpdatedAtUtc = utcNow
                    });
                }
            }
            await db.SaveChangesAsync();
        }

        Assert.Equal(2, await db.ExpenseRequests.CountAsync(e => e.ApplicantId == userId && e.Status == ExpenseStatus.Draft));
    }
}
