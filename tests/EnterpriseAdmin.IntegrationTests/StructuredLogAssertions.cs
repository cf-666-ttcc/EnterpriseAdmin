using System.Linq.Expressions;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Logging.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.IntegrationTests;

internal static class StructuredLogAssertions
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    public static Task<List<AccessLog>> WaitForAccessLogsAsync(
        AppDbContext db,
        Expression<Func<AccessLog, bool>> predicate,
        int expectedCount) =>
        WaitForAsync(() => db.AccessLogs.AsNoTracking().Where(predicate).ToListAsync(), expectedCount);

    public static Task<List<OperationLog>> WaitForOperationLogsAsync(
        AppDbContext db,
        Expression<Func<OperationLog, bool>> predicate,
        int expectedCount) =>
        WaitForAsync(() => db.OperationLogs.AsNoTracking().Where(predicate).ToListAsync(), expectedCount);

    public static Task<List<AuthLog>> WaitForAuthLogsAsync(
        AppDbContext db,
        Expression<Func<AuthLog, bool>> predicate,
        int expectedCount) =>
        WaitForAsync(() => db.AuthLogs.AsNoTracking().Where(predicate).ToListAsync(), expectedCount);

    public static Task<List<ExceptionLog>> WaitForExceptionLogsAsync(
        AppDbContext db,
        Expression<Func<ExceptionLog, bool>> predicate,
        int expectedCount) =>
        WaitForAsync(() => db.ExceptionLogs.AsNoTracking().Where(predicate).ToListAsync(), expectedCount);

    public static Task<List<DataChangeLog>> WaitForDataChangeLogsAsync(
        AppDbContext db,
        Expression<Func<DataChangeLog, bool>> predicate,
        int expectedCount) =>
        WaitForAsync(() => db.DataChangeLogs.AsNoTracking().Where(predicate).ToListAsync(), expectedCount);

    public static Task<List<FieldChangeLog>> WaitForFieldChangeLogsAsync(
        AppDbContext db,
        Expression<Func<FieldChangeLog, bool>> predicate,
        int expectedCount) =>
        WaitForAsync(() => db.FieldChangeLogs.AsNoTracking().Where(predicate).ToListAsync(), expectedCount);

    public static Task<List<PermissionChangeLog>> WaitForPermissionChangeLogsAsync(
        AppDbContext db,
        Expression<Func<PermissionChangeLog, bool>> predicate,
        int expectedCount) =>
        WaitForAsync(() => db.PermissionChangeLogs.AsNoTracking().Where(predicate).ToListAsync(), expectedCount);

    public static Task<List<PolicyHitLog>> WaitForPolicyHitLogsAsync(
        AppDbContext db,
        Expression<Func<PolicyHitLog, bool>> predicate,
        int expectedCount) =>
        WaitForAsync(() => db.PolicyHitLogs.AsNoTracking().Where(predicate).ToListAsync(), expectedCount);

    public static Task<List<OutboundHttpLog>> WaitForOutboundHttpLogsAsync(
        AppDbContext db,
        Expression<Func<OutboundHttpLog, bool>> predicate,
        int expectedCount) =>
        WaitForAsync(() => db.OutboundHttpLogs.AsNoTracking().Where(predicate).ToListAsync(), expectedCount);

    public static Task<List<SystemEventLog>> WaitForSystemEventLogsAsync(
        AppDbContext db,
        Expression<Func<SystemEventLog, bool>> predicate,
        int expectedCount) =>
        WaitForAsync(() => db.SystemEventLogs.AsNoTracking().Where(predicate).ToListAsync(), expectedCount);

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
