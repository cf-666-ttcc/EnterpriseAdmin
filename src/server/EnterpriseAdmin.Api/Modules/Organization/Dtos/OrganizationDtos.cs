namespace EnterpriseAdmin.Api.Modules.Organization.Dtos;

public sealed record DepartmentNodeDto(
    Guid Id,
    string Name,
    string Code,
    Guid? ParentId,
    bool IsActive,
    int SortOrder,
    IReadOnlyList<DepartmentNodeDto> Children);

public sealed record UserSummaryDto(
    Guid Id,
    string UserName,
    string DisplayName,
    string? Email,
    Guid? DepartmentId,
    string? DepartmentName,
    bool IsActive,
    IReadOnlyList<string> Roles,
    DateTime CreatedAtUtc);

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
    IReadOnlyList<RoleGrantDto> Grants);
