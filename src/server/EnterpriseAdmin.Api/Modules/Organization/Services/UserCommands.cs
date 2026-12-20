using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;

namespace EnterpriseAdmin.Api.Modules.Organization.Services;

public sealed record UserByIdQuery(Guid CurrentUserId, Guid UserId);

public sealed record UserAssignmentHistoryCommand(
    Guid CurrentUserId,
    Guid UserId,
    int? Page,
    int? PageSize);

public sealed record CreateUserCommand(Guid CurrentUserId, CreateUserRequest Request, string TraceId);

public sealed record UpdateUserCommand(
    Guid CurrentUserId,
    Guid UserId,
    UpdateUserRequest Request,
    string TraceId);

public sealed record UserActionCommand(Guid CurrentUserId, Guid UserId, string TraceId);

public sealed record AssignUserRolesCommand(
    Guid CurrentUserId,
    Guid UserId,
    AssignUserRolesRequest Request,
    string TraceId);

public sealed record ResetUserPasswordCommand(
    Guid CurrentUserId,
    Guid UserId,
    ResetPasswordRequest Request,
    string TraceId);

public sealed record UnlockUserCommand(Guid CurrentUserId, Guid UserId, string TraceId);

public sealed record PreviewUserBatchCommand(Guid Owner, UserBatchInput Input);

public sealed record ConfirmUserBatchCommand(Guid Owner, Guid BatchId, string TraceId);

internal sealed record UserSummaryMappingInput(
    ApplicationUser User,
    string? DepartmentName,
    string? PositionName,
    IEnumerable<string> Roles,
    DateTimeOffset? UtcNow = null);

internal sealed record LastActiveAdminCheck(Guid TargetUserId, IReadOnlyCollection<Guid> ActiveAdminIds);

internal sealed record UserRoleDelegationCheck(IReadOnlyList<string> ActorRoles, IReadOnlyList<string> TargetRoles);
