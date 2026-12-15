using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.Organization.Entities;

namespace EnterpriseAdmin.Api.Modules.Assets.Entities;

/// <summary>
/// Reference sample entity for the "Assets" (资产台账) onboarding template module.
/// Demonstrates per-operation data scope isolation, optimistic concurrency (RowVersion), and transactional audit.
/// </summary>
public sealed class AssetItem : IConcurrencyConflictEntity, ISoftDeletable
{
    public string ConcurrencyErrorCode => "ASSET_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "资产已变更";
    public string ConcurrencyErrorDetail => "数据已被其他人修改，请刷新后重试。";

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
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public Guid? DeletedByUserId { get; set; }
}
