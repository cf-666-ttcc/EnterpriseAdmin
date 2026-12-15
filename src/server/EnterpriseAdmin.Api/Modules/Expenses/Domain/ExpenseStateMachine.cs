using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;

namespace EnterpriseAdmin.Api.Modules.Expenses.Domain;

/// <summary>
/// Pure domain state machine for ExpenseRequest lifecycle rules:
/// - Draft: editable/submittable/withdrawable by applicant only.
/// - PendingApproval: approvable/rejectable by in-scope manager (never self); withdrawable by applicant.
/// - Approved / Rejected / Withdrawn: immutable terminal states.
/// </summary>
public static class ExpenseStateMachine
{
    public static bool IsTerminal(ExpenseStatus status) =>
        status is ExpenseStatus.Approved or ExpenseStatus.Rejected or ExpenseStatus.Withdrawn;

    public static void EnsureVersionMatches(Guid currentRowVersion, string? expectedRowVersion)
    {
        if (string.IsNullOrWhiteSpace(expectedRowVersion)
            || !Guid.TryParse(expectedRowVersion, out var parsed)
            || parsed != currentRowVersion)
        {
            throw ApiException.Conflict("EXPENSE_VERSION_CONFLICT", "申请状态已变更", "请刷新最新单据状态后重试。");
        }
    }

    public static void EnsureCanEdit(ExpenseRequest expense, Guid actorId, string? expectedRowVersion)
    {
        // Check ownership BEFORE version to avoid leaking existence/state of other users' expenses
        if (expense.ApplicantId != actorId)
        {
            throw ApiException.Forbidden("EXPENSE_NOT_OWNER", "仅申请人本人可编辑草稿");
        }

        EnsureVersionMatches(expense.RowVersion, expectedRowVersion);

        if (expense.Status != ExpenseStatus.Draft)
        {
            throw ApiException.Conflict("EXPENSE_INVALID_STATUS", "当前状态不允许编辑", "仅草稿状态的费用申请允许编辑。");
        }
    }

    public static void Submit(ExpenseRequest expense, Guid actorId, Guid currentDepartmentId, string? expectedRowVersion, DateTime utcNow)
    {
        if (expense.ApplicantId != actorId)
        {
            throw ApiException.Forbidden("EXPENSE_NOT_OWNER", "仅申请人本人可提交申请");
        }

        EnsureVersionMatches(expense.RowVersion, expectedRowVersion);

        if (expense.Status != ExpenseStatus.Draft)
        {
            throw ApiException.Conflict("EXPENSE_INVALID_STATUS", "仅草稿状态可以提交");
        }

        expense.DepartmentIdSnapshot = currentDepartmentId;
        expense.Status = ExpenseStatus.PendingApproval;
        expense.SubmittedAtUtc = utcNow;
        expense.UpdatedAtUtc = utcNow;
        expense.RowVersion = Guid.NewGuid();
    }

    public static void Approve(ExpenseRequest expense, Guid actorId, string? expectedRowVersion, DateTime utcNow)
    {
        EnsureCanReview(expense, actorId, expectedRowVersion, "仅待审批状态可以执行通过操作");

        expense.Status = ExpenseStatus.Approved;
        expense.UpdatedAtUtc = utcNow;
        expense.RowVersion = Guid.NewGuid();
    }

    public static void Reject(ExpenseRequest expense, Guid actorId, string? reason, string? expectedRowVersion, DateTime utcNow)
    {
        EnsureCanReview(expense, actorId, expectedRowVersion, "仅待审批状态可以执行驳回操作");

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请求参数校验失败", new Dictionary<string, string[]>
            {
                ["reason"] = ["驳回时必须填写驳回原因"]
            });
        }

        expense.Status = ExpenseStatus.Rejected;
        expense.UpdatedAtUtc = utcNow;
        expense.RowVersion = Guid.NewGuid();
    }

    public static void Withdraw(ExpenseRequest expense, Guid actorId, string? expectedRowVersion, DateTime utcNow)
    {
        if (expense.ApplicantId != actorId)
        {
            throw ApiException.Forbidden("EXPENSE_NOT_OWNER", "仅申请人本人可撤回申请");
        }

        EnsureVersionMatches(expense.RowVersion, expectedRowVersion);

        if (IsTerminal(expense.Status))
        {
            throw ApiException.Conflict("EXPENSE_TERMINAL_STATE", "终态单据不可修改");
        }

        if (expense.Status is not (ExpenseStatus.Draft or ExpenseStatus.PendingApproval))
        {
            throw ApiException.Conflict("EXPENSE_INVALID_STATUS", "当前状态不允许撤回");
        }

        expense.Status = ExpenseStatus.Withdrawn;
        expense.UpdatedAtUtc = utcNow;
        expense.RowVersion = Guid.NewGuid();
    }

    public static void SoftDelete(ExpenseRequest expense, Guid actorId, string? expectedRowVersion, DateTime utcNow)
    {
        if (expense.ApplicantId != actorId)
        {
            throw ApiException.Forbidden("EXPENSE_NOT_OWNER", "仅申请人本人可删除申请");
        }

        EnsureVersionMatches(expense.RowVersion, expectedRowVersion);

        if (expense.Status != ExpenseStatus.Draft)
        {
            throw ApiException.Conflict("EXPENSE_INVALID_STATUS", "当前状态不允许删除", "仅草稿状态的费用申请允许删除。");
        }

        expense.IsDeleted = true;
        expense.DeletedAtUtc = utcNow;
        expense.DeletedByUserId = actorId;
        expense.UpdatedAtUtc = utcNow;
        expense.RowVersion = Guid.NewGuid();
    }

    private static void EnsureCanReview(ExpenseRequest expense, Guid actorId, string? expectedRowVersion, string invalidStatusMessage)
    {
        EnsureVersionMatches(expense.RowVersion, expectedRowVersion);

        if (expense.ApplicantId == actorId)
        {
            throw ApiException.Forbidden("EXPENSE_SELF_APPROVAL_FORBIDDEN", "禁止审批本人提交的费用申请");
        }

        if (IsTerminal(expense.Status))
        {
            throw ApiException.Conflict("EXPENSE_TERMINAL_STATE", "终态单据不可修改");
        }

        if (expense.Status != ExpenseStatus.PendingApproval)
        {
            throw ApiException.Conflict("EXPENSE_INVALID_STATUS", invalidStatusMessage);
        }
    }
}
