using System.Globalization;
using EnterpriseAdmin.Api.Modules.System.Domain;

namespace EnterpriseAdmin.Api.Modules.System.Application;

public sealed record SystemSettingGroupValueSnapshot(string Value, DateTime UpdatedAtUtc);

public sealed record SystemSettingGroupsSnapshot(
    IReadOnlyDictionary<string, SystemSettingGroupValueSnapshot> SavedValues,
    IReadOnlyDictionary<string, int> LatestVersions);

public sealed record SystemSettingGroupItemResult(
    string Key,
    string DisplayName,
    string Value,
    string DefaultValue,
    string Source,
    string ValueType,
    string? Description,
    string? AllowedRange,
    string? EffectiveTiming,
    bool IsPublic,
    DateTime? UpdatedAtUtc);

public sealed record SystemSettingGroupResult(
    string Group,
    string DisplayName,
    int VersionNumber,
    string RowVersion,
    IReadOnlyList<SystemSettingGroupItemResult> Items);

/// <summary>Persistence port for the values and latest revision numbers used by the settings groups page.</summary>
public interface ISystemSettingsGroupReader
{
    Task<SystemSettingGroupsSnapshot> ReadAsync(
        IReadOnlyCollection<string> groups,
        IReadOnlyCollection<string> settingKeys,
        CancellationToken ct);
}

/// <summary>Builds the ordered settings-group read model without depending on EF or HTTP DTOs.</summary>
public sealed class SystemSettingsGroupQueries(
    SystemSettingValidator settings,
    ISystemSettingsGroupReader reader)
{
    public async Task<IReadOnlyList<SystemSettingGroupResult>> GetGroupsAsync(CancellationToken ct)
    {
        var groupKeys = settings.GetOrderedGroupKeys();
        var settingKeys = groupKeys
            .SelectMany(group => settings.Groups[group])
            .Select(definition => definition.Key)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var snapshot = await reader.ReadAsync(groupKeys, settingKeys, ct);

        return groupKeys.Select(groupKey =>
        {
            var version = snapshot.LatestVersions.GetValueOrDefault(groupKey, 0);
            var items = settings.Groups[groupKey].Select(definition =>
            {
                snapshot.SavedValues.TryGetValue(definition.Key, out var saved);
                return new SystemSettingGroupItemResult(
                    definition.Key,
                    definition.DisplayName ?? definition.Key,
                    definition.Resolve(saved?.Value),
                    definition.DefaultValue,
                    saved is null ? "Default" : "Saved",
                    definition.ValueType,
                    definition.Description,
                    definition.AllowedRange,
                    definition.EffectiveTiming,
                    definition.IsPublic,
                    saved?.UpdatedAtUtc);
            }).ToArray();

            return new SystemSettingGroupResult(
                groupKey,
                SystemSettingValidator.GetGroupDisplayName(groupKey),
                version,
                version.ToString(CultureInfo.InvariantCulture),
                items);
        }).ToArray();
    }
}
