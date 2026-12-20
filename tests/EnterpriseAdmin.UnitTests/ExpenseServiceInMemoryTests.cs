using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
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
        var service = new ExpenseService(db, auth, new AuditWriter(db), new NotificationWriter(db, []), new StubIntegrationEventBus());

        // 1. Dept A manager sees A1 only (total = 1), gets 404 for B1 read & approve
        var listA = await queries.ListAsync(new ExpenseListCommand(mgrA1.Id, new ExpenseListQuery()), CancellationToken.None);
        Assert.Equal(1, listA.Total);
        Assert.Equal(expenseA1.Id, listA.Items[0].Id);

        var readB1Ex = await Assert.ThrowsAsync<ApiException>(() => queries.GetByIdAsync(new ExpenseLookupQuery(mgrA1.Id, expenseB1.Id), CancellationToken.None));
        Assert.Equal(404, readB1Ex.StatusCode);

        var approveB1Ex = await Assert.ThrowsAsync<ApiException>(() =>
            service.ApproveAsync(new ExpenseActionCommand(mgrA1.Id, expenseB1.Id, new ExpenseActionRequest(expenseB1.RowVersion.ToString()), "t1"), CancellationToken.None));
        Assert.Equal(404, approveB1Ex.StatusCode);

        // 2. Finance lacks expenses.approve -> gets 403 and B1 remains PendingApproval
        var financeApproveEx = await Assert.ThrowsAsync<ApiException>(() =>
            service.ApproveAsync(new ExpenseActionCommand(finance.Id, expenseB1.Id, new ExpenseActionRequest(expenseB1.RowVersion.ToString()), "t2"), CancellationToken.None));
        Assert.Equal(403, financeApproveEx.StatusCode);
        Assert.Equal(ExpenseStatus.PendingApproval, (await db.ExpenseRequests.FindAsync(expenseB1.Id))!.Status);

        // 3. Two managers sequentially approve A1 using the same initial RowVersion -> first succeeds, second gets 409
        var initialVersion = expenseA1.RowVersion.ToString();
        var approved = await service.ApproveAsync(new ExpenseActionCommand(mgrA1.Id, expenseA1.Id, new ExpenseActionRequest(initialVersion), "t3"), CancellationToken.None);
        Assert.Equal("Approved", approved.Status);

        var secondApproveEx = await Assert.ThrowsAsync<ApiException>(() =>
            service.ApproveAsync(new ExpenseActionCommand(mgrA2.Id, expenseA1.Id, new ExpenseActionRequest(initialVersion), "t4"), CancellationToken.None));
        Assert.Equal(409, secondApproveEx.StatusCode);
        Assert.Equal("EXPENSE_VERSION_CONFLICT", secondApproveEx.Code);

        // Exactly one audit event for expenses.approve
        Assert.Equal(1, await db.AuditEvents.CountAsync(a => a.Action == "expenses.approve" && a.ResourceId == expenseA1.Id.ToString()));
        var notification = await db.Notifications.SingleAsync();
        Assert.Equal(empA.Id, notification.RecipientId);
        Assert.Equal($"/expenses/{expenseA1.Id}", notification.LinkUrl);
        var message = JsonSerializer.Deserialize<NotificationMessage>(notification.MessageJson!)!;
        Assert.Equal("expense.approved", message.Key);
        Assert.Empty(message.Parameters);
    }

    [Fact]
    public async Task SoftDelete_DraftOnly_EnforcesOwnerVersionAndHidesFromQueriesAndActions()
    {
        await using var db = CreateContext();
        var utcNow = DateTime.UtcNow;

        var deptA = new Department { Id = Guid.NewGuid(), Code = "A", Name = "A部门", IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Departments.Add(deptA);

        var empRole = new ApplicationRole { Id = Guid.NewGuid(), Name = "Employee", NormalizedName = "EMPLOYEE", CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Roles.Add(empRole);
        db.RolePermissionGrants.AddRange(
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = empRole.Id, PermissionCode = ExpensesModule.Read, ScopeType = DataScopeType.Self },
            new RolePermissionGrant { Id = Guid.NewGuid(), RoleId = empRole.Id, PermissionCode = ExpensesModule.Create, ScopeType = DataScopeType.Self }
        );

        var empA1 = new ApplicationUser { Id = Guid.NewGuid(), UserName = "emp.a1", DisplayName = "员工1", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        var empA2 = new ApplicationUser { Id = Guid.NewGuid(), UserName = "emp.a2", DisplayName = "员工2", DepartmentId = deptA.Id, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow };
        db.Users.AddRange(empA1, empA2);
        db.UserRoles.AddRange(
            new IdentityUserRole<Guid> { UserId = empA1.Id, RoleId = empRole.Id },
            new IdentityUserRole<Guid> { UserId = empA2.Id, RoleId = empRole.Id }
        );
        await db.SaveChangesAsync();

        var auth = new AuthorizationScopeService(db);
        var queries = new ExpenseQueries(db, auth);
        var dashboard = new DashboardQuery(db, auth);
        var service = new ExpenseService(db, auth, new AuditWriter(db), new NotificationWriter(db, []), new StubIntegrationEventBus());

        var draft = await service.CreateAsync(new CreateExpenseCommand(empA1.Id, new CreateExpenseRequest("120.00", "CNY", "待删草稿"), "t-create"), CancellationToken.None);
        var pending = await service.CreateAsync(new CreateExpenseCommand(empA1.Id, new CreateExpenseRequest("200.00", "CNY", "已提交单据"), "t-create2"), CancellationToken.None);
        pending = await service.SubmitAsync(new ExpenseActionCommand(empA1.Id, pending.Id, new ExpenseActionRequest(pending.RowVersion), "t-submit"), CancellationToken.None);

        // Non-owner -> 404
        var exOther = await Assert.ThrowsAsync<ApiException>(() =>
            service.DeleteAsync(new DeleteExpenseCommand(empA2.Id, draft.Id, draft.RowVersion, "t-other"), CancellationToken.None));
        Assert.Equal(404, exOther.StatusCode);

        // Non-draft -> 409
        var exPending = await Assert.ThrowsAsync<ApiException>(() =>
            service.DeleteAsync(new DeleteExpenseCommand(empA1.Id, pending.Id, pending.RowVersion, "t-pending"), CancellationToken.None));
        Assert.Equal(409, exPending.StatusCode);
        Assert.Equal("EXPENSE_INVALID_STATUS", exPending.Code);

        // Stale RowVersion -> 409
        var exStale = await Assert.ThrowsAsync<ApiException>(() =>
            service.DeleteAsync(new DeleteExpenseCommand(empA1.Id, draft.Id, Guid.NewGuid().ToString(), "t-stale"), CancellationToken.None));
        Assert.Equal(409, exStale.StatusCode);
        Assert.Equal("EXPENSE_VERSION_CONFLICT", exStale.Code);

        // Valid soft delete
        await service.DeleteAsync(new DeleteExpenseCommand(empA1.Id, draft.Id, draft.RowVersion, "t-del"), CancellationToken.None);

        var list = await queries.ListAsync(new ExpenseListCommand(empA1.Id, new ExpenseListQuery()), CancellationToken.None);
        Assert.Single(list.Items);
        Assert.Equal(pending.Id, list.Items[0].Id);

        var summary = await dashboard.GetDashboardSummaryAsync(empA1.Id, CancellationToken.None);
        Assert.Equal(0, summary.MyDraftCount);
        Assert.Equal(1, summary.MyPendingCount);

        var exGet = await Assert.ThrowsAsync<ApiException>(() => queries.GetByIdAsync(new ExpenseLookupQuery(empA1.Id, draft.Id), CancellationToken.None));
        Assert.Equal(404, exGet.StatusCode);

        var exTimeline = await Assert.ThrowsAsync<ApiException>(() => queries.GetTimelineAsync(new ExpenseLookupQuery(empA1.Id, draft.Id), CancellationToken.None));
        Assert.Equal(404, exTimeline.StatusCode);

        // Child ExpenseAction is also hidden by SoftDelete filter, yet preserved when ignoring filter
        Assert.Empty(await db.ExpenseActions.Where(a => a.ExpenseRequestId == draft.Id).ToListAsync());
        Assert.Equal(2, await db.ExpenseActions.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).CountAsync(a => a.ExpenseRequestId == draft.Id));
        var deletedEntity = await db.ExpenseRequests.IgnoreQueryFilters([QueryFilterNames.SoftDelete]).SingleAsync(e => e.Id == draft.Id);
        Assert.True(deletedEntity.IsDeleted);
        Assert.Equal(empA1.Id, deletedEntity.DeletedByUserId);
    }
}
