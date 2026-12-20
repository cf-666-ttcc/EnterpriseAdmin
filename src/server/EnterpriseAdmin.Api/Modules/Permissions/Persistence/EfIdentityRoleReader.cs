using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Permissions.Persistence;

public sealed class EfIdentityRoleReader(AppDbContext db) : IIdentityRoleReader
{
    public async Task<IReadOnlyList<IdentityRoleAssignment>> GetAssignmentsAsync(
        IReadOnlyCollection<Guid> userIds,
        bool orderByRoleName,
        CancellationToken ct)
    {
        if (userIds.Count == 0) return [];

        var query = from link in db.UserRoles.AsNoTracking()
                    join role in db.Roles.AsNoTracking() on link.RoleId equals role.Id
                    where userIds.Contains(link.UserId)
                    select new { link.UserId, RoleName = role.Name ?? string.Empty };

        if (orderByRoleName)
        {
            query = query.OrderBy(assignment => assignment.RoleName);
        }

        var rows = await query.ToListAsync(ct);
        return rows.Select(row => new IdentityRoleAssignment(row.UserId, row.RoleName)).ToArray();
    }

    public async Task<IReadOnlyList<IdentityRoleLookup>> FindByIdsAsync(
        IReadOnlyCollection<Guid> roleIds,
        CancellationToken ct)
    {
        if (roleIds.Count == 0) return [];

        return await db.Roles.AsNoTracking()
            .Where(role => roleIds.Contains(role.Id))
            .Select(role => new IdentityRoleLookup(role.Id, role.Name ?? string.Empty))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<IdentityRoleLookup>> FindByNormalizedNamesAsync(
        IReadOnlyCollection<string> normalizedNames,
        CancellationToken ct)
    {
        if (normalizedNames.Count == 0) return [];

        return await db.Roles.AsNoTracking()
            .Where(role => role.NormalizedName != null && normalizedNames.Contains(role.NormalizedName))
            .Select(role => new IdentityRoleLookup(role.Id, role.Name ?? string.Empty))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<string>> GetPermissionCodesForRolesAsync(
        IReadOnlyCollection<string> normalizedRoleNames,
        CancellationToken ct)
    {
        if (normalizedRoleNames.Count == 0) return [];

        return await (from role in db.Roles.AsNoTracking()
                      join grant in db.RolePermissionGrants.AsNoTracking() on role.Id equals grant.RoleId
                      where role.NormalizedName != null && normalizedRoleNames.Contains(role.NormalizedName)
                      select grant.PermissionCode)
            .Distinct()
            .ToListAsync(ct);
    }

    [AllowUnscopedQuery("Global SystemAdmin count invariant check")]
    public async Task<IReadOnlyList<Guid>> GetActiveSystemAdminIdsAsync(CancellationToken ct) =>
        await (from link in db.UserRoles.AsNoTracking()
               join user in db.Users.AsNoTracking() on link.UserId equals user.Id
               join role in db.Roles.AsNoTracking() on link.RoleId equals role.Id
               where user.IsActive
                   && (role.NormalizedName == "SYSTEMADMIN" || role.Name == "SystemAdmin")
               orderby user.CreatedAtUtc, user.Id
               select user.Id)
            .ToListAsync(ct);
}
