using EnterpriseAdmin.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Persistence;

public sealed class EfFileStorageStatisticsReader(AppDbContext db) : IFileStorageStatisticsReader
{
    public async Task<FileStorageAggregateStats> GetAggregateStatsAsync(DateTime utcNow, CancellationToken ct)
    {
        var grouped = await db.Files
            .AsNoTracking()
            .GroupBy(file => file.Status)
            .Select(group => new { Status = group.Key, Count = group.Count(), Bytes = group.Sum(file => file.SizeBytes) })
            .ToListAsync(ct);

        var byStatus = grouped.ToDictionary(row => row.Status, StringComparer.OrdinalIgnoreCase);
        var linkedCount = await db.FileLinks.AsNoTracking()
            .Select(link => link.FileId)
            .Distinct()
            .CountAsync(ct);
        var pendingCleanupCount = await db.Files.AsNoTracking()
            .CountAsync(file => (file.Status == "Active" || file.Status == "Deleted")
                && file.ExpiresAtUtc != null
                && file.ExpiresAtUtc <= utcNow
                && !db.FileLinks.Any(link => link.FileId == file.Id), ct);

        return new FileStorageAggregateStats(
            ActiveBytes: byStatus.TryGetValue("Active", out var active) ? active.Bytes : 0,
            ActiveCount: active?.Count ?? 0,
            LinkedCount: linkedCount,
            DeletedCount: byStatus.TryGetValue("Deleted", out var deleted) ? deleted.Count : 0,
            ExpiredCount: byStatus.TryGetValue("Expired", out var expired) ? expired.Count : 0,
            MissingCount: byStatus.TryGetValue("Missing", out var missing) ? missing.Count : 0,
            PendingCleanupCount: pendingCleanupCount);
    }
}
