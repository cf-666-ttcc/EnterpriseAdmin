using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Permissions.Application;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Permissions.Persistence;

public sealed class EfRoleReader(AppDbContext db) : IRoleReader
{
    public async Task<IReadOnlyList<RoleSummaryDto>> ListAsync(CancellationToken ct)
    {
        var roles = await db.Roles
            .AsNoTracking()
            .AsSplitQuery()
            .Include(role => role.PermissionGrants)
            .Include(role => role.RoleMenus)
            .OrderBy(role => role.Name)
            .ToListAsync(ct);

        var memberCounts = await db.UserRoles
            .AsNoTracking()
            .GroupBy(userRole => userRole.RoleId)
            .Select(group => new { RoleId = group.Key, Count = group.Count() })
            .ToDictionaryAsync(item => item.RoleId, item => item.Count, ct);

        return roles.Select(role => RoleSummaryMapper.Map(role, memberCounts.GetValueOrDefault(role.Id))).ToList();
    }

    public async Task<RoleSummaryDto?> GetByIdAsync(Guid roleId, CancellationToken ct)
    {
        var role = await db.Roles
            .AsNoTracking()
            .AsSplitQuery()
            .Include(item => item.PermissionGrants)
            .Include(item => item.RoleMenus)
            .FirstOrDefaultAsync(item => item.Id == roleId, ct);

        if (role is null) return null;
        var memberCount = await db.UserRoles.AsNoTracking().CountAsync(userRole => userRole.RoleId == role.Id, ct);
        return RoleSummaryMapper.Map(role, memberCount);
    }
}
