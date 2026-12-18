using EnterpriseAdmin.Api.Common.IntegrationEvents;

namespace EnterpriseAdmin.Api.Modules.Expenses.Contracts;

public sealed record ExpenseSubmitted(
    Guid ExpenseId,
    Guid Version,
    Guid ApplicantId,
    Guid DepartmentId,
    string ApplicantName,
    string Amount,
    string Currency) : IIntegrationEvent
{
    public const string EventType = "expenses.submitted.v1";
    public static string EventName => EventType;
}
