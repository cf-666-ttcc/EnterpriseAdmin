using EnterpriseAdmin.Api.Common.Errors;
namespace EnterpriseAdmin.Api.Modules.Organization.Entities;

public sealed class Department : IVersionedEntity
{
    [global::System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public Guid RowVersion { get; set; } = Guid.NewGuid();
    public string ConcurrencyErrorCode => "DEPARTMENT_VERSION_CONFLICT";
    public string ConcurrencyErrorTitle => "部门已变更";
    public string ConcurrencyErrorDetail => "数据已被其他人修改，请刷新后重试。";

    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public Guid? ParentId { get; set; }
    public Department? Parent { get; set; }
    public ICollection<Department> Children { get; set; } = [];
    public bool IsActive { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}
