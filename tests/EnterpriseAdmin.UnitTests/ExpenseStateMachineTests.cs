using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Expenses.Domain;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;

namespace EnterpriseAdmin.UnitTests;

public sealed class ExpenseStateMachineTests
{
    private static ExpenseRequest CreateDraft(Guid applicantId, Guid deptId) => new()
    {
        Id = Guid.NewGuid(),
        ApplicantId = applicantId,
        DepartmentIdSnapshot = deptId,
        Amount = 1280.50m,
        Currency = "CNY",
        Reason = "测试费用",
        Status = ExpenseStatus.Draft,
        RowVersion = Guid.NewGuid(),
        CreatedAtUtc = DateTime.UtcNow,
        UpdatedAtUtc = DateTime.UtcNow
    };

    [Fact]
    public void Submit_FromDraft_TransitionsToPendingApproval_AndFreezesDepartment()
    {
        var applicantId = Guid.NewGuid();
        var oldDept = Guid.NewGuid();
        var currentDept = Guid.NewGuid();
        var expense = CreateDraft(applicantId, oldDept);
        var originalVersion = expense.RowVersion;

        ExpenseStateMachine.Submit(expense, applicantId, currentDept, originalVersion.ToString(), DateTime.UtcNow);

        Assert.Equal(ExpenseStatus.PendingApproval, expense.Status);
        Assert.Equal(currentDept, expense.DepartmentIdSnapshot);
        Assert.NotNull(expense.SubmittedAtUtc);
        Assert.NotEqual(originalVersion, expense.RowVersion);
    }

    [Fact]
    public void Approve_BySelf_ThrowsForbidden_EvenIfApplicantIsManager()
    {
        var userId = Guid.NewGuid();
        var expense = CreateDraft(userId, Guid.NewGuid());
        expense.Status = ExpenseStatus.PendingApproval;

        var ex = Assert.Throws<ApiException>(() =>
            ExpenseStateMachine.Approve(expense, userId, expense.RowVersion.ToString(), DateTime.UtcNow));

        Assert.Equal(403, ex.StatusCode);
        Assert.Equal("EXPENSE_SELF_APPROVAL_FORBIDDEN", ex.Code);
        Assert.Equal(ExpenseStatus.PendingApproval, expense.Status);
    }

    [Fact]
    public void Approve_WithStaleRowVersion_Throws409Conflict()
    {
        var applicantId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var expense = CreateDraft(applicantId, Guid.NewGuid());
        expense.Status = ExpenseStatus.PendingApproval;
        var staleVersion = Guid.NewGuid().ToString();

        var ex = Assert.Throws<ApiException>(() =>
            ExpenseStateMachine.Approve(expense, managerId, staleVersion, DateTime.UtcNow));

        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("EXPENSE_VERSION_CONFLICT", ex.Code);
    }

    [Fact]
    public void Reject_WithoutReason_Throws400ValidationError()
    {
        var applicantId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var expense = CreateDraft(applicantId, Guid.NewGuid());
        expense.Status = ExpenseStatus.PendingApproval;

        var ex = Assert.Throws<ApiException>(() =>
            ExpenseStateMachine.Reject(expense, managerId, "   ", expense.RowVersion.ToString(), DateTime.UtcNow));

        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("VALIDATION_ERROR", ex.Code);
        Assert.NotNull(ex.Errors);
        Assert.True(ex.Errors!.ContainsKey("reason"));
    }

    [Theory]
    [InlineData(ExpenseStatus.Approved)]
    [InlineData(ExpenseStatus.Rejected)]
    [InlineData(ExpenseStatus.Withdrawn)]
    public void TerminalStates_CannotBeApprovedOrWithdrawn(ExpenseStatus terminalStatus)
    {
        var applicantId = Guid.NewGuid();
        var managerId = Guid.NewGuid();
        var expense = CreateDraft(applicantId, Guid.NewGuid());
        expense.Status = terminalStatus;

        var approveEx = Assert.Throws<ApiException>(() =>
            ExpenseStateMachine.Approve(expense, managerId, expense.RowVersion.ToString(), DateTime.UtcNow));
        Assert.Equal(409, approveEx.StatusCode);

        var withdrawEx = Assert.Throws<ApiException>(() =>
            ExpenseStateMachine.Withdraw(expense, applicantId, expense.RowVersion.ToString(), DateTime.UtcNow));
        Assert.Equal(409, withdrawEx.StatusCode);
    }
}
