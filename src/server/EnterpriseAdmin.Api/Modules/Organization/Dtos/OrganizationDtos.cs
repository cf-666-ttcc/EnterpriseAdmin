namespace EnterpriseAdmin.Api.Modules.Organization.Dtos;

public sealed record DepartmentNodeDto(
    Guid Id,
    string Name,
    string Code,
    Guid? ParentId,
    bool IsActive,
    int SortOrder,
    IReadOnlyList<DepartmentNodeDto> Children,
    string RowVersion);

public sealed record UserSummaryDto(
    Guid Id,
    string UserName,
    string DisplayName,
    string? Email,
    Guid? DepartmentId,
    string? DepartmentName,
    bool IsActive,
    IReadOnlyList<string> Roles,
    DateTime CreatedAtUtc,
    Guid? PositionId = null,
    string? PositionName = null,
    bool IsLockedOut = false,
    DateTime? LockoutEndUtc = null,
    bool MustChangePassword = false,
    DateTime? PasswordChangedAtUtc = null);
