using EnterpriseAdmin.Api.Modules.Organization.Dtos;

namespace EnterpriseAdmin.Api.Modules.Organization.Services;

public sealed record PositionListCommand(Guid CurrentUserId, PositionListFilters Filters);

public sealed record PositionLookupQuery(Guid CurrentUserId, Guid PositionId);

public sealed record CreatePositionCommand(Guid CurrentUserId, string TraceId, CreatePositionRequest Request);

public sealed record UpdatePositionCommand(
    Guid CurrentUserId,
    string TraceId,
    Guid PositionId,
    UpdatePositionRequest Request);

public sealed record CreateDepartmentCommand(Guid UserId, string TraceId, CreateDepartmentRequest Request);

public sealed record UpdateDepartmentCommand(
    Guid UserId,
    string TraceId,
    Guid DepartmentId,
    UpdateDepartmentRequest Request);
