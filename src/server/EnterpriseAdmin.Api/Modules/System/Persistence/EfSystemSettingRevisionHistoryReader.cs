using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.System.Application;
using EnterpriseAdmin.Api.Modules.System.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Persistence;

public sealed class EfSystemSettingRevisionHistoryReader(AppDbContext db) : ISystemSettingRevisionHistoryReader
{
    public async Task<SystemSettingRevisionSnapshotPage> ReadPageAsync(
        string? group,
        int page,
        int pageSize,
        CancellationToken ct)
    {
        var query = db.Set<SettingRevision>().AsNoTracking();
        if (!string.IsNullOrWhiteSpace(group))
        {
            query = query.Where(revision => revision.Group == group);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(revision => revision.CreatedAtUtc)
            .ThenByDescending(revision => revision.VersionNumber)
            .ThenByDescending(revision => revision.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(revision => new SystemSettingRevisionSnapshot(
                revision.Id,
                revision.Group,
                revision.VersionNumber,
                revision.ValuesJson,
                revision.DiffJson,
                revision.Reason,
                revision.RestoredFromRevisionId,
                revision.ActorId,
                revision.ActorName,
                revision.TraceId,
                revision.CreatedAtUtc))
            .ToListAsync(ct);

        return new SystemSettingRevisionSnapshotPage(items, page, pageSize, total);
    }
}
