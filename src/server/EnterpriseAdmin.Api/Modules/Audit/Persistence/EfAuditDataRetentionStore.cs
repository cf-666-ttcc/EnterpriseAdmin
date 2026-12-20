using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Audit.Persistence;

public sealed class EfAuditDataRetentionStore(AppDbContext db) : IDataRetentionStore
{
    public async Task<IReadOnlyList<DataRetentionTableSnapshot>> PreviewAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        CancellationToken ct)
    {
        var auditDays = Math.Max(30, policy.AuditRetentionDays);
        var auditCutoff = evaluatedAtUtc.AddDays(-auditDays);
        var logsDays = Math.Max(30, policy.LoginLogRetentionDays);
        var logsCutoff = evaluatedAtUtc.AddDays(-logsDays);
        var audits = db.AuditEvents.AsNoTracking().Where(row => row.CreatedAtUtc < auditCutoff);
        var loginLogs = db.LoginLogs.AsNoTracking().Where(row => row.CreatedAtUtc < logsCutoff);
        return
        [
            new DataRetentionTableSnapshot("audit_events", "审计日志", auditDays, auditCutoff,
                await audits.LongCountAsync(ct), await audits.OrderBy(row => row.CreatedAtUtc).Select(row => (DateTime?)row.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new DataRetentionTableSnapshot("login_logs", "登录日志", logsDays, logsCutoff,
                await loginLogs.LongCountAsync(ct), await loginLogs.OrderBy(row => row.CreatedAtUtc).Select(row => (DateTime?)row.CreatedAtUtc).FirstOrDefaultAsync(ct))
        ];
    }

    public async Task<IReadOnlyDictionary<string, long>> CleanupAsync(
        DataRetentionPolicySnapshot policy, DateTime evaluatedAtUtc, int batchSize, int maxRowsPerTable, CancellationToken ct)
    {
        var auditCutoff = evaluatedAtUtc.AddDays(-Math.Max(30, policy.AuditRetentionDays));
        var loginCutoff = evaluatedAtUtc.AddDays(-Math.Max(30, policy.LoginLogRetentionDays));
        return new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["audit_events"] = await RetentionBatchExecutor.DeleteAsync(db, db.AuditEvents,
                db.AuditEvents.Where(row => row.CreatedAtUtc < auditCutoff), row => row.Id, batchSize, maxRowsPerTable, ct),
            ["login_logs"] = await RetentionBatchExecutor.DeleteAsync(db, db.LoginLogs,
                db.LoginLogs.Where(row => row.CreatedAtUtc < loginCutoff), row => row.Id, batchSize, maxRowsPerTable, ct)
        };
    }
}
