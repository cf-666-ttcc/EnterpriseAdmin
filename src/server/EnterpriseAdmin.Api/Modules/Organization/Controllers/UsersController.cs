using System.ComponentModel.DataAnnotations;
using System.Data;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Controllers;

public sealed record CreateUserRequest(
    [Required(ErrorMessage = "用户名不能为空")] [MaxLength(64)] string UserName,
    [Required(ErrorMessage = "显示名称不能为空")] [MaxLength(100)] string DisplayName,
    [Required(ErrorMessage = "邮箱不能为空")] [EmailAddress] [MaxLength(256)] string Email,
    [Required(ErrorMessage = "初始密码不能为空")] [MinLength(8)] [MaxLength(128)] string InitialPassword,
    Guid? DepartmentId,
    IReadOnlyList<string>? Roles = null,
    IReadOnlyList<Guid>? RoleIds = null);

public sealed record UpdateUserRequest(
    [MaxLength(100)] string? DisplayName,
    [EmailAddress] [MaxLength(256)] string? Email,
    Optional<Guid?> DepartmentId);

public sealed record AssignUserRolesRequest(
    IReadOnlyList<string>? Roles = null,
    IReadOnlyList<Guid>? RoleIds = null);

[ApiController]
[Route("api/v1/users")]
[Authorize]
public sealed class UsersController : ControllerBase
{
    public const string SystemAdminRoleName = "SystemAdmin";

    private readonly AppDbContext _dbContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;

