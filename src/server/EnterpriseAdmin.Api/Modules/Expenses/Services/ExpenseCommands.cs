using EnterpriseAdmin.Api.Modules.Expenses.Dtos;

namespace EnterpriseAdmin.Api.Modules.Expenses.Services;

public sealed record ExpenseListCommand(Guid CurrentUserId, ExpenseListQuery Query);

public sealed record ExpenseLookupQuery(Guid CurrentUserId, Guid ExpenseId);

public sealed record CreateExpenseCommand(Guid CurrentUserId, CreateExpenseRequest Request, string TraceId);

public sealed record UpdateExpenseCommand(
    Guid CurrentUserId,
    Guid ExpenseId,
    UpdateExpenseRequest Request,
    string TraceId);

public sealed record ExpenseActionCommand(
    Guid CurrentUserId,
    Guid ExpenseId,
    ExpenseActionRequest Request,
    string TraceId);

public sealed record DeleteExpenseCommand(Guid CurrentUserId, Guid ExpenseId, string? RowVersion, string TraceId);
