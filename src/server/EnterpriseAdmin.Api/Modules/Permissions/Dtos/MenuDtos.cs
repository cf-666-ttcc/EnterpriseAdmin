using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;

namespace EnterpriseAdmin.Api.Modules.Permissions.Dtos;

/// <summary>
/// Full menu/button tree node for administrative management and role permission assignment.
/// </summary>
public sealed record MenuTreeNodeDto(
    Guid Id,
    Guid? ParentId,
    [property: OpenApiStringEnum(typeof(MenuType))] string Type,
    string Code,
    string Title,
    string? Path,
    string? ComponentKey,
    string? Icon,
    string? PermissionCode,
    bool SupportsDataScope,
    int SortOrder,
    bool IsVisible,
    bool IsActive,
    bool IsPublic,
    bool IsSystemProtected,
    string RowVersion,
    IReadOnlyList<MenuTreeNodeDto> Children);

/// <summary>
/// Lean navigation node returned to the authenticated user for rendering the dynamic sidebar.
/// </summary>
public sealed record UserMenuNodeDto(
    Guid Id,
    string Code,
    [property: OpenApiStringEnum(typeof(MenuType))] string Type,
    string Title,
    string? Path,
    string? ComponentKey,
    string? Icon,
    int SortOrder,
    IReadOnlyList<UserMenuNodeDto> Children);

/// <summary>
/// Authorized route entry (including hidden routes such as detail pages) for route guarding and breadcrumbs.
/// </summary>
public sealed record AccessibleRouteDto(
    Guid MenuId,
    string Code,
    string Path,
    string Title,
    string? ComponentKey,
    IReadOnlyList<string> ParentTitles,
    bool IsVisible);

/// <summary>
/// Resolved navigation payload for an authenticated user.
/// </summary>
public sealed record UserNavigationResult(
    IReadOnlyList<UserMenuNodeDto> Menus,
    IReadOnlyList<string> ButtonCodes,
    IReadOnlyList<AccessibleRouteDto> AccessibleRoutes);

public sealed record CreateMenuRequest(
    Guid? ParentId,
    [Required(ErrorMessage = "资源类型不能为空")] [property: OpenApiStringEnum(typeof(MenuType))] string Type,
    [Required(ErrorMessage = "资源编码不能为空")] [MaxLength(100)] string Code,
    [Required(ErrorMessage = "显示名称不能为空")] [MaxLength(100)] string Title,
    [MaxLength(200)] string? Path = null,
    [MaxLength(100)] string? ComponentKey = null,
    [MaxLength(64)] string? Icon = null,
    [MaxLength(100)] string? PermissionCode = null,
    int SortOrder = 0,
    bool IsVisible = true,
    bool IsActive = true,
    bool IsPublic = false);

public sealed record UpdateMenuRequest(
    Optional<Guid?> ParentId,
    [property: OpenApiStringEnum(typeof(MenuType))] string? Type,
    [MaxLength(100)] string? Code,
    [MaxLength(100)] string? Title,
    Optional<string?> Path,
    Optional<string?> ComponentKey,
    Optional<string?> Icon,
    Optional<string?> PermissionCode,
    int? SortOrder,
    bool? IsVisible,
    bool? IsActive,
    bool? IsPublic,
    [Required(ErrorMessage = "缺少并发版本号")] string RowVersion);
