using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Modules.Permissions.Entities;

public enum DataScopeType
{
    Self = 0,
    Department = 1,
    SpecificDepartments = 2,
    Company = 3
}

public sealed class RolePermissionGrant : IConcurrencyConflictEntity
{
    public Guid Id { get; set; }
    public Guid RoleId { get; set; }
    public ApplicationRole Role { get; set; } = null!;
    public string PermissionCode { get; set; } = string.Empty;
    public DataScopeType ScopeType { get; set; } = DataScopeType.Self;
    public bool IncludeSubDepartments { get; set; }
    public string? SpecificDepartmentIdsJson { get; set; }

    public string ConcurrencyErrorCode => "ROLE_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "角色信息已变更";
    public string ConcurrencyErrorDetail => "角色配置已被其他操作修改，请刷新后重试。";
}
