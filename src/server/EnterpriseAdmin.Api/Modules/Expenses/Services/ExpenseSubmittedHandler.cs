using System.Text.Json;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Expenses.Contracts;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Expenses.Services;

internal sealed class ExpenseSubmittedHandler(AppDbContext db, IAuthorizationScopeService authorization,
    NotificationWriter notifications) : IOutboxHandler
{
    [AllowUnscopedQuery("Background outbox handler checking pending expense status before computing scoped recipients")]
    public async Task HandleAsync(string payloadJson, DateTime createdAtUtc, CancellationToken ct)
    {
        var submitted = JsonSerializer.Deserialize<ExpenseSubmitted>(payloadJson)
            ?? throw new JsonException("Expense submission event is missing.");
        // Ignore a delayed event if the application has already left this approval round.
        if (!await db.ExpenseRequests.AnyAsync(e => e.Id == submitted.ExpenseId && e.RowVersion == submitted.Version
                && e.Status == ExpenseStatus.PendingApproval, ct)) return;

        var departments = await db.Departments.AsNoTracking().Select(d => new DepartmentLink(d.Id, d.ParentId)).ToListAsync(ct);
        var recipients = await authorization.FindAuthorizedUsersAsync(ExpensesModule.Approve, submitted.ApplicantId,
            submitted.DepartmentId, departments, ct);
        var key = $"expense-submitted-{submitted.ExpenseId}-{submitted.Version:N}";
        var notified = await db.Notifications.Where(n => n.EventKey == key).Select(n => n.RecipientId).ToListAsync(ct);
        foreach (var id in recipients.Except(notified).Where(id => id != submitted.ApplicantId))
            notifications.Stage(id, submitted.Title, $"/expenses/{submitted.ExpenseId}", key, createdAtUtc);
    }
}
