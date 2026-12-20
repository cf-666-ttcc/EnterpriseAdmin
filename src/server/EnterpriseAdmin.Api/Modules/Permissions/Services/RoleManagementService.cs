using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Application;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Permissions.Services;

public sealed record DeleteRoleCommand(Guid ActorUserId, Guid RoleId, string RowVersion, string TraceId);

public sealed record CloneRoleCommand(Guid ActorUserId, Guid SourceRoleId, CloneRoleRequest Request, string TraceId);

public sealed record ListRoleMembersQuery(Guid ActorUserId, Guid RoleId, RoleMembersFilters Filters);

public sealed record AddRoleMembersCommand(Guid ActorUserId, Guid RoleId, AddRoleMembersRequest Request, string TraceId);

public sealed record RemoveRoleMemberCommand(Guid ActorUserId, Guid RoleId, Guid TargetUserId, string TraceId);

public sealed class RoleManagementService
{
    private const string SystemAdminRoleName = "SystemAdmin";

    private readonly AppDbContext _dbContext;
    private readonly RoleManager<ApplicationRole> _roleManager;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly TimeProvider _timeProvider;

    public RoleManagementService(
        AppDbContext dbContext,
        RoleManager<ApplicationRole> roleManager,
        UserManager<ApplicationUser> userManager,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _roleManager = roleManager;
        _userManager = userManager;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task DeleteRoleAsync(DeleteRoleCommand command, CancellationToken ct)
    {
        var actorUserId = command.ActorUserId;
        var roleId = command.RoleId;
        var rowVersion = command.RowVersion;
        var traceId = command.TraceId;
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(actorUserId, PermissionsModule.RolesManage), ct);

        await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var role = await _dbContext.Roles
                .AsSplitQuery()
                .Include(r => r.PermissionGrants)
                .Include(r => r.RoleMenus)
                .FirstOrDefaultAsync(r => r.Id == roleId, token)
                ?? throw ApiException.NotFound("ROLE_NOT_FOUND", "角色不存在");

            if (role.IsSystemProtected)
            {
                throw ApiException.Forbidden("SYSTEM_ROLE_PROTECTED", "受保护的系统角色不可删除");
            }

            if (!string.IsNullOrWhiteSpace(role.Name)
                && actor.Roles.Contains(role.Name, StringComparer.OrdinalIgnoreCase))
            {
                throw ApiException.Forbidden("SELF_ROLE_MODIFICATION_FORBIDDEN", "禁止删除当前登录账号自身持有的角色");
            }

            if (!Guid.TryParse(rowVersion, out var expectedVersion) || expectedVersion != role.RowVersion)
            {
                throw ApiException.Conflict("ROLE_VERSION_CONFLICT", "角色信息已变更，请刷新后重试");
            }

            var memberCount = await _dbContext.UserRoles.CountAsync(ur => ur.RoleId == role.Id, token);
            if (memberCount > 0)
            {
                throw ApiException.Conflict(
                    "ROLE_IN_USE",
                    $"当前仍有 {memberCount} 名用户绑定该角色，请先移除成员后再删除");
            }

            if (role.PermissionGrants.Count > 0)
            {
                _dbContext.RolePermissionGrants.RemoveRange(role.PermissionGrants);
            }
            if (role.RoleMenus.Count > 0)
            {
                _dbContext.RoleMenus.RemoveRange(role.RoleMenus);
            }

            var roleName = role.Name ?? string.Empty;
            var deleteResult = await _roleManager.DeleteAsync(role);
            if (!deleteResult.Succeeded)
            {
                throw ApiException.Conflict("ROLE_DELETE_FAILED", "删除角色失败",
                    string.Join("；", deleteResult.Errors.Select(e => e.Description)));
            }

            _auditWriter.Stage(new AuditEventCommand(
                actorUserId,
                actor.DisplayName,
                "roles.delete",
                "Role",
                role.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?> { ["roleName"] = roleName }));
            await _dbContext.SaveChangesAsync(token);
        }, ct);
    }

    public async Task<RoleSummaryDto> CloneRoleAsync(CloneRoleCommand command, CancellationToken ct)
    {
        var actorUserId = command.ActorUserId;
        var sourceRoleId = command.SourceRoleId;
        var request = command.Request;
        var traceId = command.TraceId;
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(actorUserId, PermissionsModule.RolesManage), ct);
        var newName = request.Name.Trim();

        return await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var source = await _dbContext.Roles
                .AsNoTracking()
                .AsSplitQuery()
                .Include(r => r.PermissionGrants)
                .Include(r => r.RoleMenus)
                .FirstOrDefaultAsync(r => r.Id == sourceRoleId, token)
                ?? throw ApiException.NotFound("ROLE_NOT_FOUND", "源角色不存在");

            if (await _roleManager.FindByNameAsync(newName) is not null)
            {
                throw ApiException.Conflict("ROLE_ALREADY_EXISTS", "角色名称已存在");
            }

            var isSysAdmin = actor.Roles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase);
            if (!isSysAdmin)
            {
                EnsureCloneWithinActorScope(actor, source);
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var cloned = new ApplicationRole
            {
                Id = Guid.CreateVersion7(),
                Name = newName,
                Description = string.IsNullOrWhiteSpace(request.Description) ? source.Description : request.Description.Trim(),
                IsSystemProtected = false,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };

            var createResult = await _roleManager.CreateAsync(cloned);
            if (!createResult.Succeeded)
            {
                throw ApiException.BadRequest("ROLE_CREATE_FAILED", "克隆角色失败");
            }

            var activeGrants = source.PermissionGrants
                .Where(g => PermissionCatalog.AllCodes.Contains(g.PermissionCode))
                .ToList();
            foreach (var g in activeGrants)
            {
                var copy = new RolePermissionGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = cloned.Id,
                    PermissionCode = g.PermissionCode,
                    ScopeType = g.ScopeType,
                    IncludeSubDepartments = g.IncludeSubDepartments,
                    SpecificDepartmentIdsJson = g.SpecificDepartmentIdsJson
                };
                _dbContext.RolePermissionGrants.Add(copy);
            }

            var menuCount = 0;
            if (request.IncludeMenus)
            {
                foreach (var menuId in source.RoleMenus.Select(rm => rm.MenuItemId).Distinct())
                {
                    var copyMenu = new RoleMenu
                    {
                        Id = Guid.CreateVersion7(),
                        RoleId = cloned.Id,
                        MenuItemId = menuId
                    };
                    _dbContext.RoleMenus.Add(copyMenu);
                    menuCount++;
                }
            }

            _auditWriter.Stage(new AuditEventCommand(
                actorUserId,
                actor.DisplayName,
                "roles.clone",
                "Role",
                cloned.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["sourceRoleId"] = source.Id,
                    ["sourceRoleName"] = source.Name,
                    ["roleName"] = cloned.Name,
                    ["grantCount"] = activeGrants.Count,
                    ["menuCount"] = menuCount
                }));
            await _dbContext.SaveChangesAsync(token);

            return RoleSummaryMapper.Map(cloned, memberCount: 0);
        }, ct);
    }

    public async Task<RoleMembersPagedDto> ListMembersAsync(ListRoleMembersQuery filters, CancellationToken ct)
    {
        var actorUserId = filters.ActorUserId;
        var roleId = filters.RoleId;
        var page = filters.Filters.Page;
        var pageSize = filters.Filters.PageSize;
        var keyword = filters.Filters.Keyword;
        var departmentId = filters.Filters.DepartmentId;
        var isActive = filters.Filters.IsActive;
        await _authScope.RequirePermissionAndScopeAsync(
            new PermissionScopeQuery(actorUserId, PermissionsModule.RolesRead), ct);
        var usersScope = await _authScope.RequirePermissionAndScopeAsync(
            new PermissionScopeQuery(actorUserId, OrganizationModule.UsersRead), ct);

        var exists = await _dbContext.Roles.AsNoTracking().AnyAsync(r => r.Id == roleId, ct);
        if (!exists)
        {
            throw ApiException.NotFound("ROLE_NOT_FOUND", "角色不存在");
        }

        var totalAllMembers = await _dbContext.UserRoles.AsNoTracking().CountAsync(ur => ur.RoleId == roleId, ct);
        var scopedUsers = _authScope.ApplyUserScope(
            _dbContext.Users.AsNoTracking(), actorUserId, usersScope, user => user.Id, user => user.DepartmentId);

        var query =
            from ur in _dbContext.UserRoles.AsNoTracking()
            join u in scopedUsers on ur.UserId equals u.Id
            where ur.RoleId == roleId
            select new
            {
                u.Id,
                UserName = u.UserName ?? string.Empty,
                u.DisplayName,
                u.Email,
                u.DepartmentId,
                DepartmentName = u.Department != null ? u.Department.Name : null,
                u.PositionId,
                PositionName = u.Position != null ? u.Position.Name : null,
                u.IsActive
            };

        if (departmentId.HasValue)
        {
            query = query.Where(x => x.DepartmentId == departmentId.Value);
        }

        if (isActive.HasValue)
        {
            query = query.Where(x => x.IsActive == isActive.Value);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var raw = keyword.Trim();
            if (_dbContext.Database.IsRelational())
            {
                var pattern = SearchPattern.ContainsLiteral(raw);
                query = query.Where(x => EF.Functions.ILike(x.UserName, pattern, "!")
                    || EF.Functions.ILike(x.DisplayName, pattern, "!"));
            }
            else
            {
                query = query.Where(x => x.UserName.Contains(raw, StringComparison.OrdinalIgnoreCase)
                    || x.DisplayName.Contains(raw, StringComparison.OrdinalIgnoreCase));
            }
        }

        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var totalInScope = await query.CountAsync(ct);
        var items = await query
            .OrderBy(x => x.UserName)
            .ThenBy(x => x.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(x => new RoleMemberDto(
                x.Id,
                x.UserName,
                x.DisplayName,
                x.Email,
                x.DepartmentId,
                x.DepartmentName,
                x.PositionId,
                x.PositionName,
                x.IsActive))
            .ToListAsync(ct);

        return new RoleMembersPagedDto(items, p, ps, totalInScope, totalAllMembers);
    }

    public async Task<AddRoleMembersResultDto> AddMembersAsync(AddRoleMembersCommand command, CancellationToken ct)
    {
        var actorUserId = command.ActorUserId;
        var roleId = command.RoleId;
        var request = command.Request;
        var traceId = command.TraceId;
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(actorUserId, PermissionsModule.RolesManage), ct);
        var manageScope = await _authScope.RequirePermissionAndScopeAsync(
            new PermissionScopeQuery(actorUserId, OrganizationModule.UsersManage), ct);

        var distinctIds = request.UserIds.Distinct().ToList();
        if (distinctIds.Count is 0 or > 100)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "每次仅可添加 1 至 100 名成员");
        }

        if (distinctIds.Contains(actorUserId))
        {
            throw ApiException.Forbidden("SELF_ROLE_ASSIGNMENT_FORBIDDEN", "禁止修改当前登录账号自身的角色分配");
        }

        return await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var role = await _dbContext.Roles
                .AsNoTracking()
                .Include(r => r.PermissionGrants)
                .FirstOrDefaultAsync(r => r.Id == roleId, token)
                ?? throw ApiException.NotFound("ROLE_NOT_FOUND", "角色不存在");

            var roleName = role.Name ?? string.Empty;
            await _authScope.EnsureCanDelegateRolesAsync(actor, [roleName], token);
            EnsureCanDelegateRolePermissions(actor, role);

            var scopedUsers = await _authScope.ApplyUserScope(
                    _dbContext.Users, actorUserId, manageScope, user => user.Id, user => user.DepartmentId)
                .Where(u => distinctIds.Contains(u.Id))
                .ToListAsync(token);

            if (scopedUsers.Count != distinctIds.Count)
            {
                throw ApiException.NotFound("USER_NOT_FOUND", "包含不存在或超出数据范围的用户");
            }

            var isActorSysAdmin = actor.Roles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase);
            var existingLinks = await _dbContext.UserRoles
                .Where(ur => ur.RoleId == role.Id && distinctIds.Contains(ur.UserId))
                .Select(ur => ur.UserId)
                .ToListAsync(token);
            var alreadyMemberSet = existingLinks.ToHashSet();

            var addedCount = 0;
            var skippedCount = 0;

            foreach (var user in scopedUsers)
            {
                var currentRoles = (await _userManager.GetRolesAsync(user)).ToList();
                if (!isActorSysAdmin && currentRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase))
                {
                    throw ApiException.Forbidden("SYSTEM_ADMIN_PROTECTED", "仅系统管理员可修改系统管理员账号");
                }

                if (alreadyMemberSet.Contains(user.Id))
                {
                    skippedCount++;
                    continue;
                }

                var addResult = await _userManager.AddToRoleAsync(user, roleName);
                if (!addResult.Succeeded)
                {
                    throw ApiException.Conflict("USER_ROLE_ASSIGN_FAILED", "添加角色成员失败",
                        string.Join("；", addResult.Errors.Select(e => e.Description)));
                }

                var stampResult = await _userManager.UpdateSecurityStampAsync(user);
                if (!stampResult.Succeeded)
                {
                    throw ApiException.Conflict("USER_STAMP_UPDATE_FAILED", "刷新账号安全令牌失败");
                }

                addedCount++;
            }

            _auditWriter.Stage(new AuditEventCommand(
                actorUserId,
                actor.DisplayName,
                "roles.add_members",
                "Role",
                role.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["roleName"] = roleName,
                    ["addedCount"] = addedCount,
                    ["skippedCount"] = skippedCount
                }));
            await _dbContext.SaveChangesAsync(token);

            return new AddRoleMembersResultDto(addedCount, skippedCount);
        }, ct);
    }

    public async Task RemoveMemberAsync(RemoveRoleMemberCommand command, CancellationToken ct)
    {
        var actorUserId = command.ActorUserId;
        var roleId = command.RoleId;
        var targetUserId = command.TargetUserId;
        var traceId = command.TraceId;
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(actorUserId, PermissionsModule.RolesManage), ct);
        var manageScope = await _authScope.RequirePermissionAndScopeAsync(
            new PermissionScopeQuery(actorUserId, OrganizationModule.UsersManage), ct);

        if (targetUserId == actorUserId)
        {
            throw ApiException.Forbidden("SELF_ROLE_ASSIGNMENT_FORBIDDEN", "禁止修改当前登录账号自身的角色分配");
        }

        await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var role = await _dbContext.Roles
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == roleId, token)
                ?? throw ApiException.NotFound("ROLE_NOT_FOUND", "角色不存在");

            var roleName = role.Name ?? string.Empty;
            var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == targetUserId, token);
            if (user is null || !manageScope.CanAccess(actorUserId, user.Id, user.DepartmentId ?? Guid.Empty))
            {
                throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
            }

            var targetRoles = (await _userManager.GetRolesAsync(user)).ToList();
            var isActorSysAdmin = actor.Roles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase);
            if (!isActorSysAdmin && targetRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase))
            {
                throw ApiException.Forbidden("SYSTEM_ADMIN_PROTECTED", "仅系统管理员可修改系统管理员账号");
            }

            var removingSysAdmin = AuthorizationScopeService.IsSystemAdminRole(role.Name, role.NormalizedName);
            if (removingSysAdmin)
            {
                var normalized = SystemAdminRoleName.ToUpperInvariant();
                var activeSysAdminIds = await (
                    from ur in _dbContext.UserRoles
                    join u in _dbContext.Users on ur.UserId equals u.Id
                    join r in _dbContext.Roles on ur.RoleId equals r.Id
                    where u.IsActive && (r.NormalizedName == normalized || r.Name == SystemAdminRoleName)
                    select u.Id
                ).ToListAsync(token);
                if (activeSysAdminIds.Contains(targetUserId) && activeSysAdminIds.Count <= 1)
                {
                    throw ApiException.Conflict("LAST_SYSADMIN_PROTECTED", "系统必须至少保留一名启用状态的系统管理员");
                }
            }

            if (targetRoles.Contains(roleName, StringComparer.OrdinalIgnoreCase))
            {
                var removeResult = await _userManager.RemoveFromRoleAsync(user, roleName);
                if (!removeResult.Succeeded)
                {
                    throw ApiException.Conflict("USER_ROLE_REMOVE_FAILED", "移除角色成员失败",
                        string.Join("；", removeResult.Errors.Select(e => e.Description)));
                }

                var stampResult = await _userManager.UpdateSecurityStampAsync(user);
                if (!stampResult.Succeeded)
                {
                    throw ApiException.Conflict("USER_STAMP_UPDATE_FAILED", "刷新账号安全令牌失败");
                }
            }

            _auditWriter.Stage(new AuditEventCommand(
                actorUserId,
                actor.DisplayName,
                "roles.remove_member",
                "Role",
                role.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["roleName"] = roleName,
                    ["targetUserId"] = targetUserId
                }));
            await _dbContext.SaveChangesAsync(token);
        }, ct);
    }

    private static void EnsureCanDelegateRolePermissions(UserAuthContext actor, ApplicationRole role)
    {
        if (actor.Roles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        var actorPermSet = actor.PermissionCodes.ToHashSet(StringComparer.Ordinal);
        if (role.PermissionGrants.Any(g => PermissionCatalog.AllCodes.Contains(g.PermissionCode) && !actorPermSet.Contains(g.PermissionCode)))
        {
            throw ApiException.Forbidden("ROLE_DELEGATION_FORBIDDEN", "无权授予包含超出自身权限范围的角色");
        }
    }

    private static void EnsureCloneWithinActorScope(UserAuthContext actor, ApplicationRole source)
    {
        if (AuthorizationScopeService.IsSystemAdminRole(source.Name, source.NormalizedName))
        {
            throw ApiException.Forbidden("ROLE_CLONE_ESCALATION_FORBIDDEN", "非系统管理员不可克隆系统管理员角色");
        }

        var children = ScopeEvaluator.BuildChildrenLookup(actor.AllDepartments);
        foreach (var grant in source.PermissionGrants.Where(g => PermissionCatalog.AllCodes.Contains(g.PermissionCode)))
        {
            var actorScope = ScopeEvaluator.EvaluateForOperation(
                grant.PermissionCode,
                actor.DepartmentId,
                actor.Grants,
                actor.AllDepartments,
                children);

            if (!actorScope.HasPermission)
            {
                throw ApiException.Forbidden("ROLE_CLONE_ESCALATION_FORBIDDEN", $"无法克隆包含自身未持有权限（{grant.PermissionCode}）的角色");
            }

            if (actorScope.IsCompanyWide)
            {
                continue;
            }

            var sourceRule = new GrantRule(
                grant.PermissionCode,
                grant.ScopeType,
                grant.IncludeSubDepartments,
                ScopeEvaluator.ParseSpecificDepartmentIds(grant.SpecificDepartmentIdsJson));
            var sourceScope = ScopeEvaluator.EvaluateForOperation(
                grant.PermissionCode,
                actor.DepartmentId,
                [sourceRule],
                actor.AllDepartments,
                children);

            if (!actorScope.Covers(sourceScope.ToSnapshot(), actor.DepartmentId))
            {
                throw ApiException.Forbidden("ROLE_CLONE_ESCALATION_FORBIDDEN", $"无法克隆权限数据范围超出自身范围的角色（{grant.PermissionCode}）");
            }
        }
    }
}
