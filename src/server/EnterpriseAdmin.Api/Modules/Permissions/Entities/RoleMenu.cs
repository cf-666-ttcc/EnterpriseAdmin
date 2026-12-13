namespace EnterpriseAdmin.Api.Modules.Permissions.Entities;

/// <summary>
/// Associates an ApplicationRole with an authorized MenuItem (Directory, Menu, or Button).
/// </summary>
public sealed class RoleMenu
{
    public Guid Id { get; set; }
    public Guid RoleId { get; set; }
    public ApplicationRole Role { get; set; } = null!;
    public Guid MenuItemId { get; set; }
    public MenuItem MenuItem { get; set; } = null!;
}
