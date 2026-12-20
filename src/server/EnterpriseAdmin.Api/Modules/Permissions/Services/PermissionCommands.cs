using EnterpriseAdmin.Api.Modules.Permissions.Dtos;

namespace EnterpriseAdmin.Api.Modules.Permissions.Services;

public sealed record CreateMenuCommand(Guid UserId, string TraceId, CreateMenuRequest Request);

public sealed record UpdateMenuCommand(Guid UserId, string TraceId, Guid MenuId, UpdateMenuRequest Request);

public sealed record DeleteMenuCommand(Guid UserId, string TraceId, Guid MenuId);

public sealed record UpdateRoleGrantsCommand(
    Guid UserId,
    Guid RoleId,
    UpdateRoleGrantsRequest Request,
    string TraceId);

public sealed record UserNavigationQuery(
    IReadOnlyList<Guid> RoleIds,
    IReadOnlyList<string> PermissionCodes);
