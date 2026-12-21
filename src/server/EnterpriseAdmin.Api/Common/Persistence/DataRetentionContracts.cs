namespace EnterpriseAdmin.Api.Common.Persistence;

public sealed record DataRetentionPolicySnapshot(
    bool CleanupEnabled,
    int AuditRetentionDays,
    int LoginLogRetentionDays,
    int RevokedSessionRetentionDays,
    int ReadNotificationRetentionDays,
    int JobExecutionRetentionDays,
    int MonitoringSampleRetentionDays,
    int ExceptionLogRetentionDays = 90,
    int DiffLogRetentionDays = 90,
    int RequestLogRetentionDays = 30,
    int MessageLogRetentionDays = 90,
    int EventLogRetentionDays = 90,
    int FileLogRetentionDays = 90);

public sealed record DataRetentionTableSnapshot(
    string TableKey,
    string DisplayName,
    int RetentionDays,
    DateTime CutoffUtc,
    long EligibleCount,
    DateTime? OldestRecordUtc);

/// <summary>Module-owned persistence boundary for previewing and purging one module's retained data.</summary>
public interface IDataRetentionStore
{
    Task<IReadOnlyList<DataRetentionTableSnapshot>> PreviewAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        CancellationToken ct);

    Task<IReadOnlyDictionary<string, long>> CleanupAsync(
        DataRetentionPolicySnapshot policy,
        DateTime evaluatedAtUtc,
        int batchSize,
        int maxRowsPerTable,
        CancellationToken ct);
}
