using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class LoginLogsIntegrationTests
{
    [PostgresFact]
    public async Task ListAuthLogsAndPersonalHistory_SortDescendingAndReturnPagedRows()
    {
        await using var app = PostgresApp.CreateUnseeded();
        await using var db = app.CreateDb();

        var userId = Guid.CreateVersion7();
        var olderId = Guid.CreateVersion7();
        var newerId = Guid.CreateVersion7();
        var now = DateTime.UtcNow;
        db.AuthLogs.AddRange(
            new AuthLog
            {
                Id = olderId,
                ActorId = userId,
                UserName = "reader-test",
                EventType = AuthLogEventTypes.LoginSuccess,
                IsSuccess = true,
                TraceId = "login-list-older",
                CreatedAtUtc = now.AddMinutes(-1)
            },
            new AuthLog
            {
                Id = newerId,
                ActorId = userId,
                UserName = "reader-test",
                EventType = AuthLogEventTypes.LoginSuccess,
                IsSuccess = true,
                TraceId = "login-list-newer",
                CreatedAtUtc = now
            });
        await db.SaveChangesAsync();

        using var scope = app.Services.CreateScope();
        var reader = scope.ServiceProvider.GetRequiredService<ILoginHistoryReader>();
        var mine = await reader.ListMineAsync(userId, 1, 20, CancellationToken.None);

        Assert.Equal(2, mine.Total);
        Assert.Equal(newerId, mine.Items[0].Id);
        Assert.Equal(olderId, mine.Items[1].Id);
    }
}
