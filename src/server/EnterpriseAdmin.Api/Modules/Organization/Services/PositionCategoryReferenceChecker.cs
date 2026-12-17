using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Services;

internal sealed class PositionCategoryReferenceChecker(AppDbContext db) : IDictionaryReferenceChecker
{
    public string DictionaryCode => PositionService.CategoryDictionaryCode;

    public async Task<DictionaryReferenceSummary> CountReferencesAsync(string itemValue, CancellationToken ct)
    {
        var count = await db.Positions
            .AsNoTracking()
            .CountAsync(p => p.Category == itemValue, ct);
        return new DictionaryReferenceSummary("position", "岗位", count);
    }
}