    public UsersController(
        AppDbContext dbContext,
        UserManager<ApplicationUser> userManager,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter)
    {
        _dbContext = dbContext;
        _userManager = userManager;
        _authScope = authScope;
        _auditWriter = auditWriter;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<UserSummaryDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] Guid? departmentId,
        [FromQuery] bool? isActive,
        [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        var scope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.UsersRead, ct);
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);

        var query = _authScope.ApplyUserScope(
            _dbContext.Users.AsNoTracking(),
            currentUserId,
            scope);

        if (departmentId.HasValue)
        {
            query = query.Where(u => u.DepartmentId == departmentId.Value);
        }

        if (isActive.HasValue)
        {
            query = query.Where(u => u.IsActive == isActive.Value);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            query = query.Where(u => (u.UserName != null && u.UserName.Contains(kw)) || u.DisplayName.Contains(kw));
        }

        var total = await query.CountAsync(ct);
        var users = await query
            .OrderBy(u => u.NormalizedUserName)
            .ThenBy(u => u.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(u => new
            {
                u.Id,
                UserName = u.UserName ?? string.Empty,
                u.DisplayName,
                u.Email,
                u.DepartmentId,
                DepartmentName = u.Department != null ? u.Department.Name : null,
                u.IsActive,
                u.CreatedAtUtc
            })
            .ToListAsync(ct);

        if (users.Count == 0)
        {
            return Ok(new PagedResult<UserSummaryDto>([], p, ps, total));
        }

        var userIds = users.Select(u => u.Id).ToList();
        var roleAssignments = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join r in _dbContext.Roles.AsNoTracking() on ur.RoleId equals r.Id
            where userIds.Contains(ur.UserId)
            select new { ur.UserId, RoleName = r.Name ?? string.Empty }
        ).ToListAsync(ct);

        var roleLookup = roleAssignments.ToLookup(x => x.UserId, x => x.RoleName);

        var items = users.Select(u => new UserSummaryDto(
            u.Id,
            u.UserName,
            u.DisplayName,
            u.Email,
            u.DepartmentId,
            u.DepartmentName,
            u.IsActive,
            roleLookup[u.Id].Where(r => !string.IsNullOrEmpty(r)).ToList(),
            u.CreatedAtUtc
        )).ToList();

        return Ok(new PagedResult<UserSummaryDto>(items, p, ps, total));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<UserSummaryDto>> GetById(Guid id, CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        var scope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.UsersRead, ct);

        var user = await _dbContext.Users
            .AsNoTracking()
            .Include(u => u.Department)
            .FirstOrDefaultAsync(u => u.Id == id, ct);

        if (user is null || !scope.CanAccess(currentUserId, user.Id, user.DepartmentId ?? Guid.Empty))
        {
            throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
        }

        var roles = await _userManager.GetRolesAsync(user);
        return Ok(MapUser(user, user.Department?.Name, roles));
    }

    [HttpPost]
    public async Task<ActionResult<UserSummaryDto>> Create([FromBody] CreateUserRequest request, CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(currentUserId, PermissionCatalog.UsersManage, ct);

        if (!manageScope.IsCompanyWide
            && (!request.DepartmentId.HasValue || !manageScope.AllowedDepartmentIds.Contains(request.DepartmentId.Value)))
        {
            throw ApiException.Forbidden("USER_DEPARTMENT_SCOPE_FORBIDDEN", "无权在所选部门下创建用户");
        }

        string? departmentName = null;
        if (request.DepartmentId.HasValue)
        {
            var dept = await _dbContext.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == request.DepartmentId.Value, ct)
                ?? throw ApiException.BadRequest("DEPARTMENT_NOT_FOUND", "所属部门不存在");
            if (!dept.IsActive)
            {
                throw ApiException.Conflict("DEPARTMENT_INACTIVE", "无法将用户归属到已停用的部门");
            }
            departmentName = dept.Name;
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

        var resolvedRoles = await ResolveTargetRoleNamesAsync(request.Roles, request.RoleIds, ct);
        if (resolvedRoles.Count > 0)
        {
            EnsureCanDelegateRoles(actor.Roles, resolvedRoles);
            await EnsureNonSysAdminDoesNotEscalatePermissionsAsync(actor, resolvedRoles, ct);
        }

        var utcNow = DateTime.UtcNow;
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = userName,
            DisplayName = request.DisplayName.Trim(),
            Email = email,
            EmailConfirmed = true,
            DepartmentId = request.DepartmentId,
            IsActive = true,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };

        await using var tx = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(ct)
            : null;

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

        _auditWriter.Stage(currentUserId, actor.DisplayName, "users.create", "User", user.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["userName"] = user.UserName, ["targetUserId"] = user.Id });
        await _dbContext.SaveChangesAsync(ct);

        if (tx is not null)
        {
            await tx.CommitAsync(ct);
        }

        var roles = await _userManager.GetRolesAsync(user);
        return Created($"/api/v1/users/{user.Id}", MapUser(user, departmentName, roles));
    }

    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<UserSummaryDto>> Update(Guid id, [FromBody] UpdateUserRequest request, CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(currentUserId, PermissionCatalog.UsersManage, ct);

        var user = await _dbContext.Users.Include(u => u.Department).FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null || !manageScope.CanAccess(currentUserId, user.Id, user.DepartmentId ?? Guid.Empty))
        {
            throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
        }

        var currentRoles = (await _userManager.GetRolesAsync(user)).ToList();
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
                var normalizedEmail = _userManager.NormalizeEmail(nextEmail);
                var emailTaken = await _dbContext.Users
                    .AsNoTracking()
                    .AnyAsync(u => u.Id != user.Id && u.NormalizedEmail == normalizedEmail, ct);
                if (emailTaken)
                {
                    throw ApiException.Conflict("EMAIL_ALREADY_EXISTS", "邮箱已被其他账号使用");
                }
                nextEmailToSet = nextEmail;
            }
        }

        string? departmentName = user.Department?.Name;
        if (request.DepartmentId.IsSpecified && request.DepartmentId.Value != user.DepartmentId)
        {
            var nextDeptId = request.DepartmentId.Value;
            if (nextDeptId.HasValue)
            {
                if (!manageScope.IsCompanyWide && !manageScope.AllowedDepartmentIds.Contains(nextDeptId.Value))
                {
                    throw ApiException.Forbidden("USER_DEPARTMENT_SCOPE_FORBIDDEN", "无权将用户调动至数据范围之外的部门");
                }

                var dept = await _dbContext.Departments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == nextDeptId.Value, ct)
                    ?? throw ApiException.BadRequest("DEPARTMENT_NOT_FOUND", "目标部门不存在");
                if (user.IsActive && !dept.IsActive)
                {
                    throw ApiException.Conflict("DEPARTMENT_INACTIVE", "无法将启用状态的用户调动至已停用的部门");
                }
                user.DepartmentId = dept.Id;
                departmentName = dept.Name;
            }
            else
            {
                if (!manageScope.IsCompanyWide)
                {
                    throw ApiException.Forbidden("USER_DEPARTMENT_SCOPE_FORBIDDEN", "无权清除用户所属部门");
                }

                user.DepartmentId = null;
                departmentName = null;
            }
        }

        await using var tx = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(ct)
            : null;

        if (nextEmailToSet is not null)
        {
            EnsureIdentitySucceeded(await _userManager.SetEmailAsync(user, nextEmailToSet), "USER_UPDATE_FAILED", "更新邮箱失败");
        }

        user.UpdatedAtUtc = DateTime.UtcNow;
        _auditWriter.Stage(currentUserId, actor.DisplayName, "users.update", "User", user.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["targetUserId"] = user.Id, ["departmentId"] = user.DepartmentId });
        await _dbContext.SaveChangesAsync(ct);

        if (tx is not null)
        {
            await tx.CommitAsync(ct);
        }

        return Ok(MapUser(user, departmentName, currentRoles));
    }

    [HttpPost("{id:guid}/disable")]
    public async Task<IActionResult> Disable(Guid id, CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(currentUserId, PermissionCatalog.UsersManage, ct);

        await using var tx = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)
            : null;

        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null || !manageScope.CanAccess(currentUserId, user.Id, user.DepartmentId ?? Guid.Empty))
        {
            throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
        }

        var targetRoles = (await _userManager.GetRolesAsync(user)).ToList();
        EnsureCanModifyTargetUser(actor.Roles, targetRoles);

        if (user.IsActive)
        {
            await EnsureNotLastActiveSystemAdminAsync(user.Id, ct);
            user.IsActive = false;
            user.UpdatedAtUtc = DateTime.UtcNow;
            EnsureIdentitySucceeded(await _userManager.UpdateSecurityStampAsync(user), "USER_DISABLE_FAILED", "停用账号失败");

            _auditWriter.Stage(currentUserId, actor.DisplayName, "users.disable", "User", user.Id.ToString(), "Success", HttpContext.TraceIdentifier,
                new Dictionary<string, object?> { ["targetUserId"] = user.Id });
            await _dbContext.SaveChangesAsync(ct);
        }

        if (tx is not null)
        {
            await tx.CommitAsync(ct);
        }

        return NoContent();
    }

    [HttpPost("{id:guid}/enable")]
    public async Task<IActionResult> Enable(Guid id, CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(currentUserId, PermissionCatalog.UsersManage, ct);

        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null || !manageScope.CanAccess(currentUserId, user.Id, user.DepartmentId ?? Guid.Empty))
        {
            throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
        }

        var targetRoles = (await _userManager.GetRolesAsync(user)).ToList();
        EnsureCanModifyTargetUser(actor.Roles, targetRoles);

        if (user.DepartmentId.HasValue)
        {
            var deptActive = await _dbContext.Departments
                .AsNoTracking()
                .Where(d => d.Id == user.DepartmentId.Value)
                .Select(d => d.IsActive)
                .FirstOrDefaultAsync(ct);
            if (!deptActive)
            {
                throw ApiException.Conflict("DEPARTMENT_INACTIVE", "用户所属部门已停用，请先启用部门或调整用户部门");
            }
        }

        user.IsActive = true;
        user.UpdatedAtUtc = DateTime.UtcNow;
        _auditWriter.Stage(currentUserId, actor.DisplayName, "users.enable", "User", user.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["targetUserId"] = user.Id });
        await _dbContext.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPut("{id:guid}/roles")]
    public async Task<ActionResult<UserSummaryDto>> AssignRoles(Guid id, [FromBody] AssignUserRolesRequest request, CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(currentUserId, PermissionCatalog.UsersManage, ct);

        if (id == currentUserId)
        {
            throw ApiException.Forbidden("SELF_ROLE_ASSIGNMENT_FORBIDDEN", "禁止修改当前登录账号自身的角色分配");
        }

        if (request.Roles is null && request.RoleIds is null)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "请提供角色列表（roles 或 roleIds）");
        }

        await using var tx = _dbContext.Database.IsRelational()
            ? await _dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct)
            : null;

        var user = await _dbContext.Users.Include(u => u.Department).FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null || !manageScope.CanAccess(currentUserId, user.Id, user.DepartmentId ?? Guid.Empty))
        {
            throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
        }

        var currentRoles = (await _userManager.GetRolesAsync(user)).ToList();
        var targetRoles = await ResolveTargetRoleNamesAsync(request.Roles, request.RoleIds, ct);

        EnsureCanModifyTargetUser(actor.Roles, currentRoles);
        EnsureCanDelegateRoles(actor.Roles, targetRoles);
        await EnsureNonSysAdminDoesNotEscalatePermissionsAsync(actor, targetRoles, ct);

        var removingSysAdmin = currentRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase)
            && !targetRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase);

        if (removingSysAdmin)
        {
            await EnsureNotLastActiveSystemAdminAsync(user.Id, ct);
        }

        var toRemove = currentRoles.Except(targetRoles, StringComparer.OrdinalIgnoreCase).ToList();
        var toAdd = targetRoles.Except(currentRoles, StringComparer.OrdinalIgnoreCase).ToList();

        if (toRemove.Count > 0)
        {
            EnsureIdentitySucceeded(await _userManager.RemoveFromRolesAsync(user, toRemove), "USER_ROLE_REMOVE_FAILED", "移除旧角色失败");
        }

        if (toAdd.Count > 0)
        {
            EnsureIdentitySucceeded(await _userManager.AddToRolesAsync(user, toAdd), "USER_ROLE_ASSIGN_FAILED", "分配新角色失败");
        }

        EnsureIdentitySucceeded(await _userManager.UpdateSecurityStampAsync(user), "USER_STAMP_UPDATE_FAILED", "刷新账号安全令牌失败");
        _auditWriter.Stage(currentUserId, actor.DisplayName, "users.assign_roles", "User", user.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["targetUserId"] = user.Id, ["roleName"] = string.Join(",", targetRoles) });
        await _dbContext.SaveChangesAsync(ct);

        if (tx is not null)
        {
            await tx.CommitAsync(ct);
        }

        var updatedRoles = await _userManager.GetRolesAsync(user);
        return Ok(MapUser(user, user.Department?.Name, updatedRoles));
    }

    private async Task<List<string>> ResolveTargetRoleNamesAsync(
        IReadOnlyList<string>? roleNames,
        IReadOnlyList<Guid>? roleIds,
        CancellationToken ct)
    {
        var resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (roleIds is { Count: > 0 })
        {
            var distinctIds = roleIds.Distinct().ToList();
            var matched = await _dbContext.Roles
                .AsNoTracking()
                .Where(r => distinctIds.Contains(r.Id))
                .Select(r => new { r.Id, Name = r.Name ?? string.Empty })
                .ToListAsync(ct);

            if (matched.Count != distinctIds.Count)
            {
                throw ApiException.BadRequest("ROLE_NOT_FOUND", "包含不存在的角色 ID");
            }

            foreach (var r in matched)
            {
                if (!string.IsNullOrWhiteSpace(r.Name))
                {
                    resolved.Add(r.Name);
                }
            }
        }

        if (roleNames is { Count: > 0 })
        {
            var normalizedLookup = roleNames
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n.Trim().ToUpperInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToList();

            var existing = await _dbContext.Roles
                .AsNoTracking()
                .Where(r => r.NormalizedName != null && normalizedLookup.Contains(r.NormalizedName))
                .Select(r => r.Name!)
                .ToListAsync(ct);

            if (existing.Count != normalizedLookup.Count)
            {
                throw ApiException.BadRequest("ROLE_NOT_FOUND", "包含不存在的角色名称");
            }

            foreach (var name in existing)
            {
                resolved.Add(name);
            }
        }

        return resolved.ToList();
    }

    private async Task EnsureNonSysAdminDoesNotEscalatePermissionsAsync(
        UserAuthContext actor,
        IReadOnlyList<string> targetRoleNames,
        CancellationToken ct)
    {
        if (actor.Roles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase)
            || targetRoleNames.Count == 0)
        {
            return;
        }

        var normalizedNames = targetRoleNames.Select(n => n.ToUpperInvariant()).ToList();
        var targetPermCodes = await (
            from r in _dbContext.Roles.AsNoTracking()
            join g in _dbContext.RolePermissionGrants.AsNoTracking() on r.Id equals g.RoleId
            where r.NormalizedName != null && normalizedNames.Contains(r.NormalizedName)
            select g.PermissionCode
        ).Distinct().ToListAsync(ct);

        var actorPermSet = actor.PermissionCodes.ToHashSet(StringComparer.Ordinal);
        if (targetPermCodes.Any(code => !actorPermSet.Contains(code)))
        {
            throw ApiException.Forbidden("ROLE_DELEGATION_FORBIDDEN", "无权授予包含超出自身权限范围的角色");
        }
    }

    private async Task EnsureNotLastActiveSystemAdminAsync(Guid targetUserId, CancellationToken ct)
    {
        var normalizedSysAdmin = SystemAdminRoleName.ToUpperInvariant();
        var sysAdminRoleId = await _dbContext.Roles
            .AsNoTracking()
            .Where(r => r.NormalizedName == normalizedSysAdmin || r.Name == SystemAdminRoleName)
            .Select(r => r.Id)
            .FirstOrDefaultAsync(ct);

        if (sysAdminRoleId == Guid.Empty)
        {
            return;
        }

        var activeAdminIds = await (
            from ur in _dbContext.UserRoles.AsNoTracking()
            join u in _dbContext.Users.AsNoTracking() on ur.UserId equals u.Id
            where ur.RoleId == sysAdminRoleId && u.IsActive
            select u.Id
        ).ToListAsync(ct);

        EnsureNotLastActiveAdmin(targetUserId, activeAdminIds);
    }

    private static void EnsureCanModifyTargetUser(IReadOnlyList<string> actorRoles, IReadOnlyList<string> targetCurrentRoles)
    {
        var isSysAdmin = actorRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase);
        if (!isSysAdmin && targetCurrentRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase))
        {
            throw ApiException.Forbidden("SYSTEM_ADMIN_PROTECTED", "仅系统管理员可修改系统管理员账号");
        }
    }

    private static void EnsureIdentitySucceeded(IdentityResult result, string code, string title)
    {
        if (!result.Succeeded)
        {
            throw ApiException.Conflict(code, title, string.Join("；", result.Errors.Select(e => e.Description)));
        }
    }

    private static UserSummaryDto MapUser(ApplicationUser user, string? departmentName, IEnumerable<string> roles) => new(
        user.Id,
        user.UserName ?? string.Empty,
        user.DisplayName,
        user.Email,
        user.DepartmentId,
        departmentName,
        user.IsActive,
        roles.ToList(),
        user.CreatedAtUtc);

    public static void EnsureNotLastActiveAdmin(Guid targetUserId, IReadOnlyCollection<Guid> activeAdminIds)
    {
        if (activeAdminIds.Contains(targetUserId) && activeAdminIds.Count <= 1)
        {
            throw ApiException.Conflict("LAST_SYSTEM_ADMIN_PROTECTED", "系统必须至少保留一名启用状态的系统管理员");
        }
    }

    public static void EnsureCanDelegateRoles(IReadOnlyList<string> actorRoles, IReadOnlyList<string> targetRoles)
    {
        var isSysAdmin = actorRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase);
        if (!isSysAdmin && targetRoles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase))
        {
            throw ApiException.Forbidden("ROLE_DELEGATION_FORBIDDEN", "仅系统管理员可授予系统管理员角色");
        }
    }
}
