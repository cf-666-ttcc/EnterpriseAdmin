namespace EnterpriseAdmin.Api.Modules.Organization.Contracts;

public sealed record DepartmentDirectoryEntry(Guid Id, string Name);

public interface IDepartmentDirectoryReader
{
    Task<DepartmentDirectoryEntry?> FindAsync(Guid departmentId, CancellationToken ct);
}
