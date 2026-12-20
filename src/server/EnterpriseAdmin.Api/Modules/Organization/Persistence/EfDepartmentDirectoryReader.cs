using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Persistence;

public sealed class EfDepartmentDirectoryReader(AppDbContext db) : IDepartmentDirectoryReader
{
    public async Task<DepartmentDirectoryEntry?> FindAsync(Guid departmentId, CancellationToken ct) =>
        await db.Departments.AsNoTracking()
            .Where(department => department.Id == departmentId)
            .Select(department => new DepartmentDirectoryEntry(department.Id, department.Name))
            .FirstOrDefaultAsync(ct);
}
