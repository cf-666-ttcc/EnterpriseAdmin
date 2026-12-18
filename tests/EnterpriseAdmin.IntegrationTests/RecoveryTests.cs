using System.Net.Http.Json;
using EnterpriseAdmin.Api.Common.IntegrationEvents;
using EnterpriseAdmin.Api.Modules.Expenses.Contracts;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class RecoveryTests
{
    [PostgresFact]
    public async Task ExpenseSubmission_PublishesViaCapOutbox_AndReplayPreservesOneNotificationPerApprover()
    {
        await using var app = new PostgresApp();
        using var employee = await app.LoginAsync("emp.a");
        await using var db = app.CreateDb();
        var managerId = await db.Users.Where(u => u.UserName == "mgr.a").Select(u => u.Id).SingleAsync();
        var created = await employee.PostAsJsonAsync("/api/v1/expenses", new CreateExpenseRequest("23.00", "CNY", "Outbox replay"));
        var draft = await created.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ExpenseRequestDto>();
        var submitted = await employee.PostAsJsonAsync($"/api/v1/expenses/{draft!.Id}/submit", new ExpenseActionRequest(draft.RowVersion));
        submitted.EnsureSuccessStatusCode();

        // Wait for CAP InMemoryMessageQueue + Postgres Outbox to deliver to ExpenseSubmittedHandler.
        var notifications = db.Notifications.AsNoTracking().Where(n => n.LinkUrl == $"/expenses/{draft.Id}");
        var managerNotifications = notifications.Where(n => n.RecipientId == managerId);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (DateTime.UtcNow < deadline && !await managerNotifications.AnyAsync())
        {
            await Task.Delay(50);
        }

        var notification = await managerNotifications.SingleAsync();
        Assert.Equal(managerId, notification.RecipientId);

        // Verify CAP PostgreSQL published table recorded the integration event.
        await using var conn = new Npgsql.NpgsqlConnection(db.Database.GetConnectionString());
        await conn.OpenAsync();
        var capSchema = new Npgsql.NpgsqlCommandBuilder().QuoteIdentifier($"{app.SchemaName}_cap");
        await using var cmd = new Npgsql.NpgsqlCommand($"""
            SELECT count(*)::int FROM {capSchema}.published WHERE "Name" = @name
            """, conn);
        cmd.Parameters.AddWithValue("name", ExpenseSubmitted.EventType);
        var publishedCount = (int)(await cmd.ExecuteScalarAsync())!;
        Assert.Equal(1, publishedCount);

        // Replay the same ExpenseSubmitted event directly -> handler idempotency preserves 1 notification per approver.
        var entity = await db.ExpenseRequests.AsNoTracking().Include(e => e.Applicant).SingleAsync(e => e.Id == draft.Id);
        var evt = new ExpenseSubmitted(
            entity.Id,
            entity.RowVersion,
            entity.ApplicantId,
            entity.DepartmentIdSnapshot,
            entity.Applicant.DisplayName,
            entity.Amount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture),
            entity.Currency);
        using var scope = app.Services.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<ExpenseSubmittedHandler>();
        await handler.HandleAsync(evt, new IntegrationEventContext(ExpenseSubmitted.EventName, Guid.NewGuid().ToString("N"), null, null), default);

        Assert.Equal(notification.Id, (await managerNotifications.SingleAsync()).Id);
        var perApproverCounts = await notifications.GroupBy(n => n.RecipientId).Select(g => g.Count()).ToListAsync();
        Assert.All(perApproverCounts, count => Assert.Equal(1, count));
    }
}
