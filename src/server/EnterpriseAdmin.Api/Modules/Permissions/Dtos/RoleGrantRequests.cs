using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Modules.Permissions.Dtos;

public sealed record RoleGrantInput(
    [Required] string PermissionCode,
    [Required] string ScopeType,
    bool IncludeSubDepartments = false,
    IReadOnlyCollection<Guid>? SpecificDepartmentIds = null);

public sealed record UpdateRoleGrantsRequest(
    [Required] string RowVersion,
    [Required] IReadOnlyList<RoleGrantInput> Grants,
    IReadOnlyCollection<Guid>? MenuIds = null);
