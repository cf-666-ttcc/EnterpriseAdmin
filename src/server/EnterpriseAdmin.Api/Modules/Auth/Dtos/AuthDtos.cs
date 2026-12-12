using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Modules.Auth.Dtos;

public sealed record CsrfTokenResponse(string Token, string HeaderName);

public sealed record LoginRequest(
    [Required(ErrorMessage = "请输入用户名")] string UserName,
    [Required(ErrorMessage = "请输入密码")] string Password);

public sealed record ChangePasswordRequest(
    [Required(ErrorMessage = "请输入当前密码")] string CurrentPassword,
    [Required(ErrorMessage = "请输入新密码")] [MinLength(8, ErrorMessage = "新密码长度至少为 8 位")] string NewPassword);

public sealed record CurrentUserDto(
    Guid Id,
    string UserName,
    string DisplayName,
    string? Email,
    Guid? DepartmentId,
    string? DepartmentName,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions);
