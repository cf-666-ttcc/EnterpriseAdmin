using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.Models;

namespace EnterpriseAdmin.Api.Modules.Organization.Dtos;

public sealed record PositionDto(
    Guid Id,
    string Code,
    string Name,
    string? Description,
    Guid DepartmentId,
    string DepartmentName,
    int SortOrder,
    bool IsActive,
    int ActiveUserCount,
    string RowVersion,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    string? Category = null,
    string? CategoryLabel = null);

public sealed record CreatePositionRequest(
    [Required(ErrorMessage = "岗位编码不能为空")] [MaxLength(50)] string Code,
    [Required(ErrorMessage = "岗位名称不能为空")] [MaxLength(100)] string Name,
    [MaxLength(300)] string? Description,
    [Required(ErrorMessage = "所属部门不能为空")] Guid DepartmentId,
    [Range(0, 100000)] int SortOrder = 0,
    [MaxLength(64)] string? Category = null);

public sealed record UpdatePositionRequest(
    [MaxLength(50)] string? Code,
    [MaxLength(100)] string? Name,
    Optional<string?> Description,
    Guid? DepartmentId,
    [Range(0, 100000)] int? SortOrder,
    bool? IsActive,
    [Required(ErrorMessage = "缺少并发版本号")] string RowVersion,
    Optional<string?> Category);

public sealed record PositionListFilters(
    int? Page = null,
    int? PageSize = null,
    Guid? DepartmentId = null,
    bool? IsActive = null,
    string? Keyword = null,
    string? SortBy = null,
    string? SortDir = null,
    string? Category = null,
    DateTime? CreatedFromUtc = null,
    DateTime? CreatedToUtc = null);

public sealed record UserAssignmentHistoryDto(
    Guid Id,
    Guid UserId,
    Guid? FromDepartmentId,
    string? FromDepartmentName,
    Guid? ToDepartmentId,
    string? ToDepartmentName,
    Guid? FromPositionId,
    string? FromPositionName,
    Guid? ToPositionId,
    string? ToPositionName,
    string? Reason,
    Guid OperatorId,
    string OperatorName,
    Guid? BatchId,
    DateTime CreatedAtUtc);
