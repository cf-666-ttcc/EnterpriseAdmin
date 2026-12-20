using System.Diagnostics;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Services;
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
    private readonly IAuditWriter _auditWriter;
    private readonly IReadOnlyList<IDataRetentionStore> _stores;
    private readonly TimeProvider _timeProvider;

    public DataRetentionService(
        ISecurityPolicyProvider policyProvider,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        IEnumerable<IDataRetentionStore> stores,
        TimeProvider? timeProvider = null)
    {
        _policyProvider = policyProvider;
        _authScope = authScope;
        _auditWriter = auditWriter;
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
        var timer = Stopwatch.StartNew();
        var policy = ToRetentionPolicy(await _policyProvider.GetSnapshotAsync(ct));
        if (!policy.CleanupEnabled && !force)
        {
            timer.Stop();
            await WriteCleanupAuditAsync(traceId, true, 0, timer.ElapsedMilliseconds, null, ct);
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
        await WriteCleanupAuditAsync(traceId, false, total, timer.ElapsedMilliseconds, counts, ct);
        return new DataRetentionRunResult(false, total, counts, timer.ElapsedMilliseconds);
    }

    public async Task RunScheduledCleanupAsync(bool force, string traceId, CancellationToken ct)
    {
        _ = await RunCleanupAsync(force: force, traceId: traceId, ct: ct);
    }

    private async Task WriteCleanupAuditAsync(
        string traceId,
        bool skipped,
        long deleted,
        long durationMs,
        IReadOnlyDictionary<string, long>? counts,
        CancellationToken ct)
    {
        var metadata = new Dictionary<string, object?>
        {
            ["skipped"] = skipped,
            ["deletedTotal"] = deleted,
            ["durationMs"] = durationMs
        };
        if (counts is not null)
        {
            metadata["retentionSummary"] = JsonSerializer.Serialize(counts);
        }

        await _auditWriter.WriteImmediateAsync(new AuditEventCommand(
            null,
            "System",
            "system.retention_cleanup",
            "DataRetention",
            TemplateKey,
            "Success",
            traceId,
            metadata), ct);
    }

    private static DataRetentionPolicySnapshot ToRetentionPolicy(SecurityPolicySnapshot policy) => new(
        policy.RetentionCleanupEnabled,
        Math.Max(30, policy.AuditRetentionDays),
        Math.Max(30, policy.LoginLogRetentionDays),
        Math.Max(7, policy.RevokedSessionRetentionDays),
        Math.Max(7, policy.ReadNotificationRetentionDays),
        Math.Max(7, policy.JobExecutionRetentionDays),
        Math.Max(7, policy.MonitoringSampleRetentionDays));
}
