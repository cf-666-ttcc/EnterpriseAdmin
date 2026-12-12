using Microsoft.AspNetCore.Identity;

namespace EnterpriseAdmin.Api.Modules.Permissions.Entities;

public sealed class ApplicationRole : IdentityRole<Guid>
{
    public string Description { get; set; } = string.Empty;
    public bool IsSystemProtected { get; set; }
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public ICollection<RolePermissionGrant> PermissionGrants { get; set; } = [];
}
