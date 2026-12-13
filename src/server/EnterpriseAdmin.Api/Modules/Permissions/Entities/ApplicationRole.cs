using EnterpriseAdmin.Api.Common.Errors;
using Microsoft.AspNetCore.Identity;

namespace EnterpriseAdmin.Api.Modules.Permissions.Entities;

public sealed class ApplicationRole : IdentityRole<Guid>, IConcurrencyConflictEntity
{
    public string Description { get; set; } = string.Empty;
    public bool IsSystemProtected { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public ICollection<RolePermissionGrant> PermissionGrants { get; set; } = [];
    public ICollection<RoleMenu> RoleMenus { get; set; } = [];

    public string ConcurrencyErrorCode => "ROLE_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "角色信息已变更";
    public string ConcurrencyErrorDetail => "角色配置已被其他操作修改，请刷新后重试。";
}
