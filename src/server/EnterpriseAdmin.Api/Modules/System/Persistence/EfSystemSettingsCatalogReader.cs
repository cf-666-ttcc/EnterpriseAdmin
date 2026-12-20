using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.System.Application;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Persistence;

public sealed class EfSystemSettingsCatalogReader(AppDbContext db) : ISystemSettingsCatalogReader
{
    public async Task<IReadOnlyDictionary<string, SystemSettingValueSnapshot>> ReadAllAsync(CancellationToken ct)
    {
        return await db.SystemSettings
            .AsNoTracking()
            .ToDictionaryAsync(
                setting => setting.Key,
                setting => new SystemSettingValueSnapshot(
                    setting.Value,
                    setting.UpdatedAtUtc,
                    setting.RowVersion),
                StringComparer.Ordinal,
                ct);
    }
}
