namespace EnterpriseAdmin.Api.Modules.Permissions.Dtos;

public sealed record RoleGrantDto(
    string PermissionCode,
    string ScopeType,
    bool IncludeSubDepartments,
    IReadOnlyCollection<Guid> SpecificDepartmentIds);

public sealed record RoleSummaryDto(
    Guid Id,
    string Name,
    string Description,
    bool IsSystemProtected,
    string RowVersion,
    IReadOnlyList<RoleGrantDto> Grants,
    IReadOnlyList<Guid> MenuIds);
