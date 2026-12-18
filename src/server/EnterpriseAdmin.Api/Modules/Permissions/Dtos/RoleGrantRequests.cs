using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;

namespace EnterpriseAdmin.Api.Modules.Permissions.Dtos;

public sealed record RoleGrantInput(
    [Required] string PermissionCode,
    [Required] [property: OpenApiStringEnum(typeof(DataScopeType))] string ScopeType,
    bool IncludeSubDepartments = false,
    IReadOnlyCollection<Guid>? SpecificDepartmentIds = null);

public sealed record UpdateRoleGrantsRequest(
    [Required] string RowVersion,
    [Required] IReadOnlyList<RoleGrantInput> Grants,
    IReadOnlyCollection<Guid>? MenuIds = null);
