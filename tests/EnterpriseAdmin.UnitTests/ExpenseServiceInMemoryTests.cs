using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.UnitTests;

public sealed class ExpenseServiceInMemoryTests
{
    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"EnterpriseAdmin_Test_{Guid.NewGuid()}")
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task AcceptanceMatrix_DeptIsolation_Finance403_AndStaleApproval409()
    {
        await using var db = CreateContext();
        var utcNow = DateTime.UtcNow;

        var deptA = new Department { Id = Guid.NewGuid(), Code = "A", Name = "A部门", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var deptB = new Department { Id = Guid.NewGuid(), Code = "B", Name = "B部门", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Departments.AddRange(deptA, deptB);

        var mgrRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "DeptManager", NormalizedName = "DEPTMANAGER", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var financeRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "Finance", NormalizedName = "FINANCE", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Roles.AddRange(mgrRole, financeRole);

        db.RolePermissionGrants.AddRange(
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = mgrRole.Id, PermissionCode = ExpensesModule.Read, ScopeType = DataScopeType.Department },
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = mgrRole.Id, PermissionCode = ExpensesModule.Approve, ScopeType = DataScopeType.Department },
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = financeRole.Id, PermissionCode = ExpensesModule.Read, ScopeType = DataScopeType.Company }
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

        var expenseA1 = new ExpenseRequest
        {
            Id = Guid.NewGuid(), ApplicantId = empA.Id, DepartmentIdSnapshot = deptA.Id,
            Amount = 500.00m, Currency = "CNY", Reason = "A1", Status = ExpenseStatus.PendingApproval,
            RowVersion = Guid.NewGuid(), CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow, SubmittedAtUtc = utcNow
        };
        var expenseB1 = new ExpenseRequest
        {
            Id = Guid.NewGuid(), ApplicantId = empB.Id, DepartmentIdSnapshot = deptB.Id,
            Amount = 800.00m, Currency = "CNY", Reason = "B1", Status = ExpenseStatus.PendingApproval,
            RowVersion = Guid.NewGuid(), CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow, SubmittedAtUtc = utcNow
        };
        db.ExpenseRequests.AddRange(expenseA1, expenseB1);
        await db.SaveChangesAsync();

        var auth = new AuthorizationScopeService(db);
        var queries = new ExpenseQueries(db, auth);
        var service = new ExpenseService(db, auth, new AuditWriter(db), new NotificationWriter(db), new OutboxWriter(db, System.Threading.Channels.Channel.CreateBounded<bool>(1)));

        // 1. Dept A manager sees A1 only (total = 1), gets 404 for B1 read & approve
        var listA = await queries.ListAsync(mgrA1.Id, new ExpenseListQuery(), CancellationToken.None);
        Assert.Equal(1, listA.Total);
        Assert.Equal(expenseA1.Id, listA.Items[0].Id);

        var readB1Ex = await Assert.ThrowsAsync<ApiException>(() => queries.GetByIdAsync(mgrA1.Id, expenseB1.Id, CancellationToken.None));
        Assert.Equal(404, readB1Ex.StatusCode);

        var approveB1Ex = await Assert.ThrowsAsync<ApiException>(() =>
            service.ApproveAsync(mgrA1.Id, expenseB1.Id, new ExpenseActionRequest(expenseB1.RowVersion.ToString()), "t1", CancellationToken.None));
        Assert.Equal(404, approveB1Ex.StatusCode);

        // 2. Finance lacks expenses.approve -> gets 403 and B1 remains PendingApproval
        var financeApproveEx = await Assert.ThrowsAsync<ApiException>(() =>
            service.ApproveAsync(finance.Id, expenseB1.Id, new ExpenseActionRequest(expenseB1.RowVersion.ToString()), "t2", CancellationToken.None));
        Assert.Equal(403, financeApproveEx.StatusCode);
        Assert.Equal(ExpenseStatus.PendingApproval, (await db.ExpenseRequests.FindAsync(expenseB1.Id))!.Status);

        // 3. Two managers sequentially approve A1 using the same initial RowVersion -> first succeeds, second gets 409
        var initialVersion = expenseA1.RowVersion.ToString();
        var approved = await service.ApproveAsync(mgrA1.Id, expenseA1.Id, new ExpenseActionRequest(initialVersion), "t3", CancellationToken.None);
        Assert.Equal("Approved", approved.Status);

        var secondApproveEx = await Assert.ThrowsAsync<ApiException>(() =>
            service.ApproveAsync(mgrA2.Id, expenseA1.Id, new ExpenseActionRequest(initialVersion), "t4", CancellationToken.None));
        Assert.Equal(409, secondApproveEx.StatusCode);
        Assert.Equal("EXPENSE_VERSION_CONFLICT", secondApproveEx.Code);

        // Exactly one audit event for expenses.approve
        Assert.Equal(1, await db.AuditEvents.CountAsync(a => a.Action == "expenses.approve" && a.ResourceId == expenseA1.Id.ToString()));
    }
}
