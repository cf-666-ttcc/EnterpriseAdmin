namespace EnterpriseAdmin.Api.Modules.System.Contracts;

public static class DataRetentionContract
{
    public const string TemplateKey = "system.data_retention_cleanup";
}

/// <summary>Application boundary used by the Jobs adapter for scheduled system-data cleanup.</summary>
public interface IDataRetentionMaintenance
{
    Task RunScheduledCleanupAsync(bool force, string traceId, CancellationToken ct);
}
