using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

public sealed class EfAudienceDirectory(AppDbContext db) : IAudienceDirectory
{
    public async Task<AudienceResolution> ResolveAsync(AudienceSelection selection, CancellationToken ct)
    {
        var departments = selection.DepartmentIds.Distinct().ToArray();
        var roles = selection.RoleIds.Distinct().ToArray();
        var users = selection.UserIds.Distinct().ToArray();

        var activeDepartments = await db.Departments.AsNoTracking()
            .Where(department => department.IsActive && departments.Contains(department.Id))
            .Select(department => department.Id)
            .ToListAsync(ct);
        var validRoles = await db.Roles.AsNoTracking()
            .Where(role => roles.Contains(role.Id))
            .Select(role => role.Id)
            .ToListAsync(ct);

        var members = await db.Users.AsNoTracking()
            .Where(user => user.IsActive && (selection.All
                || users.Contains(user.Id)
                || (user.DepartmentId.HasValue && departments.Contains(user.DepartmentId.Value))
                || db.UserRoles.Any(link => link.UserId == user.Id && roles.Contains(link.RoleId))))
            .OrderBy(user => user.Id)
            .Select(user => new AudienceMember(user.Id, user.DisplayName, user.DepartmentId))
            .ToListAsync(ct);

        return new AudienceResolution(
            departments.Except(activeDepartments).ToArray(),
            roles.Except(validRoles).ToArray(),
            members);
    }
}
