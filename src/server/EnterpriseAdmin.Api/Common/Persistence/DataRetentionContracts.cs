namespace EnterpriseAdmin.Api.Common.Persistence;

public sealed record DataRetentionPolicySnapshot(
    bool CleanupEnabled,
    int OperationLogRetentionDays,
    int AuthLogRetentionDays,
    int RevokedSessionRetentionDays,
    int ReadNotificationRetentionDays,
    int JobExecutionRetentionDays,
    int MonitoringSampleRetentionDays,
    int AccessLogRetentionDays = 30,
    int ExceptionLogRetentionDays = 90,
    int DataChangeLogRetentionDays = 180,
    int FieldChangeLogRetentionDays = 180,
    int PermissionChangeLogRetentionDays = 365,
    int PolicyHitLogRetentionDays = 90,
    int OutboundHttpLogRetentionDays = 30,
    int SystemEventLogRetentionDays = 90);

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
