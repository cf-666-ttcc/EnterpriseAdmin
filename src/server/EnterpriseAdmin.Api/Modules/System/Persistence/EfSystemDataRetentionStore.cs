using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Persistence;

public sealed class EfSystemDataRetentionStore(AppDbContext db) : IDataRetentionStore
{
    public async Task<IReadOnlyList<DataRetentionTableSnapshot>> PreviewAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        CancellationToken ct)
    {
        var days = Math.Max(7, policy.ReadNotificationRetentionDays);
        var cutoff = evaluatedAtUtc.AddDays(-days);
        var candidates = db.Notifications.AsNoTracking().Where(row => row.IsRead && (row.ReadAtUtc ?? row.CreatedAtUtc) < cutoff);
        return [new DataRetentionTableSnapshot("notifications", "已读站内通知", days, cutoff,
            await candidates.LongCountAsync(ct), await candidates.OrderBy(row => row.CreatedAtUtc).Select(row => (DateTime?)(row.ReadAtUtc ?? row.CreatedAtUtc)).FirstOrDefaultAsync(ct))];
    }

    public async Task<IReadOnlyDictionary<string, long>> CleanupAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        int batchSize,
        int maxRowsPerTable,
        CancellationToken ct)
    {
        var cutoff = evaluatedAtUtc.AddDays(-Math.Max(7, policy.ReadNotificationRetentionDays));
        return new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["notifications"] = await RetentionBatchExecutor.DeleteAsync(
                db, db.Notifications,
                db.Notifications.Where(row => row.IsRead && (row.ReadAtUtc ?? row.CreatedAtUtc) < cutoff),
                row => row.Id, batchSize, maxRowsPerTable, ct)
        };
    }
}
