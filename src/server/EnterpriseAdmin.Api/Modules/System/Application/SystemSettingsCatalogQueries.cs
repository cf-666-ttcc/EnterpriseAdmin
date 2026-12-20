using EnterpriseAdmin.Api.Modules.System.Domain;

namespace EnterpriseAdmin.Api.Modules.System.Application;

public sealed record SystemSettingValueSnapshot(
    string Value,
    DateTime UpdatedAtUtc,
    Guid RowVersion);

public sealed record SystemSettingCatalogItem(
    string Key,
    string Value,
    string ValueType,
    string Description,
    DateTime? UpdatedAtUtc,
    string? RowVersion);

/// <summary>Read port for the registered system-setting catalog and its persisted values.</summary>
public interface ISystemSettingsCatalogReader
{
    Task<IReadOnlyDictionary<string, SystemSettingValueSnapshot>> ReadAllAsync(CancellationToken ct);
}

/// <summary>Builds the admin settings response from the setting catalog and a persistence read model.</summary>
public sealed class SystemSettingsCatalogQueries(
    SystemSettingValidator settings,
    ISystemSettingsCatalogReader reader)
{
    public async Task<IReadOnlyList<SystemSettingCatalogItem>> GetAllAsync(CancellationToken ct)
    {
        var saved = await reader.ReadAllAsync(ct);
        return settings.Definitions.Values
            .Select(definition =>
            {
                saved.TryGetValue(definition.Key, out var value);
                return new SystemSettingCatalogItem(
                    definition.Key,
                    definition.Resolve(value?.Value),
                    definition.ValueType,
                    definition.Description,
                    value?.UpdatedAtUtc,
                    value?.RowVersion.ToString());
            })
            .ToArray();
    }
}
