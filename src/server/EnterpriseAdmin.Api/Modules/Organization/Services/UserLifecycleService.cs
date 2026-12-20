using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Services;

public sealed class UserLifecycleService
{
    private const string SystemAdminRoleName = "SystemAdmin";

    private readonly AppDbContext _dbContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IIdentityRoleReader _identityRoles;
    private readonly IAuditWriter _auditWriter;
    private readonly TimeProvider _timeProvider;
    private readonly IReadOnlyList<IUserDeactivationHook> _deactivationHooks;

    public UserLifecycleService(
        AppDbContext dbContext,
        UserManager<ApplicationUser> userManager,
        IAuthorizationScopeService authScope,
        IIdentityRoleReader identityRoles,
        IAuditWriter auditWriter,
        TimeProvider? timeProvider = null,
        IEnumerable<IUserDeactivationHook>? deactivationHooks = null)
    {
        _dbContext = dbContext;
        _userManager = userManager;
        _authScope = authScope;
        _identityRoles = identityRoles;
        _auditWriter = auditWriter;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _deactivationHooks = (deactivationHooks ?? []).ToList();
    }

    public async Task<UserSummaryDto> CreateAsync(CreateUserCommand command, CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var request = command.Request;
        var traceId = command.TraceId;
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(currentUserId, OrganizationModule.UsersManage), ct);

        if (!manageScope.IsCompanyWide
            && (!request.DepartmentId.HasValue || !manageScope.AllowedDepartmentIds.Contains(request.DepartmentId.Value)))
        {
            throw ApiException.Forbidden("USER_DEPARTMENT_SCOPE_FORBIDDEN", "无权在所选部门下创建用户");
        }

