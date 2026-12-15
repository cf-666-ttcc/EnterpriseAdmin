using System.Net.Http.Json;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Modules.Expenses.Contracts;
using EnterpriseAdmin.Api.Modules.Expenses.Dtos;
using EnterpriseAdmin.Api.Modules.Expenses.Jobs;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class RecoveryTests
{
    [PostgresFact]
    public async Task ExpiredLease_OnlyOneHeavyWorkerTakesOver_AndOldOwnerCannotPublish()
    {
        await using var app = new PostgresApp();
        await using var original = app.CreateDb();
        await using var first = app.CreateDb();
        await using var second = app.CreateDb();
        var metrics = app.Services.GetRequiredService<AppMetrics>();
        var start = new DateTime(2026, 12, 15, 0, 0, 0, DateTimeKind.Utc);
        var job = new BackgroundJob
        {
            OwnerId = await original.Users.Select(u => u.Id).FirstAsync(), JobType = ExpenseExportHandler.JobType,
            CreatedAtUtc = start, UpdatedAtUtc = start
        };
        original.Jobs.Add(job);
        await original.SaveChangesAsync();
        var old = await JobProcessor.TryClaimNextJobAsync(original, start, metrics, default, leaseSeconds: 30);
        var expiry = start.AddSeconds(30);
        Assert.Equal(expiry, old!.LeaseUntilUtc);
        Assert.Null(await JobProcessor.TryClaimNextJobAsync(first, expiry.AddMilliseconds(-1), metrics, default));
        string[] heavyTypes = [job.JobType];
        Assert.Null(await JobProcessor.TryClaimNextJobAsync(first, expiry, metrics, default, false, heavyTypes));
        var claims = await Task.WhenAll(
            JobProcessor.TryClaimNextJobAsync(first, expiry, metrics, default, true, heavyTypes),
            JobProcessor.TryClaimNextJobAsync(second, expiry, metrics, default, true, heavyTypes));
        var winner = Assert.Single(claims.OfType<BackgroundJob>());
        Assert.Equal(job.Id, winner.Id);
        Assert.Equal(2, winner.Attempts);
        Assert.NotEqual(old.RowVersion, winner.RowVersion);
        old.Status = BackgroundJobStatus.Succeeded;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => original.SaveChangesAsync());
        await original.Entry(old).ReloadAsync();
        Assert.Equal(BackgroundJobStatus.Running, old.Status);
        Assert.Equal(winner.RowVersion, old.RowVersion);
        Assert.Equal(winner.LeaseUntilUtc, old.LeaseUntilUtc);
    }

    [PostgresFact]
    public async Task ExpenseSubmission_ReclaimsExpiredOutboxLease_AndReplayPreservesOneNotificationPerApprover()
    {
        await using var app = new PostgresApp();
        using var employee = await app.LoginAsync("emp.a");
        await using var db = app.CreateDb();
        var dispatcher = app.Services.GetRequiredService<OutboxDispatcherService>();
        var managerId = await db.Users.Where(u => u.UserName == "mgr.a").Select(u => u.Id).SingleAsync();
        var created = await employee.PostAsJsonAsync("/api/v1/expenses", new CreateExpenseRequest("23.00", "CNY", "Outbox replay"));
        var draft = await created.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<ExpenseRequestDto>();
        var submitted = await employee.PostAsJsonAsync($"/api/v1/expenses/{draft!.Id}/submit", new ExpenseActionRequest(draft.RowVersion));
        submitted.EnsureSuccessStatusCode();
        var message = await db.OutboxMessages.SingleAsync();
        Assert.Equal(ExpenseSubmitted.EventType, message.EventType);
        Assert.Null(message.ProcessedAtUtc);
        var notifications = db.Notifications.AsNoTracking().Where(n => n.LinkUrl == $"/expenses/{draft.Id}");
        Assert.False(await notifications.AnyAsync());

        // Simulate a dispatcher that claimed the event and stopped before saving the notification.
        var abandoned = Guid.NewGuid();
        message.LeaseToken = abandoned;
        message.Attempts = 1;
        message.AvailableAtUtc = message.CreatedAtUtc.AddHours(1);
        await db.SaveChangesAsync();
        Assert.False(await dispatcher.DispatchNextAsync(default));
        message.AvailableAtUtc = message.CreatedAtUtc;
        await db.SaveChangesAsync();
        var dispatched = await Task.WhenAll(dispatcher.DispatchNextAsync(default), dispatcher.DispatchNextAsync(default));
        Assert.Single(dispatched, claimed => claimed);
        await db.Entry(message).ReloadAsync();
        Assert.NotNull(message.ProcessedAtUtc);
        Assert.NotEqual(abandoned, message.LeaseToken);
        Assert.Equal(2, message.Attempts);
        var notification = await notifications.SingleAsync();
        Assert.Equal(managerId, notification.RecipientId);

        message.ProcessedAtUtc = null;
        message.AvailableAtUtc = message.CreatedAtUtc;
        await db.SaveChangesAsync();
        Assert.True(await dispatcher.DispatchNextAsync(default));
        await db.Entry(message).ReloadAsync();
        Assert.Equal(3, message.Attempts);
        Assert.NotNull(message.ProcessedAtUtc);
        Assert.Equal(notification.Id, (await notifications.SingleAsync()).Id);
        Assert.False(await dispatcher.DispatchNextAsync(default));
    }
}
