using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;

namespace EnterpriseAdmin.Api.Modules.Expenses.Dtos;

public sealed record ExpenseRequestDto(
    Guid Id,
    Guid ApplicantId,
    string ApplicantName,
    Guid DepartmentIdSnapshot,
    string DepartmentNameSnapshot,
    string Amount,
    [property: OpenApiStringEnum("CNY", "USD", "EUR")] string Currency,
    string Reason,
    [property: OpenApiStringEnum(typeof(ExpenseStatus))] string Status,
    string RowVersion,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    DateTime? SubmittedAtUtc);

public sealed record ExpenseActionDto(
    Guid Id,
    Guid ExpenseRequestId,
    string Action,
    Guid ActorId,
    string ActorName,
    string? Reason,
    DateTime CreatedAtUtc);

public sealed record CreateExpenseRequest(
    [Required(ErrorMessage = "金额不能为空")] string Amount,
    [Required(ErrorMessage = "币种不能为空")] [property: OpenApiStringEnum("CNY", "USD", "EUR")] string Currency,
    [Required(ErrorMessage = "事由不能为空")] [MaxLength(1000, ErrorMessage = "事由不能超过 1000 字")] string Reason);

public sealed record UpdateExpenseRequest(
    [Required(ErrorMessage = "金额不能为空")] string Amount,
    [Required(ErrorMessage = "币种不能为空")] [property: OpenApiStringEnum("CNY", "USD", "EUR")] string Currency,
    [Required(ErrorMessage = "事由不能为空")] [MaxLength(1000, ErrorMessage = "事由不能超过 1000 字")] string Reason,
    [Required(ErrorMessage = "缺少版本号")] string RowVersion);

public sealed record ExpenseActionRequest(
    [Required(ErrorMessage = "缺少版本号")] string RowVersion,
    [MaxLength(1000, ErrorMessage = "原因不能超过 1000 字")] string? Reason = null);

public sealed record ExpenseListQuery(
    int? Page = null,
    int? PageSize = null,
    string? Status = null,
    bool? MineOnly = null,
    bool? PendingApproval = null,
    string? Keyword = null,
    string? SortBy = null,
    string? SortDir = null);

public sealed record DashboardSummaryDto(
    int PendingApprovalCount,
    int MyDraftCount,
    int MyPendingCount,
    int MyApprovedCount,
    int VisibleTotalCount,
    string VisibleTotalAmountCny);
