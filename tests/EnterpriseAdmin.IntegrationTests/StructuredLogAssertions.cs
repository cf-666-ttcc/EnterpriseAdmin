using System.Linq.Expressions;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.IntegrationTests;

internal static class StructuredLogAssertions
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    public static Task<List<AuditEvent>> WaitForAuditEventsAsync(
        AppDbContext db,
        Expression<Func<AuditEvent, bool>> predicate,
        int expectedCount) =>
        WaitForAsync(() => db.AuditEvents.AsNoTracking().Where(predicate).ToListAsync(), expectedCount);

    public static Task<List<AppEventLog>> WaitForEventLogsAsync(
        AppDbContext db,
        Expression<Func<AppEventLog, bool>> predicate,
        int expectedCount) =>
        WaitForAsync(() => db.EventLogs.AsNoTracking().Where(predicate).ToListAsync(), expectedCount);

    private static async Task<List<T>> WaitForAsync<T>(Func<Task<List<T>>> query, int expectedCount)
    {
        var deadline = DateTime.UtcNow + Timeout;
        List<T> results;
        do
        {
            results = await query();
            if (results.Count >= expectedCount)
            {
                return results;
            }

            await Task.Delay(PollInterval);
        }
        while (DateTime.UtcNow < deadline);

        return results;
    }
}
