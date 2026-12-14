namespace EnterpriseAdmin.Api.Modules.Permissions;

public sealed record PermissionDefinition(
    string Code,
    string Resource,
    string Operation,
    string DisplayName,
    bool SupportsDataScope);

/// <summary>
/// Authoritative code-registered catalog of permission codes.
/// Business pages cannot arbitrarily fabricate permission codes.
/// </summary>
public static class PermissionCatalog
{
    public const string ExpensesRead = "expenses.read";
    public const string ExpensesCreate = "expenses.create";
    public const string ExpensesApprove = "expenses.approve";
    public const string ExpensesExport = "expenses.export";

    public const string AuditRead = "audit.read";

    public const string DepartmentsRead = "departments.read";
    public const string DepartmentsManage = "departments.manage";

    public const string UsersRead = "users.read";
    public const string UsersManage = "users.manage";

    public const string RolesRead = "roles.read";
    public const string RolesManage = "roles.manage";

    public const string MenusRead = "menus.read";
    public const string MenusManage = "menus.manage";

    public const string DictionariesManage = "dictionaries.manage";
    public const string SettingsManage = "settings.manage";

    public const string AssetsRead = "assets.read";
    public const string AssetsManage = "assets.manage";

    public static readonly IReadOnlyList<PermissionDefinition> All =
    [
        new(ExpensesRead, "expenses", "read", "查看费用申请", true),
        new(ExpensesCreate, "expenses", "create", "创建和提交费用申请", true),
        new(ExpensesApprove, "expenses", "approve", "审批费用申请", true),
        new(ExpensesExport, "expenses", "export", "导出费用申请", true),
        new(AuditRead, "audit", "read", "查看审计日志", false),
        new(DepartmentsRead, "departments", "read", "查看部门组织", true),
        new(DepartmentsManage, "departments", "manage", "管理部门组织", true),
        new(UsersRead, "users", "read", "查看用户列表", true),
        new(UsersManage, "users", "manage", "管理用户账号", true),
        new(RolesRead, "roles", "read", "查看角色权限", false),
        new(RolesManage, "roles", "manage", "管理角色权限", false),
        new(MenusRead, "menus", "read", "查看菜单与按钮配置", false),
        new(MenusManage, "menus", "manage", "管理菜单与按钮配置", false),
        new(DictionariesManage, "dictionaries", "manage", "管理数据字典", false),
        new(SettingsManage, "settings", "manage", "管理系统参数", false),
        new(AssetsRead, "assets", "read", "查看资产台账", true),
        new(AssetsManage, "assets", "manage", "管理资产台账", true),
    ];

    public static readonly IReadOnlyDictionary<string, PermissionDefinition> ByCode =
        All.ToDictionary(p => p.Code, StringComparer.Ordinal);

    public static readonly IReadOnlySet<string> AllCodes =
        new HashSet<string>(All.Select(p => p.Code), StringComparer.Ordinal);
}
