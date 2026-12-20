using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;

namespace EnterpriseAdmin.Api.Modules.Auth.Dtos;

public sealed record CsrfTokenResponse(string Token, string HeaderName);

public sealed record LoginRequest(
    [Required(ErrorMessage = "请输入用户名")] [MaxLength(100, ErrorMessage = "用户名长度不能超过 100 位")] string UserName,
    [Required(ErrorMessage = "请输入密码")] [MaxLength(128, ErrorMessage = "密码长度不能超过 128 位")] string Password,
    bool RememberMe = false);

public sealed record ChangePasswordRequest(
    [Required(ErrorMessage = "请输入当前密码")] [MaxLength(128, ErrorMessage = "密码长度不能超过 128 位")] string CurrentPassword,
    [Required(ErrorMessage = "请输入新密码")] [MinLength(8, ErrorMessage = "新密码长度至少为 8 位")] [MaxLength(128, ErrorMessage = "密码长度不能超过 128 位")] string NewPassword);

public sealed record CurrentUserDto(
    Guid Id,
    string UserName,
    string DisplayName,
    string? Email,
    Guid? DepartmentId,
    string? DepartmentName,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<UserMenuNodeDto> Menus,
    IReadOnlyList<string> ButtonCodes,
    IReadOnlyList<AccessibleRouteDto> AccessibleRoutes,
    string? AvatarUrl = null,
    IReadOnlyList<string>? EnabledModules = null,
    IReadOnlyDictionary<string, string>? ModuleStates = null,
    bool MustChangePassword = false,
    Guid? CurrentSessionId = null);

public sealed record UserSessionDto(
    Guid Id,
    Guid UserId,
    string UserName,
    string DisplayName,
    Guid? DepartmentId,
    string? DepartmentName,
    string? ClientIp,
    string? LastSeenIp,
    string DeviceSummary,
    DateTime CreatedAtUtc,
    DateTime LastSeenAtUtc,
    DateTime ExpiresAtUtc,
    DateTime AbsoluteExpiresAtUtc,
    DateTime? RevokedAtUtc,
    string? RevokeReason,
    bool IsCurrent);

public sealed record SessionSummaryDto(
    int ActiveSessionCount,
    int ActiveUserCount);

public sealed record RevokeSessionsResultDto(int RevokedCount);
