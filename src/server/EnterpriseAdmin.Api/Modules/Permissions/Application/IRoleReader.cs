using EnterpriseAdmin.Api.Modules.Permissions.Dtos;

namespace EnterpriseAdmin.Api.Modules.Permissions.Application;

public interface IRoleReader
{
    Task<IReadOnlyList<RoleSummaryDto>> ListAsync(CancellationToken ct);
    Task<RoleSummaryDto?> GetByIdAsync(Guid roleId, CancellationToken ct);
}
