using EnterpriseAdmin.Api.Common.Identity;
using EnterpriseAdmin.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Persistence;

public sealed class EfProfileAccountAccess(AppDbContext db) : IProfileAccountAccess
{
    public Task<ProfileAccountSnapshot?> GetProfileAsync(Guid userId, CancellationToken ct) =>
        db.Users.AsNoTracking()
            .Where(user => user.Id == userId && user.IsActive)
            .Select(user => new ProfileAccountSnapshot(
                user.Id,
                user.CreatedAtUtc,
                user.Position != null ? user.Position.Name : null,
                user.AvatarFileId,
                user.AvatarRowVersion))
            .FirstOrDefaultAsync(ct);

    public Task<AvatarAccountSnapshot?> GetAvatarForUpdateAsync(Guid userId, CancellationToken ct) =>
        db.Users
            .Where(user => user.Id == userId && user.IsActive)
            .Select(user => new AvatarAccountSnapshot(
                user.Id,
                user.CreatedAtUtc,
                user.PositionId,
                user.Position != null ? user.Position.Name : null,
                user.AvatarFileId,
                user.AvatarRowVersion))
            .FirstOrDefaultAsync(ct);

    public async Task<Guid?> SetAvatarAsync(
        Guid userId,
        Guid? fileId,
        Guid expectedRowVersion,
        DateTime updatedAtUtc,
        CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(account => account.Id == userId && account.IsActive, ct);
        if (user is null || user.AvatarRowVersion != expectedRowVersion) return null;

        user.AvatarFileId = fileId;
        user.AvatarRowVersion = Guid.NewGuid();
        user.UpdatedAtUtc = updatedAtUtc;
        return user.AvatarRowVersion;
    }
}
