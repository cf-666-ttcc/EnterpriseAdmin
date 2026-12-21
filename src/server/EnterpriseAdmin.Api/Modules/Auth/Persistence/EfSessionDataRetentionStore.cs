using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Auth.Persistence;

public sealed class EfSessionDataRetentionStore(AppDbContext db) : IDataRetentionStore
{
    public async Task<IReadOnlyList<DataRetentionTableSnapshot>> PreviewAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        CancellationToken ct)
    {
        var days = Math.Max(7, policy.RevokedSessionRetentionDays);
        var cutoff = evaluatedAtUtc.AddDays(-days);
        var candidates = Eligible(cutoff).AsNoTracking();
        return [new DataRetentionTableSnapshot("user_sessions", "已失效/过期会话", days, cutoff,
            await candidates.LongCountAsync(ct), await candidates.OrderBy(row => row.CreatedAtUtc).Select(row => (DateTime?)row.CreatedAtUtc).FirstOrDefaultAsync(ct))];
    }

    public async Task<IReadOnlyDictionary<string, long>> CleanupAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        int batchSize,
        int maxRowsPerTable,
        CancellationToken ct)
    {
        var cutoff = evaluatedAtUtc.AddDays(-Math.Max(7, policy.RevokedSessionRetentionDays));
        return new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["user_sessions"] = await RetentionBatchExecutor.DeleteAsync(
                db, db.UserSessions, Eligible(cutoff), row => row.Id, batchSize, maxRowsPerTable, ct)
        };
    }

    private IQueryable<Entities.UserSession> Eligible(DateTime cutoffUtc) => db.UserSessions.Where(row =>
        (row.RevokedAtUtc != null && row.RevokedAtUtc < cutoffUtc)
        || row.AbsoluteExpiresAtUtc < cutoffUtc);
}
