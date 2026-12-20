using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Common.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Persistence;

public sealed class EfUserDirectoryReader(AppDbContext db) : IUserDirectoryReader, IUserAccountStatusReader
{
    public async Task<string> GetDisplayNameAsync(Guid userId, CancellationToken ct) =>
        await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => user.DisplayName)
            .FirstOrDefaultAsync(ct)
        ?? userId.ToString();

    public async Task<UserDirectoryEntry?> FindAsync(Guid userId, CancellationToken ct) =>
        await db.Users.AsNoTracking()
            .Where(user => user.Id == userId)
            .Select(user => new UserDirectoryEntry(user.Id, user.DepartmentId))
            .FirstOrDefaultAsync(ct);

    public Task<bool> IsActiveAsync(Guid userId, CancellationToken ct) =>
        db.Users.AsNoTracking().AnyAsync(user => user.Id == userId && user.IsActive, ct);
}
