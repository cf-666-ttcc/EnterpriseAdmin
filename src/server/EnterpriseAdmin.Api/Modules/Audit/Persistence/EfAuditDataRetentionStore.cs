using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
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
        var exceptionDays = Math.Max(7, policy.ExceptionLogRetentionDays);
        var exceptionCutoff = evaluatedAtUtc.AddDays(-exceptionDays);
        var diffDays = Math.Max(7, policy.DiffLogRetentionDays);
        var diffCutoff = evaluatedAtUtc.AddDays(-diffDays);
        var requestDays = Math.Max(3, policy.RequestLogRetentionDays);
        var requestCutoff = evaluatedAtUtc.AddDays(-requestDays);
        var messageDays = Math.Max(7, policy.MessageLogRetentionDays);
        var messageCutoff = evaluatedAtUtc.AddDays(-messageDays);
        var eventDays = Math.Max(7, policy.EventLogRetentionDays);
        var eventCutoff = evaluatedAtUtc.AddDays(-eventDays);
        var fileDays = Math.Max(7, policy.FileLogRetentionDays);
        var fileCutoff = evaluatedAtUtc.AddDays(-fileDays);

        var audits = db.AuditEvents.AsNoTracking().Where(row => row.CreatedAtUtc < auditCutoff);
        var loginLogs = db.LoginLogs.AsNoTracking().Where(row => row.CreatedAtUtc < logsCutoff);
        var exceptionLogs = db.ExceptionLogs.AsNoTracking().Where(row => row.CreatedAtUtc < exceptionCutoff);
        var diffLogs = db.DataDiffLogs.AsNoTracking().Where(row => row.CreatedAtUtc < diffCutoff);
        var requestLogs = db.RequestLogs.AsNoTracking().Where(row => row.CreatedAtUtc < requestCutoff);
        var messageLogs = db.MessageLogs.AsNoTracking().Where(row => row.CreatedAtUtc < messageCutoff);
        var eventLogs = db.EventLogs.AsNoTracking().Where(row => row.CreatedAtUtc < eventCutoff);
        var fileLogs = db.FileLogs.AsNoTracking().Where(row => row.CreatedAtUtc < fileCutoff);

        return
        [
            new DataRetentionTableSnapshot("audit_events", "操作日志（审计）", auditDays, auditCutoff,
                await audits.LongCountAsync(ct), await audits.OrderBy(row => row.CreatedAtUtc).Select(row => (DateTime?)row.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new DataRetentionTableSnapshot("login_logs", "登录日志", logsDays, logsCutoff,
                await loginLogs.LongCountAsync(ct), await loginLogs.OrderBy(row => row.CreatedAtUtc).Select(row => (DateTime?)row.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new DataRetentionTableSnapshot("exception_logs", "异常日志", exceptionDays, exceptionCutoff,
                await exceptionLogs.LongCountAsync(ct), await exceptionLogs.OrderBy(row => row.CreatedAtUtc).Select(row => (DateTime?)row.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new DataRetentionTableSnapshot("diff_logs", "差异日志", diffDays, diffCutoff,
                await diffLogs.LongCountAsync(ct), await diffLogs.OrderBy(row => row.CreatedAtUtc).Select(row => (DateTime?)row.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new DataRetentionTableSnapshot("request_logs", "请求日志", requestDays, requestCutoff,
                await requestLogs.LongCountAsync(ct), await requestLogs.OrderBy(row => row.CreatedAtUtc).Select(row => (DateTime?)row.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new DataRetentionTableSnapshot("message_logs", "消息日志", messageDays, messageCutoff,
                await messageLogs.LongCountAsync(ct), await messageLogs.OrderBy(row => row.CreatedAtUtc).Select(row => (DateTime?)row.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new DataRetentionTableSnapshot("event_logs", "事件日志", eventDays, eventCutoff,
                await eventLogs.LongCountAsync(ct), await eventLogs.OrderBy(row => row.CreatedAtUtc).Select(row => (DateTime?)row.CreatedAtUtc).FirstOrDefaultAsync(ct)),
            new DataRetentionTableSnapshot("file_logs", "文件日志", fileDays, fileCutoff,
                await fileLogs.LongCountAsync(ct), await fileLogs.OrderBy(row => row.CreatedAtUtc).Select(row => (DateTime?)row.CreatedAtUtc).FirstOrDefaultAsync(ct))
        ];
    }

    public async Task<IReadOnlyDictionary<string, long>> CleanupAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        int batchSize,
        int maxRowsPerTable,
        CancellationToken ct)
    {
        var auditCutoff = evaluatedAtUtc.AddDays(-Math.Max(30, policy.AuditRetentionDays));
        var loginCutoff = evaluatedAtUtc.AddDays(-Math.Max(30, policy.LoginLogRetentionDays));
        var exceptionCutoff = evaluatedAtUtc.AddDays(-Math.Max(7, policy.ExceptionLogRetentionDays));
        var diffCutoff = evaluatedAtUtc.AddDays(-Math.Max(7, policy.DiffLogRetentionDays));
        var requestCutoff = evaluatedAtUtc.AddDays(-Math.Max(3, policy.RequestLogRetentionDays));
        var messageCutoff = evaluatedAtUtc.AddDays(-Math.Max(7, policy.MessageLogRetentionDays));
        var eventCutoff = evaluatedAtUtc.AddDays(-Math.Max(7, policy.EventLogRetentionDays));
        var fileCutoff = evaluatedAtUtc.AddDays(-Math.Max(7, policy.FileLogRetentionDays));

        return new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["audit_events"] = await RetentionBatchExecutor.DeleteAsync(db, db.AuditEvents,
                db.AuditEvents.Where(row => row.CreatedAtUtc < auditCutoff), row => row.Id, batchSize, maxRowsPerTable, ct),
            ["login_logs"] = await RetentionBatchExecutor.DeleteAsync(db, db.LoginLogs,
                db.LoginLogs.Where(row => row.CreatedAtUtc < loginCutoff), row => row.Id, batchSize, maxRowsPerTable, ct),
            ["exception_logs"] = await RetentionBatchExecutor.DeleteAsync(db, db.ExceptionLogs,
                db.ExceptionLogs.Where(row => row.CreatedAtUtc < exceptionCutoff), row => row.Id, batchSize, maxRowsPerTable, ct),
            ["diff_logs"] = await RetentionBatchExecutor.DeleteAsync(db, db.DataDiffLogs,
                db.DataDiffLogs.Where(row => row.CreatedAtUtc < diffCutoff), row => row.Id, batchSize, maxRowsPerTable, ct),
            ["request_logs"] = await RetentionBatchExecutor.DeleteAsync(db, db.RequestLogs,
                db.RequestLogs.Where(row => row.CreatedAtUtc < requestCutoff), row => row.Id, batchSize, maxRowsPerTable, ct),
            ["message_logs"] = await RetentionBatchExecutor.DeleteAsync(db, db.MessageLogs,
                db.MessageLogs.Where(row => row.CreatedAtUtc < messageCutoff), row => row.Id, batchSize, maxRowsPerTable, ct),
            ["event_logs"] = await RetentionBatchExecutor.DeleteAsync(db, db.EventLogs,
                db.EventLogs.Where(row => row.CreatedAtUtc < eventCutoff), row => row.Id, batchSize, maxRowsPerTable, ct),
            ["file_logs"] = await RetentionBatchExecutor.DeleteAsync(db, db.FileLogs,
                db.FileLogs.Where(row => row.CreatedAtUtc < fileCutoff), row => row.Id, batchSize, maxRowsPerTable, ct)
        };
    }
}
