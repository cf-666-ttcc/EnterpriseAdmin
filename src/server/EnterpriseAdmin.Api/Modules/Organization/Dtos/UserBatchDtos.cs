using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.OpenApi;

namespace EnterpriseAdmin.Api.Modules.Organization.Dtos;

public sealed record UserBatchInput(
    Guid[] Ids,
    [property: OpenApiStringEnum("transfer", "enable", "disable")] string Action,
    Guid? DepartmentId,
    Guid? PositionId,
    [MaxLength(500)] string? Reason);
public sealed record UserChange(Guid Id, string Name, string? Department, string? Position,
    IList<string> Roles, string Version, string? Blocked);
public sealed record UserBatchPreview(Guid Id, List<UserChange> Rows);
