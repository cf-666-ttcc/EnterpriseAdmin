using System.Diagnostics;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Dtos;

namespace EnterpriseAdmin.Api.Modules.System.Services;

public sealed record DataRetentionRunResult(
    bool Skipped,
    long TotalDeleted,
    IReadOnlyDictionary<string, long> DeletedByTable,
    long DurationMs);

public sealed class DataRetentionService : IDataRetentionMaintenance
{
    public const string TemplateKey = DataRetentionContract.TemplateKey;
    public const int DefaultBatchSize = 2000;
    public const int DefaultMaxRowsPerTable = 50_000;

    private readonly ISecurityPolicyProvider _policyProvider;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IReadOnlyList<IDataRetentionStore> _stores;
    private readonly TimeProvider _timeProvider;

    public DataRetentionService(
        ISecurityPolicyProvider policyProvider,
        IAuthorizationScopeService authScope,
        IEnumerable<IDataRetentionStore> stores,
        TimeProvider? timeProvider = null)
    {
        _policyProvider = policyProvider;
        _authScope = authScope;
        _stores = stores.ToArray();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<RetentionPreviewDto> PreviewAsync(Guid actorUserId, CancellationToken ct)
    {
        await _authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(actorUserId, SystemModule.SettingsManage), ct);
        return await EvaluatePreviewAsync(ct);
    }

    public async Task<RetentionPreviewDto> EvaluatePreviewAsync(CancellationToken ct)
    {
        var snapshot = await _policyProvider.GetSnapshotAsync(ct);
        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var policy = ToRetentionPolicy(snapshot);
        var tables = new List<RetentionTablePreviewDto>();

        // All stores share the scoped AppDbContext, so query them sequentially.
        foreach (var store in _stores)
        {
            var results = await store.PreviewAsync(policy, nowUtc, ct);
            tables.AddRange(results.Select(result => new RetentionTablePreviewDto(
                result.TableKey,
                result.DisplayName,
                result.RetentionDays,
                result.CutoffUtc,
                result.EligibleCount,
                result.OldestRecordUtc)));
        }

        return new RetentionPreviewDto(policy.CleanupEnabled, nowUtc, tables);
    }

    public async Task<DataRetentionRunResult> RunCleanupAsync(
        bool force = false,
        int batchSize = DefaultBatchSize,
        int maxRowsPerTable = DefaultMaxRowsPerTable,
        string traceId = "system.retention",
        CancellationToken ct = default)
    {
        _ = traceId;
        var timer = Stopwatch.StartNew();
        var policy = ToRetentionPolicy(await _policyProvider.GetSnapshotAsync(ct));
        if (!policy.CleanupEnabled && !force)
        {
            timer.Stop();
            return new DataRetentionRunResult(true, 0, new Dictionary<string, long>(StringComparer.Ordinal), timer.ElapsedMilliseconds);
        }

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var store in _stores)
        {
            var deleted = await store.CleanupAsync(policy, nowUtc, batchSize, maxRowsPerTable, ct);
            foreach (var (table, count) in deleted)
            {
                counts[table] = counts.GetValueOrDefault(table) + count;
            }
        }

        var total = counts.Values.Sum();
        timer.Stop();
        return new DataRetentionRunResult(false, total, counts, timer.ElapsedMilliseconds);
    }

    public async Task RunScheduledCleanupAsync(bool force, string traceId, CancellationToken ct) =>
        _ = await RunCleanupAsync(force: force, traceId: traceId, ct: ct);

    private static DataRetentionPolicySnapshot ToRetentionPolicy(SecurityPolicySnapshot policy) => new(
        policy.RetentionCleanupEnabled,
        Math.Max(30, policy.OperationLogRetentionDays),
        Math.Max(30, policy.AuthLogRetentionDays),
        Math.Max(7, policy.RevokedSessionRetentionDays),
        Math.Max(7, policy.ReadNotificationRetentionDays),
        Math.Max(7, policy.JobExecutionRetentionDays),
        Math.Max(7, policy.MonitoringSampleRetentionDays),
        Math.Max(3, policy.AccessLogRetentionDays),
        Math.Max(7, policy.ExceptionLogRetentionDays),
        Math.Max(7, policy.DataChangeLogRetentionDays),
        Math.Max(7, policy.FieldChangeLogRetentionDays),
        Math.Max(30, policy.PermissionChangeLogRetentionDays),
        Math.Max(7, policy.PolicyHitLogRetentionDays),
        Math.Max(3, policy.OutboundHttpLogRetentionDays),
        Math.Max(7, policy.SystemEventLogRetentionDays));
}
