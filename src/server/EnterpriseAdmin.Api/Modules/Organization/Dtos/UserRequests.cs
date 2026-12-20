using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.Models;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace EnterpriseAdmin.Api.Modules.Organization.Dtos;

public sealed record CreateUserRequest(
    [Required(ErrorMessage = "用户名不能为空")] [MaxLength(64)] string UserName,
    [Required(ErrorMessage = "显示名称不能为空")] [MaxLength(100)] string DisplayName,
    [Required(ErrorMessage = "邮箱不能为空")] [EmailAddress] [MaxLength(256)] string Email,
    [Required(ErrorMessage = "初始密码不能为空")] [MinLength(8)] [MaxLength(128)] string InitialPassword,
    Guid? DepartmentId,
    IReadOnlyList<string>? Roles = null,
    IReadOnlyList<Guid>? RoleIds = null,
    Guid? PositionId = null,
    bool MustChangePassword = true);

public sealed record UpdateUserRequest(
    [MaxLength(100)] string? DisplayName,
    [EmailAddress] [MaxLength(256)] string? Email,
    Optional<Guid?> DepartmentId,
    Optional<Guid?> PositionId,
    [MaxLength(500)] string? TransferReason = null);

public sealed record AssignUserRolesRequest(
    IReadOnlyList<string>? Roles = null,
    IReadOnlyList<Guid>? RoleIds = null);

public sealed record UserListQuery(
    int? Page = null,
    int? PageSize = null,
    Guid? DepartmentId = null,
    Guid? PositionId = null,
    bool? IsActive = null,
    string? Keyword = null,
    bool? IsLockedOut = null)
{
    [BindNever]
    public Guid CurrentUserId { get; init; }
}

public sealed record UserAssignmentHistoryQuery(int? Page = null, int? PageSize = null);

public sealed record ResetPasswordRequest(
    [Required(ErrorMessage = "请输入新密码")] [MinLength(8, ErrorMessage = "新密码长度至少为 8 位")] [MaxLength(128, ErrorMessage = "密码长度不能超过 128 位")] string NewPassword,
    bool RequirePasswordChange = true,
    bool UnlockAccount = true);
