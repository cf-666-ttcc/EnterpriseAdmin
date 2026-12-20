using EnterpriseAdmin.Api.Modules.Audit.Application;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Persistence;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class LoginLogsIntegrationTests
{
    [PostgresFact]
    public async Task ListAndListMine_SortBeforeProjectionAndReturnPagedRows()
    {
        await using var app = PostgresApp.CreateUnseeded();
        await using var db = app.CreateDb();

        var userId = Guid.CreateVersion7();
        var olderId = Guid.CreateVersion7();
        var newerId = Guid.CreateVersion7();
        var now = DateTime.UtcNow;
        db.LoginLogs.AddRange(
            new LoginLog
            {
                Id = olderId,
                UserId = userId,
                UserName = "reader-test",
                EventType = "LoginSuccess",
                TraceId = "login-list-older",
                CreatedAtUtc = now.AddMinutes(-1)
            },
            new LoginLog
            {
                Id = newerId,
                UserId = userId,
                UserName = "reader-test",
                EventType = "LoginSuccess",
                TraceId = "login-list-newer",
                CreatedAtUtc = now
            });
        await db.SaveChangesAsync();

        var reader = new EfLoginLogReader(db);
        var query = new LoginLogReadQuery(1, 20, null, null, null, null, null, null);
        var all = await reader.ListAsync(query, CancellationToken.None);
        var mine = await reader.ListMineAsync(userId, 1, 20, now.AddDays(-1), CancellationToken.None);

        Assert.Equal(2, all.Total);
        Assert.Equal(newerId, all.Items[0].Id);
        Assert.Equal(olderId, all.Items[1].Id);
        Assert.Equal(2, mine.Total);
        Assert.Equal(newerId, mine.Items[0].Id);
        Assert.Equal(olderId, mine.Items[1].Id);
    }
}
