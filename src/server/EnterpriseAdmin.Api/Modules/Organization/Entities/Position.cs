using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Modules.Organization.Entities;

public sealed class Position : IVersionedEntity
{
    [global::System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public string ConcurrencyErrorCode => "POSITION_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "岗位已变更";
    public string ConcurrencyErrorDetail => "岗位信息已被其他人修改，请刷新后重试。";

    public Guid Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Category { get; set; }
    public Guid DepartmentId { get; set; }
    public Department? Department { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
