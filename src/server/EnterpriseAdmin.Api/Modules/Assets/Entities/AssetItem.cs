using EnterpriseAdmin.Api.Modules.Organization.Entities;

namespace EnterpriseAdmin.Api.Modules.Assets.Entities;

/// <summary>
/// Reference sample entity for the "Assets" (资产台账) onboarding template module.
/// Demonstrates per-operation data scope isolation, optimistic concurrency (RowVersion), and transactional audit.
/// </summary>
public sealed class AssetItem
{
    public Guid Id { get; set; }
    public string AssetCode { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public Guid DepartmentId { get; set; }
    public Department? Department { get; set; }
    public Guid OwnerUserId { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public Guid RowVersion { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
