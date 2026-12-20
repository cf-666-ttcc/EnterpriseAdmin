using DotNetCore.CAP;
using EnterpriseAdmin.Api.Common.IntegrationEvents;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Expenses.Contracts;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Expenses.Services;

internal sealed class ExpenseSubmittedHandler(
    AppDbContext db,
    IAuthorizationScopeService authorization,
    IInbox notifications,
    TimeProvider clock)
    : IIntegrationEventSubscriber<ExpenseSubmitted>, ICapSubscribe
{
    [CapSubscribe(ExpenseSubmitted.EventType)]
    public Task HandleCapAsync(ExpenseSubmitted submitted, [FromCap] CapHeader headers, CancellationToken ct) =>
        HandleAsync(submitted, IntegrationEventScope.FromCapHeaders(ExpenseSubmitted.EventName, headers), ct);

    [AllowUnscopedQuery("Background integration event handler checking pending expense status before computing scoped recipients")]
    public async Task HandleAsync(ExpenseSubmitted submitted, IntegrationEventContext context, CancellationToken ct)
    {
        using var activity = IntegrationEventScope.StartConsumerActivity(context);

        // Ignore a delayed event if the application has already left this approval round.
        if (!await db.ExpenseRequests.AnyAsync(e => e.Id == submitted.ExpenseId && e.RowVersion == submitted.Version
                && e.Status == ExpenseStatus.PendingApproval, ct))
        {
            return;
        }

        var recipients = await authorization.FindAuthorizedUsersAsync(
            new AuthorizedUsersQuery(ExpensesModule.Approve,
            submitted.ApplicantId,
            submitted.DepartmentId,
            []),
            ct);

        var key = $"expense-submitted-{submitted.ExpenseId}-{submitted.Version:N}";
        var notified = await notifications.GetRecipientsAsync(key, ct);
        var message = new NotificationMessage("expense.submitted", new()
        {
            ["applicantName"] = submitted.ApplicantName,
            ["amount"] = submitted.Amount,
            ["currency"] = submitted.Currency
        });

        var createdAtUtc = clock.GetUtcNow().UtcDateTime;
        var staged = false;
        foreach (var id in recipients.Except(notified).Where(id => id != submitted.ApplicantId))
        {
            notifications.Stage(new StageNotificationCommand(
                id,
                string.Empty,
                message,
                $"/expenses/{submitted.ExpenseId}",
                key,
                createdAtUtc));
            staged = true;
        }

        if (staged)
        {
            await db.SaveChangesAsync(ct);
        }
    }
}