        return await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            string? departmentName = null;
            if (request.DepartmentId.HasValue)
            {
                var dept = await _dbContext.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == request.DepartmentId.Value, token)
                    ?? throw ApiException.BadRequest("DEPARTMENT_NOT_FOUND", "所属部门不存在");
                if (!dept.IsActive)
                {
                    throw ApiException.Conflict("DEPARTMENT_INACTIVE", "无法将用户归属到已停用的部门");
                }
                departmentName = dept.Name;
            }

            string? positionName = null;
            if (request.PositionId.HasValue)
            {
                var pos = await _dbContext.Positions.AsNoTracking().FirstOrDefaultAsync(p => p.Id == request.PositionId.Value, token);
                if (pos is null || (!manageScope.IsCompanyWide && !manageScope.AllowedDepartmentIds.Contains(pos.DepartmentId)))
                {
                    throw ApiException.BadRequest("POSITION_NOT_FOUND", "所属岗位不存在");
                }
                if (!request.DepartmentId.HasValue || pos.DepartmentId != request.DepartmentId.Value)
                {
                    throw ApiException.BadRequest("POSITION_DEPARTMENT_MISMATCH", "主岗位必须属于用户所在的主部门");
                }
                if (!pos.IsActive)
                {
                    throw ApiException.Conflict("POSITION_INACTIVE", "无法分配已停用的岗位");
                }
                positionName = pos.Name;
            }

            var userName = request.UserName.Trim();
            if (await _userManager.FindByNameAsync(userName) is not null)
            {
                throw ApiException.Conflict("USER_ALREADY_EXISTS", "用户名已存在");
            }

            var email = request.Email.Trim();
            if (await _userManager.FindByEmailAsync(email) is not null)
            {
                throw ApiException.Conflict("EMAIL_ALREADY_EXISTS", "邮箱已被其他账号使用");
            }

            var resolvedRoles = await ResolveTargetRoleNamesAsync(request.Roles, request.RoleIds, token);
            if (resolvedRoles.Count > 0)
            {
                UserIdentityPolicy.EnsureCanDelegateRoles(new UserRoleDelegationCheck(actor.Roles, resolvedRoles));
                await _authScope.EnsureCanDelegateRolesAsync(actor, resolvedRoles, token);
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var user = new ApplicationUser
            {
                Id = Guid.CreateVersion7(),
                UserName = userName,
                DisplayName = request.DisplayName.Trim(),
                Email = email,
                EmailConfirmed = true,
                DepartmentId = request.DepartmentId,
                PositionId = request.PositionId,
                IsActive = true,
                MustChangePassword = request.MustChangePassword,
                PasswordChangedAtUtc = request.MustChangePassword ? null : utcNow,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };

            var createResult = await _userManager.CreateAsync(user, request.InitialPassword);
            if (!createResult.Succeeded)
            {
                throw ApiException.BadRequest("USER_CREATE_FAILED", "创建用户失败", new Dictionary<string, string[]>
                {
                    ["initialPassword"] = createResult.Errors.Select(e => e.Description).ToArray(),
                    ["user"] = createResult.Errors.Select(e => e.Description).ToArray()
                });
            }

            if (resolvedRoles.Count > 0)
            {
                EnsureIdentitySucceeded(await _userManager.AddToRolesAsync(user, resolvedRoles), "USER_ROLE_ASSIGN_FAILED", "分配初始角色失败");
            }

            if (user.DepartmentId.HasValue || user.PositionId.HasValue)
            {
                _dbContext.UserAssignmentHistory.Add(new UserAssignmentHistory
                {
                    Id = Guid.CreateVersion7(),
                    UserId = user.Id,
                    ToDepartmentId = user.DepartmentId,
                    ToDepartmentName = departmentName,
                    ToPositionId = user.PositionId,
                    ToPositionName = positionName,
                    Reason = "入职分配",
                    OperatorId = currentUserId,
                    OperatorName = actor.DisplayName,
                    CreatedAtUtc = utcNow
                });
            }

            _auditWriter.Stage(
                new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                    currentUserId,
                    actor.DisplayName,
                    "users.create",
                    "User",
                    user.Id.ToString(),
                    "Success",
                    traceId,
                    new Dictionary<string, object?>
                    {
                        ["userName"] = user.UserName,
                        ["targetUserId"] = user.Id
                    }
                )
            );
            await _dbContext.SaveChangesAsync(token);

            var roles = await _userManager.GetRolesAsync(user);
            return UserSummaryMapper.Map(new UserSummaryMappingInput(user, departmentName, positionName, roles, _timeProvider.GetUtcNow()));
        }, ct);
    }

    internal sealed record Target(ApplicationUser User, List<string> Roles);
    internal sealed record Assignment(Department? Department, Position? Position);

    internal async Task<List<Target>> LoadTargetsAsync(Guid owner, EffectiveDataScope scope, Guid[] ids,
        bool preview, CancellationToken ct)
    {
        var query = _authScope.ApplyUserScope(
            _dbContext.Users,
            owner,
            scope,
            user => user.Id,
            user => user.DepartmentId);
        if (preview) query = query.AsNoTracking();
        var users = await query.Include(u => u.Department).Include(u => u.Position)
            .Where(u => ids.Contains(u.Id)).OrderBy(u => u.Id).ToListAsync(ct);
        if (users.Count != ids.Length) throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
        var roles = await _identityRoles.GetAssignmentsAsync(ids, orderByRoleName: true, ct);
        var byUser = roles.ToLookup(assignment => assignment.UserId, assignment => assignment.RoleName);
        return users.Select(u => new Target(u, byUser[u.Id].ToList())).ToList();
    }

    internal async Task<Assignment> LoadAssignmentAsync(UpdateUserRequest request, CancellationToken ct)
    {
        var department = request.DepartmentId.Value is Guid deptId
            ? await _dbContext.Departments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == deptId, ct) : null;
        var position = request.PositionId.Value is Guid positionId
            ? await _dbContext.Positions.AsNoTracking().SingleOrDefaultAsync(p => p.Id == positionId, ct) : null;
        return new(department, position);
    }

    public async Task<UserSummaryDto> UpdateAsync(UpdateUserCommand command, CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var id = command.UserId;
        var request = command.Request;
        var traceId = command.TraceId;
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(currentUserId, OrganizationModule.UsersManage), ct);

        return await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var target = (await LoadTargetsAsync(currentUserId, manageScope, [id], false, token)).Single();
            var assignment = await LoadAssignmentAsync(request, token);
            return await ApplyUpdateAsync(actor, manageScope, target, request, assignment, traceId, false, null, token);
        }, ct);
    }

    internal async Task<UserSummaryDto> ApplyUpdateAsync(UserAuthContext actor, EffectiveDataScope manageScope,
        Target target, UpdateUserRequest request, Assignment assignment, string traceId, bool preview, Guid? batchId, CancellationToken token)
    {
        var currentUserId = actor.UserId;
        var (user, currentRoles) = target;
        EnsureCanModifyTargetUser(actor.Roles, currentRoles);

        if (!string.IsNullOrWhiteSpace(request.DisplayName))
        {
            user.DisplayName = request.DisplayName.Trim();
        }

        string? nextEmailToSet = null;
        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            var nextEmail = request.Email.Trim();
            if (!string.Equals(nextEmail, user.Email, StringComparison.OrdinalIgnoreCase))
            {
                var existing = await _userManager.FindByEmailAsync(nextEmail);
                if (existing != null && existing.Id != user.Id)
                {
                    throw ApiException.Conflict("EMAIL_ALREADY_EXISTS", "邮箱已被其他账号使用");
                }
                nextEmailToSet = nextEmail;
            }
        }

        var oldDepartmentId = user.DepartmentId;
        var assignedDepartmentId = oldDepartmentId;
        var oldDepartmentName = user.Department?.Name;
        var oldPositionId = user.PositionId;
        var oldPositionName = user.Position?.Name;

        string? departmentName = oldDepartmentName;
        var departmentChanged = request.DepartmentId.IsSpecified && request.DepartmentId.Value != oldDepartmentId;
        if (departmentChanged)
        {
            var nextDeptId = request.DepartmentId.Value;
            if (nextDeptId.HasValue)
            {
                if (!manageScope.IsCompanyWide && !manageScope.AllowedDepartmentIds.Contains(nextDeptId.Value))
                {
                    throw ApiException.Forbidden("USER_DEPARTMENT_SCOPE_FORBIDDEN", "无权将用户调动至数据范围之外的部门");
                }

                var dept = assignment.Department
                    ?? throw ApiException.BadRequest("DEPARTMENT_NOT_FOUND", "目标部门不存在");
                if (user.IsActive && !dept.IsActive)
                {
                    throw ApiException.Conflict("DEPARTMENT_INACTIVE", "无法将启用状态的用户调动至已停用的部门");
                }
                assignedDepartmentId = dept.Id;
                departmentName = dept.Name;
            }
            else
            {
                if (!manageScope.IsCompanyWide)
                {
                    throw ApiException.Forbidden("USER_DEPARTMENT_SCOPE_FORBIDDEN", "无权清除用户所属部门");
                }

                assignedDepartmentId = null;
                departmentName = null;
            }
        }

        string? positionName = oldPositionName;
        var nextPositionId = request.PositionId.IsSpecified ? request.PositionId.Value : oldPositionId;
        if (departmentChanged && oldPositionId.HasValue && !request.PositionId.IsSpecified)
        {
            throw ApiException.BadRequest("POSITION_TRANSFER_REQUIRED", "变更主部门时，请明确更换为目标部门的有效岗位或清空原岗位");
        }

        var positionChanged = nextPositionId != oldPositionId;
        if (positionChanged || (departmentChanged && nextPositionId.HasValue))
        {
            if (nextPositionId.HasValue)
            {
                var targetPos = assignment.Position;
                if (targetPos is null || (!manageScope.IsCompanyWide && !manageScope.AllowedDepartmentIds.Contains(targetPos.DepartmentId)))
                {
                    throw ApiException.BadRequest("POSITION_NOT_FOUND", "目标岗位不存在");
                }
                if (!assignedDepartmentId.HasValue || targetPos.DepartmentId != assignedDepartmentId.Value)
                {
                    throw ApiException.BadRequest("POSITION_DEPARTMENT_MISMATCH", "主岗位必须属于用户所在的主部门");
                }
                if (!targetPos.IsActive)
                {
                    throw ApiException.Conflict("POSITION_INACTIVE", "无法分配已停用的岗位");
                }
                positionName = targetPos.Name;
            }
            else
            {
                positionName = null;
            }
        }

        if (preview) return UserSummaryMapper.Map(new UserSummaryMappingInput(user, departmentName, positionName, currentRoles, _timeProvider.GetUtcNow()));
        user.DepartmentId = assignedDepartmentId;
        user.PositionId = nextPositionId;

        if (nextEmailToSet is not null)
        {
            EnsureIdentitySucceeded(await _userManager.SetEmailAsync(user, nextEmailToSet), "USER_UPDATE_FAILED", "更新邮箱失败");
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        user.UpdatedAtUtc = utcNow;
        if (departmentChanged || positionChanged)
        {
            _dbContext.UserAssignmentHistory.Add(new UserAssignmentHistory
            {
                Id = Guid.CreateVersion7(),
                UserId = user.Id,
                FromDepartmentId = oldDepartmentId,
                FromDepartmentName = oldDepartmentName,
                ToDepartmentId = user.DepartmentId,
                ToDepartmentName = departmentName,
                FromPositionId = oldPositionId,
                FromPositionName = oldPositionName,
                ToPositionId = user.PositionId,
                ToPositionName = positionName,
                BatchId = batchId,
                Reason = string.IsNullOrWhiteSpace(request.TransferReason) ? null : request.TransferReason.Trim(),
                OperatorId = currentUserId,
                OperatorName = actor.DisplayName,
                CreatedAtUtc = utcNow
            });
        }

        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                currentUserId,
                actor.DisplayName,
                "users.update",
                "User",
                user.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["targetUserId"] = user.Id,
                    ["departmentId"] = user.DepartmentId,
                    ["fromDepartmentId"] = oldDepartmentId,
                    ["toDepartmentId"] = user.DepartmentId,
                    ["fromPositionId"] = oldPositionId,
                    ["toPositionId"] = user.PositionId
                }
            )
        );
        await _dbContext.SaveChangesAsync(token);

        return UserSummaryMapper.Map(new UserSummaryMappingInput(user, departmentName, positionName, currentRoles, _timeProvider.GetUtcNow()));
    }

    public async Task DisableAsync(UserActionCommand command, CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var id = command.UserId;
        var traceId = command.TraceId;
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(currentUserId, OrganizationModule.UsersManage), ct);

        await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var target = (await LoadTargetsAsync(currentUserId, manageScope, [id], false, token)).Single();
            await ApplyDisableAsync(actor, target, traceId, false, token);
        }, ct);
    }

    internal async Task ApplyDisableAsync(UserAuthContext actor, Target target, string traceId, bool preview, CancellationToken token)
    {
        var currentUserId = actor.UserId;
        var (user, targetRoles) = target;
        EnsureCanModifyTargetUser(actor.Roles, targetRoles);

        if (user.IsActive)
        {
            if (preview) return;
            if (targetRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase))
                await EnsureNotLastActiveSystemAdminAsync(user.Id, token);
            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            user.IsActive = false;
            user.UpdatedAtUtc = utcNow;
            EnsureIdentitySucceeded(await _userManager.UpdateSecurityStampAsync(user), "USER_DISABLE_FAILED", "停用账号失败");

            foreach (var hook in _deactivationHooks)
            {
                await hook.OnUserDisabledAsync(user.Id, currentUserId, actor.DisplayName, traceId, utcNow, token);
            }

            _auditWriter.Stage(
                new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                    currentUserId,
                    actor.DisplayName,
                    "users.disable",
                    "User",
                    user.Id.ToString(),
                    "Success",
                    traceId,
                    new Dictionary<string, object?>
                    {
                        ["targetUserId"] = user.Id
                    }
                )
            );
            await _dbContext.SaveChangesAsync(token);
        }
    }

    public async Task EnableAsync(UserActionCommand command, CancellationToken ct)
    {
        var currentUserId = command.CurrentUserId;
        var id = command.UserId;
        var traceId = command.TraceId;
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(currentUserId, OrganizationModule.UsersManage), ct);

        await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var target = (await LoadTargetsAsync(currentUserId, manageScope, [id], false, token)).Single();
            await ApplyEnableAsync(actor, target, traceId, false, token);
        }, ct);
    }

    internal async Task ApplyEnableAsync(UserAuthContext actor, Target target, string traceId, bool preview, CancellationToken token)
    {
        var currentUserId = actor.UserId;
        var (user, targetRoles) = target;
        EnsureCanModifyTargetUser(actor.Roles, targetRoles);

        if (user.DepartmentId.HasValue)
        {
            var deptActive = user.Department?.IsActive == true;
            if (!deptActive)
            {
                throw ApiException.Conflict("DEPARTMENT_INACTIVE", "用户所属部门已停用，请先启用部门或调整用户部门");
            }
        }

        if (user.PositionId.HasValue)
        {
            var pos = user.Position;
            if (pos is null || !pos.IsActive)
            {
                throw ApiException.Conflict("POSITION_INACTIVE", "用户主岗位已停用，请先更换有效岗位或清空岗位后再恢复账号");
            }
            if (!user.DepartmentId.HasValue || pos.DepartmentId != user.DepartmentId.Value)
            {
                throw ApiException.Conflict("POSITION_DEPARTMENT_MISMATCH", "用户主岗位与所属部门不一致，请先调整组织归属");
            }
        }

        if (preview) return;
        user.IsActive = true;
        user.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                currentUserId,
                actor.DisplayName,
                "users.enable",
                "User",
                user.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["targetUserId"] = user.Id
                }
            )
        );
        await _dbContext.SaveChangesAsync(token);
    }

    private async Task<List<string>> ResolveTargetRoleNamesAsync(
        IReadOnlyList<string>? roleNames,
        IReadOnlyList<Guid>? roleIds,
        CancellationToken ct) =>
        await UserIdentityPolicy.ResolveTargetRoleNamesAsync(_identityRoles, roleNames, roleIds, ct);

    private async Task EnsureNotLastActiveSystemAdminAsync(Guid targetUserId, CancellationToken ct) =>
        UserIdentityPolicy.EnsureNotLastActiveAdmin(new LastActiveAdminCheck(
            targetUserId,
            (await _identityRoles.GetActiveSystemAdminIdsAsync(ct)).ToList()));

    private static void EnsureCanModifyTargetUser(IReadOnlyList<string> actorRoles, IReadOnlyList<string> targetCurrentRoles)
        => UserIdentityPolicy.EnsureCanModifyTargetUser(actorRoles, targetCurrentRoles);

    private static void EnsureIdentitySucceeded(IdentityResult result, string code, string title)
        => UserIdentityPolicy.EnsureIdentitySucceeded(result, code, title);
}
