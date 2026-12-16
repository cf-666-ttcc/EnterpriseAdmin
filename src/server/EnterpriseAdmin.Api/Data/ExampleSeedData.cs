using EnterpriseAdmin.Api.Modules.Expenses;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

public static partial class SeedData
{
    static partial void SeedExampleModules(SeedContext context, ref Task? seedTask)
    {
        seedTask = SeedExampleModulesAsync(context);
    }

    private static async Task SeedExampleModulesAsync(SeedContext ctx)
    {
        var db = ctx.Db;
        var utcNow = ctx.UtcNow;

        var deptManagerRole = await EnsureRoleAsync(ctx.RoleManager, "DeptManager", "部门主管", false, utcNow);
        var financeRole = await EnsureRoleAsync(ctx.RoleManager, "Finance", "财务", false, utcNow);

        await EnsureGrantAsync(db, ctx.EmployeeRole.Id, ExpensesModule.Read, DataScopeType.Self, false);
        await EnsureGrantAsync(db, ctx.EmployeeRole.Id, ExpensesModule.Create, DataScopeType.Self, false);

        await EnsureGrantAsync(db, deptManagerRole.Id, ExpensesModule.Read, DataScopeType.Department, false);
        await EnsureGrantAsync(db, deptManagerRole.Id, ExpensesModule.Create, DataScopeType.Self, false);
        await EnsureGrantAsync(db, deptManagerRole.Id, ExpensesModule.Approve, DataScopeType.Department, false);
        await EnsureGrantAsync(db, deptManagerRole.Id, OrganizationModule.DepartmentsRead, DataScopeType.Department, false);
        await EnsureGrantAsync(db, deptManagerRole.Id, OrganizationModule.PositionsRead, DataScopeType.Department, false);

        await EnsureGrantAsync(db, financeRole.Id, ExpensesModule.Read, DataScopeType.Company, false);
        await EnsureGrantAsync(db, financeRole.Id, ExpensesModule.Export, DataScopeType.Company, false);
        await EnsureGrantAsync(db, financeRole.Id, OrganizationModule.DepartmentsRead, DataScopeType.Company, false);

        await db.SaveChangesAsync();

        await EnsureUserAsync(ctx.UserManager, "mgr.a", "A部门主管", "mgr.a@example.local", ctx.DeptA.Id, ctx.SeedPassword, ["DeptManager"], utcNow);
        await EnsureUserAsync(ctx.UserManager, "mgr.b", "B部门主管", "mgr.b@example.local", ctx.DeptB.Id, ctx.SeedPassword, ["DeptManager"], utcNow);
        await EnsureUserAsync(ctx.UserManager, "finance", "财务专员", "finance@example.local", ctx.Headquarters.Id, ctx.SeedPassword, ["Finance"], utcNow);

        await EnsureSampleExpenseAsync(db, ctx.EmpA, ctx.DeptA.Id, 1280.50m, "CNY", "[A1] 研发部云主机测试费用报销", utcNow);
        await EnsureSampleExpenseAsync(db, ctx.EmpB, ctx.DeptB.Id, 3500.00m, "CNY", "[B1] 市场部展会物料采购费用", utcNow);

        if (!await db.DictionaryTypes.AnyAsync(d => d.Code == "expense_category"))
        {
            var dictType = new DictionaryType
            {
                Id = Guid.CreateVersion7(),
                Code = "expense_category",
                Name = "费用类别",
                Description = "费用申请业务分类",
                IsActive = true,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };
            db.DictionaryTypes.Add(dictType);
            db.DictionaryItems.AddRange(
                new DictionaryItem { Id = Guid.CreateVersion7(), DictionaryTypeId = dictType.Id, Value = "cloud", Label = "云资源与服务器", SortOrder = 1, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow },
                new DictionaryItem { Id = Guid.CreateVersion7(), DictionaryTypeId = dictType.Id, Value = "travel", Label = "差旅交通", SortOrder = 2, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow },
                new DictionaryItem { Id = Guid.CreateVersion7(), DictionaryTypeId = dictType.Id, Value = "marketing", Label = "市场推广", SortOrder = 3, IsActive = true, CreatedAtUtc = utcNow, UpdatedAtUtc = utcNow }
            );
        }

        await db.SaveChangesAsync();
    }

    private static async Task EnsureSampleExpenseAsync(
        AppDbContext db, ApplicationUser applicant, Guid deptId, decimal amount, string currency, string reason, DateTime utcNow)
    {
        var exists = await db.ExpenseRequests.AnyAsync(e => e.Reason == reason);
        if (exists)
        {
            return;
        }

        var expense = new ExpenseRequest
        {
            Id = Guid.CreateVersion7(),
            ApplicantId = applicant.Id,
            DepartmentIdSnapshot = deptId,
            Amount = amount,
            Currency = currency,
            Reason = reason,
            Status = ExpenseStatus.PendingApproval,
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            SubmittedAtUtc = utcNow
        };
        db.ExpenseRequests.Add(expense);
        db.ExpenseActions.Add(new ExpenseAction
        {
            Id = Guid.CreateVersion7(),
            ExpenseRequestId = expense.Id,
            Action = "Submitted",
            ActorId = applicant.Id,
            ActorName = applicant.DisplayName,
            CreatedAtUtc = utcNow
        });
    }
}
