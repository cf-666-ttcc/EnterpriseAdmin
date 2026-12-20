using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Persistence;

public sealed class EfAvatarFileManager(AppDbContext db) : IAvatarFileManager
{
    private static IQueryable<FileLink> AvatarLinks(AppDbContext context, Guid userId) => context.FileLinks.Where(link =>
        link.ResourceType == "UserAvatar" && link.ResourceId == userId.ToString() && link.Purpose == FilePurpose.Avatar);

    public async Task<AvatarSourceFile?> FindActiveSourceAsync(
        Guid ownerId,
        Guid fileId,
        DateTime utcNow,
        CancellationToken ct)
    {
        var file = await db.Files.AsNoTracking()
            .Where(item => item.Id == fileId && item.OwnerId == ownerId
                && item.Purpose == FilePurpose.Avatar && item.Status == "Active"
                && (item.ExpiresAtUtc == null || item.ExpiresAtUtc > utcNow))
            .Select(item => new AvatarSourceFile(item.Id, item.ContentType))
            .FirstOrDefaultAsync(ct);
        return file;
    }

    public async Task<AvatarLinkChange> ReplaceAsync(
        Guid ownerId,
        Guid resourceId,
        Guid? fileId,
        DateTime utcNow,
        TimeSpan retention,
        CancellationToken ct)
    {
        var links = await AvatarLinks(db, resourceId).ToListAsync(ct);
        var obsolete = links.Where(link => link.FileId != fileId).ToList();
        if (obsolete.Count > 0) db.FileLinks.RemoveRange(obsolete);

        if (fileId.HasValue)
        {
            var file = await db.Files.FirstOrDefaultAsync(item => item.Id == fileId.Value
                && item.OwnerId == ownerId && item.Purpose == FilePurpose.Avatar
                && item.Status == "Active" && (item.ExpiresAtUtc == null || item.ExpiresAtUtc > utcNow), ct);
            if (file is null) return new AvatarLinkChange(false, 0);

            file.ExpiresAtUtc = null;
            if (links.All(link => link.FileId != fileId.Value))
            {
                db.FileLinks.Add(new FileLink
                {
                    Id = Guid.CreateVersion7(),
                    FileId = file.Id,
                    ResourceType = "UserAvatar",
                    ResourceId = resourceId.ToString(),
                    Purpose = FilePurpose.Avatar,
                    CreatedById = ownerId,
                    CreatedAtUtc = utcNow
                });
            }
        }

        var candidateIds = obsolete.Select(link => link.FileId).Distinct().ToArray();
        if (candidateIds.Length == 0) return new AvatarLinkChange(true, obsolete.Count);

        var removedLinkIds = db.ChangeTracker.Entries<FileLink>()
            .Where(entry => entry.State == EntityState.Deleted)
            .Select(entry => entry.Entity.Id)
            .ToArray();
        var stillLinked = await db.FileLinks.AsNoTracking()
            .Where(link => candidateIds.Contains(link.FileId) && !removedLinkIds.Contains(link.Id))
            .Select(link => link.FileId)
            .Distinct()
            .ToListAsync(ct);
        var unlinkedIds = candidateIds.Except(stillLinked).ToArray();
        if (unlinkedIds.Length == 0) return new AvatarLinkChange(true, obsolete.Count);

        var expiresAt = utcNow.Add(retention);
        var unlinkedFiles = await db.Files.Where(file => unlinkedIds.Contains(file.Id)).ToListAsync(ct);
        foreach (var file in unlinkedFiles)
        {
            if (file.ExpiresAtUtc is null || file.ExpiresAtUtc > expiresAt) file.ExpiresAtUtc = expiresAt;
        }

        return new AvatarLinkChange(true, obsolete.Count);
    }
}
