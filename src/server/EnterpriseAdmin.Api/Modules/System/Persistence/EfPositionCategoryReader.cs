using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Persistence;

/// <summary>System dictionary adapter for organization position category reads.</summary>
public sealed class EfPositionCategoryReader(AppDbContext db) : IPositionCategoryReader
{
    public Task<string?> GetActiveLabelAsync(string dictionaryCode, string value, CancellationToken ct) =>
        db.DictionaryItems
            .AsNoTracking()
            .Where(item => item.DictionaryType.Code == dictionaryCode
                && item.DictionaryType.IsActive
                && item.Value == value
                && item.IsActive)
            .Select(item => item.Label)
            .FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyDictionary<string, string>> GetLabelsAsync(
        string dictionaryCode,
        IReadOnlyCollection<string> values,
        CancellationToken ct)
    {
        if (values.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        // Include inactive dictionary items so historical positions keep readable labels.
        return await db.DictionaryItems
            .AsNoTracking()
            .Where(item => item.DictionaryType.Code == dictionaryCode && values.Contains(item.Value))
            .Select(item => new { item.Value, item.Label })
            .ToDictionaryAsync(item => item.Value, item => item.Label, StringComparer.Ordinal, ct);
    }
}
