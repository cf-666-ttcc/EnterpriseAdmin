using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.System.Application;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Persistence;

public sealed class EfSystemSettingsGroupReader(AppDbContext db) : ISystemSettingsGroupReader
{
    public async Task<SystemSettingGroupsSnapshot> ReadAsync(
        IReadOnlyCollection<string> groups,
        IReadOnlyCollection<string> settingKeys,
        CancellationToken ct)
    {
        var savedValues = settingKeys.Count == 0
            ? new Dictionary<string, SystemSettingGroupValueSnapshot>(StringComparer.Ordinal)
            : await db.SystemSettings
                .AsNoTracking()
                .Where(setting => settingKeys.Contains(setting.Key))
                .ToDictionaryAsync(
                    setting => setting.Key,
                    setting => new SystemSettingGroupValueSnapshot(setting.Value, setting.UpdatedAtUtc),
                    StringComparer.Ordinal,
                    ct);

        var latestVersions = groups.Count == 0
            ? new Dictionary<string, int>(StringComparer.Ordinal)
            : await db.Set<SettingRevision>()
                .AsNoTracking()
                .Where(revision => groups.Contains(revision.Group))
                .GroupBy(revision => revision.Group)
                .Select(group => new { Group = group.Key, VersionNumber = group.Max(revision => revision.VersionNumber) })
                .ToDictionaryAsync(row => row.Group, row => row.VersionNumber, StringComparer.Ordinal, ct);

        return new SystemSettingGroupsSnapshot(savedValues, latestVersions);
    }
}
