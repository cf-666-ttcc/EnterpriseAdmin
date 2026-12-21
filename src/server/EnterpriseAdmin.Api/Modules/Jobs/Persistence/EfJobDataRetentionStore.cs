using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Persistence;

public sealed class EfJobDataRetentionStore(AppDbContext db) : IDataRetentionStore
{
    private static readonly string[] CompletedStatuses = ["Succeeded", "Failed", "Cancelled"];

    public async Task<IReadOnlyList<DataRetentionTableSnapshot>> PreviewAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        CancellationToken ct)
    {
        var days = Math.Max(7, policy.JobExecutionRetentionDays);
        var cutoff = evaluatedAtUtc.AddDays(-days);
        var candidates = Eligible(cutoff).AsNoTracking();
        return [new DataRetentionTableSnapshot("job_executions", "已完成任务执行记录", days, cutoff,
            await candidates.LongCountAsync(ct), await candidates.OrderBy(row => row.StartedAtUtc).Select(row => (DateTime?)row.StartedAtUtc).FirstOrDefaultAsync(ct))];
    }

    public async Task<IReadOnlyDictionary<string, long>> CleanupAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        int batchSize,
        int maxRowsPerTable,
        CancellationToken ct)
    {
        var cutoff = evaluatedAtUtc.AddDays(-Math.Max(7, policy.JobExecutionRetentionDays));
        return new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["job_executions"] = await RetentionBatchExecutor.DeleteAsync(
                db, db.JobExecutions, Eligible(cutoff), row => row.Id, batchSize, maxRowsPerTable, ct)
        };
    }

    private IQueryable<Entities.JobExecution> Eligible(DateTime cutoffUtc) => db.JobExecutions.Where(row =>
        CompletedStatuses.Contains(row.Status) && (row.FinishedAtUtc ?? row.StartedAtUtc) < cutoffUtc);
}
