using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.Organization.Entities;

namespace EnterpriseAdmin.Api.Modules.Expenses.Entities;

public enum ExpenseStatus
{
    Draft = 0,
    PendingApproval = 1,
    Approved = 2,
    Rejected = 3,
    Withdrawn = 4
}

public sealed class ExpenseRequest : IConcurrencyConflictEntity, ISoftDeletable
{
    public Guid Id { get; set; }
    public Guid ApplicantId { get; set; }
    public ApplicationUser Applicant { get; set; } = null!;
    public Guid DepartmentIdSnapshot { get; set; }
    public Department DepartmentSnapshot { get; set; } = null!;
    public decimal Amount { get; set; }
    public string Currency { get; set; } = "CNY";
    public string Reason { get; set; } = string.Empty;
    public Guid? ImportJobId { get; set; }
    public int? ImportRowNumber { get; set; }
    public ExpenseStatus Status { get; set; } = ExpenseStatus.Draft;
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public DateTime? SubmittedAtUtc { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public Guid? DeletedByUserId { get; set; }
    public ICollection<ExpenseAction> Actions { get; set; } = [];

    public string ConcurrencyErrorCode => "EXPENSE_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "申请状态已变更";
    public string ConcurrencyErrorDetail => "数据已被其他操作修改，请刷新后重试。";
}

public sealed class ExpenseAction
{
    public Guid Id { get; set; }
    public Guid ExpenseRequestId { get; set; }
    public ExpenseRequest ExpenseRequest { get; set; } = null!;
    public string Action { get; set; } = string.Empty;
    public Guid ActorId { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string? Reason { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
