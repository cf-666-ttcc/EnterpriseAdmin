using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;

namespace EnterpriseAdmin.Api.Modules.Permissions.Dtos;

public sealed record RoleGrantDto(
    string PermissionCode,
    [property: OpenApiStringEnum(typeof(DataScopeType))] string ScopeType,
    bool IncludeSubDepartments,
    IReadOnlyCollection<Guid> SpecificDepartmentIds);

public sealed record RoleSummaryDto(
    Guid Id,
    string Name,
    string Description,
    bool IsSystemProtected,
    string RowVersion,
    IReadOnlyList<RoleGrantDto> Grants,
    IReadOnlyList<Guid> MenuIds,
    int MemberCount = 0);

public sealed record CreateRoleRequest(
    [Required(ErrorMessage = "角色名称不能为空")][MaxLength(64)] string Name,
    [MaxLength(300)] string? Description);

public sealed record UpdateRoleRequest(
    [MaxLength(300)] string? Description,
    [Required] string RowVersion);

public sealed record CloneRoleRequest(
    [Required(ErrorMessage = "角色名称不能为空")] [MaxLength(64)] string Name,
    [MaxLength(300)] string? Description = null,
    bool IncludeMenus = true);

public sealed record AddRoleMembersRequest(
    [Required] [MinLength(1)] [MaxLength(100)] IReadOnlyList<Guid> UserIds);

public sealed record AddRoleMembersResultDto(
    int AddedCount,
    int SkippedCount);

public sealed record RoleMemberDto(
    Guid UserId,
    string UserName,
    string DisplayName,
    string? Email,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid? PositionId,
    string? PositionName,
    bool IsActive);

public sealed record RoleMembersPagedDto(
    IReadOnlyList<RoleMemberDto> Items,
    int Page,
    int PageSize,
    int TotalInScope,
    int TotalAllMembers);

public sealed record RoleMembersFilters(
    int? Page = null,
    int? PageSize = null,
    string? Keyword = null,
    Guid? DepartmentId = null,
    bool? IsActive = null);

public sealed record EffectiveUserInfoDto(
    Guid UserId,
    string UserName,
    string DisplayName,
    Guid? DepartmentId,
    string? DepartmentName,
    Guid? PositionId,
    string? PositionName,
    bool IsActive,
    bool IsLockedOut,
    bool IsSystemAdmin);

public sealed record EffectiveRoleInfoDto(
    Guid Id,
    string Name,
    bool IsSystemProtected);

public sealed record EffectiveDepartmentRefDto(
    Guid Id,
    string Name);

public sealed record EffectivePermissionSourceDto(
    Guid RoleId,
    string RoleName,
    string ScopeType,
    bool IncludeSubDepartments,
    IReadOnlyList<EffectiveDepartmentRefDto> SpecificDepartments);

public sealed record EffectivePermissionItemDto(
    string PermissionCode,
    string DisplayName,
    string ModuleKey,
    string ModuleStatus,
    bool BlockedByDisabledModule,
    string FinalScopeType,
    bool IsCompanyWide,
    bool IncludeSelf,
    IReadOnlyList<EffectiveDepartmentRefDto> ResolvedDepartments,
    IReadOnlyList<EffectivePermissionSourceDto> Sources);

public sealed record EffectivePermissionsDto(
    EffectiveUserInfoDto User,
    IReadOnlyList<EffectiveRoleInfoDto> Roles,
    IReadOnlyList<EffectivePermissionItemDto> EffectivePermissions,
    int AccessibleMenuCount,
    IReadOnlyList<string> ButtonCodes);
