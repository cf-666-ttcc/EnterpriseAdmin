using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Monitoring.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Monitoring.Persistence;

public sealed class EfMonitoringDataRetentionStore(AppDbContext db) : IDataRetentionStore
{
    public async Task<IReadOnlyList<DataRetentionTableSnapshot>> PreviewAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        CancellationToken ct)
    {
        var days = Math.Max(7, policy.MonitoringSampleRetentionDays);
        var cutoff = evaluatedAtUtc.AddDays(-days);
        var candidates = Eligible(cutoff).AsNoTracking();
        return [new DataRetentionTableSnapshot("alert_incidents", "已解决监控告警事件", days, cutoff,
            await candidates.LongCountAsync(ct), await candidates.OrderBy(row => row.TriggeredAtUtc).Select(row => (DateTime?)row.TriggeredAtUtc).FirstOrDefaultAsync(ct))];
    }

    public async Task<IReadOnlyDictionary<string, long>> CleanupAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        int batchSize,
        int maxRowsPerTable,
        CancellationToken ct)
    {
        var cutoff = evaluatedAtUtc.AddDays(-Math.Max(7, policy.MonitoringSampleRetentionDays));
        return new Dictionary<string, long>(StringComparer.Ordinal)
        {
            ["alert_incidents"] = await RetentionBatchExecutor.DeleteAsync(
                db, db.AlertIncidents, Eligible(cutoff), row => row.Id, batchSize, maxRowsPerTable, ct)
        };
    }

    private IQueryable<AlertIncident> Eligible(DateTime cutoffUtc) => db.AlertIncidents.Where(incident =>
        incident.Status == AlertIncidentStatus.Resolved
        && (incident.ResolvedAtUtc ?? incident.UpdatedAtUtc) < cutoffUtc);
}
