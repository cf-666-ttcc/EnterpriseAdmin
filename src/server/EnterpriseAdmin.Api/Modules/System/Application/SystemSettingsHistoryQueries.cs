using System.Text.Json;

namespace EnterpriseAdmin.Api.Modules.System.Application;

public sealed record SystemSettingRevisionSnapshot(
    Guid Id,
    string Group,
    int VersionNumber,
    string ValuesJson,
    string DiffJson,
    string Reason,
    Guid? RestoredFromRevisionId,
    Guid ActorId,
    string ActorName,
    string? TraceId,
    DateTime CreatedAtUtc);

public sealed record SystemSettingRevisionDiff(string Key, string? OldValue, string? NewValue);

public sealed record SystemSettingHistoryItem(
    Guid Id,
    string Group,
    int VersionNumber,
    Dictionary<string, string?> Values,
    IReadOnlyList<SystemSettingRevisionDiff> Diff,
    string Reason,
    Guid? RestoredFromRevisionId,
    Guid ActorId,
    string ActorName,
    string? TraceId,
    DateTime CreatedAtUtc);

public sealed record SystemSettingHistoryPage(
    IReadOnlyList<SystemSettingHistoryItem> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>Persistence port for the bounded, read-only setting revision history query.</summary>
public interface ISystemSettingRevisionHistoryReader
{
    Task<SystemSettingRevisionSnapshotPage> ReadPageAsync(
        string? group,
        int page,
        int pageSize,
        CancellationToken ct);
}

public sealed record SystemSettingRevisionSnapshotPage(
    IReadOnlyList<SystemSettingRevisionSnapshot> Items,
    int Page,
    int PageSize,
    int Total);

/// <summary>Maps persisted revision snapshots to an application-owned history result.</summary>
public sealed class SystemSettingsHistoryQueries(ISystemSettingRevisionHistoryReader reader)
{
    public async Task<SystemSettingHistoryPage> GetPageAsync(
        string? group,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        var persisted = await reader.ReadPageAsync(group, page, pageSize, ct);
        var items = persisted.Items.Select(Map).ToArray();
        return new SystemSettingHistoryPage(items, persisted.Page, persisted.PageSize, persisted.Total);
    }

    private static SystemSettingHistoryItem Map(SystemSettingRevisionSnapshot revision)
    {
        var values = string.IsNullOrWhiteSpace(revision.ValuesJson)
            ? new Dictionary<string, string?>(StringComparer.Ordinal)
            : JsonSerializer.Deserialize<Dictionary<string, string?>>(revision.ValuesJson)
                ?? new Dictionary<string, string?>(StringComparer.Ordinal);
        var diff = string.IsNullOrWhiteSpace(revision.DiffJson)
            ? []
            : JsonSerializer.Deserialize<List<SystemSettingRevisionDiff>>(revision.DiffJson) ?? [];

        return new SystemSettingHistoryItem(
            revision.Id,
            revision.Group,
            revision.VersionNumber,
            values,
            diff,
            revision.Reason,
            revision.RestoredFromRevisionId,
            revision.ActorId,
            revision.ActorName,
            revision.TraceId,
            revision.CreatedAtUtc);
    }
}
