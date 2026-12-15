using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.Models;

namespace EnterpriseAdmin.Api.Modules.Organization.Dtos;

public sealed record CreateDepartmentRequest(
    [Required(ErrorMessage = "部门名称不能为空")] [MaxLength(100)] string Name,
    [Required(ErrorMessage = "部门编码不能为空")] [MaxLength(50)] string Code,
    Guid? ParentId,
    int SortOrder = 0);

public sealed record UpdateDepartmentRequest(
    [MaxLength(100)] string? Name,
    Optional<Guid?> ParentId,
    bool? IsActive,
    int? SortOrder,
    [Required] string RowVersion);
