using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Modules.Permissions.Entities;

/// <summary>
/// Classification of a database-configured navigation/permission resource node.
/// </summary>
public enum MenuType
{
    Directory = 0,
    Menu = 1,
    Button = 2
}

/// <summary>
/// Database-configured menu, directory, or page button resource forming a hierarchical tree.
/// </summary>
public sealed class MenuItem : IConcurrencyConflictEntity
{
    public Guid Id { get; set; }
    public Guid? ParentId { get; set; }
    public MenuItem? Parent { get; set; }
    public ICollection<MenuItem> Children { get; set; } = [];

    public MenuType Type { get; set; } = MenuType.Menu;
    public string Code { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Path { get; set; }
    public string? ComponentKey { get; set; }
    public string? Icon { get; set; }
    public string? PermissionCode { get; set; }

    public int SortOrder { get; set; }
    public bool IsVisible { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public bool IsPublic { get; set; }
    public bool IsSystemProtected { get; set; }

    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }

    public ICollection<RoleMenu> RoleMenus { get; set; } = [];

    public string ConcurrencyErrorCode => "MENU_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "菜单配置已变更";
    public string ConcurrencyErrorDetail => "该菜单或按钮配置已被其他操作修改，请刷新后重试。";
}
