using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Modules.Assets.Dtos;

public sealed record AssetSummaryDto(
    Guid Id,
    string AssetCode,
    string Name,
    string Category,
    Guid DepartmentId,
    string DepartmentName,
    Guid OwnerUserId,
    bool IsActive,
    Guid RowVersion,
    DateTime UpdatedAtUtc);

public sealed record AssetDetailDto(
    Guid Id,
    string AssetCode,
    string Name,
    string Category,
    Guid DepartmentId,
    string DepartmentName,
    Guid OwnerUserId,
    bool IsActive,
    string? Notes,
    Guid RowVersion,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);

public sealed record CreateAssetRequest(
    [Required(ErrorMessage = "资产编码不能为空")] [MaxLength(50)] string AssetCode,
    [Required(ErrorMessage = "资产名称不能为空")] [MaxLength(120)] string Name,
    [Required(ErrorMessage = "资产类别不能为空")] [MaxLength(60)] string Category,
    Guid? DepartmentId,
    [MaxLength(500)] string? Notes);

public sealed record UpdateAssetRequest(
    [Required(ErrorMessage = "资产名称不能为空")] [MaxLength(120)] string Name,
    [Required(ErrorMessage = "资产类别不能为空")] [MaxLength(60)] string Category,
    [MaxLength(500)] string? Notes,
    [Required] Guid RowVersion);

public sealed record DeactivateAssetRequest(
    [Required] Guid RowVersion,
    [MaxLength(300)] string? Reason);
