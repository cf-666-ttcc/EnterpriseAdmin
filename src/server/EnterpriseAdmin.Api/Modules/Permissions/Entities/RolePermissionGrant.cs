namespace EnterpriseAdmin.Api.Modules.Permissions.Entities;

public enum DataScopeType
{
    Self = 0,
    Department = 1,
    SpecificDepartments = 2,
    Company = 3
}

public sealed class RolePermissionGrant
{
    public Guid Id { get; set; }
    public Guid RoleId { get; set; }
    public ApplicationRole Role { get; set; } = null!;
    public string PermissionCode { get; set; } = string.Empty;
    public DataScopeType ScopeType { get; set; } = DataScopeType.Self;
    public bool IncludeSubDepartments { get; set; }
    public string? SpecificDepartmentIdsJson { get; set; }
}
