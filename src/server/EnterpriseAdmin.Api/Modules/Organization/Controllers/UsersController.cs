using System.ComponentModel.DataAnnotations;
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
    [Required(ErrorMessage = "邮箱不能为空")] [EmailAddress] string Email,
    [Required(ErrorMessage = "初始密码不能为空")] [MinLength(8)] string InitialPassword,
    Guid? DepartmentId,
    IReadOnlyList<string>? Roles = null);

public sealed record UpdateUserRequest(
    [MaxLength(100)] string? DisplayName,
    [EmailAddress] string? Email,
    Guid? DepartmentId);

public sealed record AssignUserRolesRequest(
    [Required] IReadOnlyList<string> Roles);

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
        [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        var scope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.UsersRead, ct);
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);

        var query = _dbContext.Users
            .AsNoTracking()
            .Include(u => u.Department)
            .AsQueryable();

        if (!scope.IsCompanyWide)
        {
            var deptIds = scope.AllowedDepartmentIds.ToList();
            query = deptIds.Count > 0
                ? query.Where(u => (u.DepartmentId.HasValue && deptIds.Contains(u.DepartmentId.Value)) || (scope.IncludeSelf && u.Id == currentUserId))
                : scope.IncludeSelf
                    ? query.Where(u => u.Id == currentUserId)
                    : query.Where(_ => false);
        }

        if (departmentId.HasValue)
        {
            query = query.Where(u => u.DepartmentId == departmentId.Value);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim();
            query = query.Where(u => (u.UserName != null && u.UserName.Contains(kw)) || u.DisplayName.Contains(kw));
        }

        var total = await query.CountAsync(ct);
        var users = await query
            .OrderBy(u => u.UserName)
            .ThenBy(u => u.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .ToListAsync(ct);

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
            u.UserName ?? string.Empty,
            u.DisplayName,
            u.Email,
            u.DepartmentId,
            u.Department?.Name,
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
        return Ok(new UserSummaryDto(
            user.Id,
            user.UserName ?? string.Empty,
            user.DisplayName,
            user.Email,
            user.DepartmentId,
            user.Department?.Name,
            user.IsActive,
            roles.ToList(),
            user.CreatedAtUtc));
    }

    [HttpPost]
    public async Task<ActionResult<UserSummaryDto>> Create([FromBody] CreateUserRequest request, CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.UsersManage, ct);
        var actor = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);

        var userName = request.UserName.Trim();
        if (await _userManager.FindByNameAsync(userName) is not null)
        {
            throw ApiException.Conflict("USER_ALREADY_EXISTS", "用户名已存在");
        }

        var utcNow = DateTime.UtcNow;
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = userName,
            DisplayName = request.DisplayName.Trim(),
            Email = request.Email.Trim(),
            EmailConfirmed = true,
            DepartmentId = request.DepartmentId,
            IsActive = true,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };

        var createResult = await _userManager.CreateAsync(user, request.InitialPassword);
        if (!createResult.Succeeded)
        {
            throw ApiException.BadRequest("USER_CREATE_FAILED", "创建用户失败", new Dictionary<string, string[]>
            {
                ["user"] = createResult.Errors.Select(e => e.Description).ToArray()
            });
        }

        if (request.Roles is { Count: > 0 })
        {
            EnsureCanDelegateRoles(actor.Roles, request.Roles);
            await _userManager.AddToRolesAsync(user, request.Roles);
        }

        _auditWriter.Stage(currentUserId, actor.DisplayName, "users.create", "User", user.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["userName"] = user.UserName, ["targetUserId"] = user.Id });
        await _dbContext.SaveChangesAsync(ct);

        var roles = await _userManager.GetRolesAsync(user);
        return Created($"/api/v1/users/{user.Id}", new UserSummaryDto(
            user.Id, user.UserName, user.DisplayName, user.Email, user.DepartmentId, null, user.IsActive, roles.ToList(), user.CreatedAtUtc));
    }

    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<UserSummaryDto>> Update(Guid id, [FromBody] UpdateUserRequest request, CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.UsersManage, ct);
        var actor = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);

        var user = await _dbContext.Users.Include(u => u.Department).FirstOrDefaultAsync(u => u.Id == id, ct)
            ?? throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在");

        if (!string.IsNullOrWhiteSpace(request.DisplayName))
        {
            user.DisplayName = request.DisplayName.Trim();
        }

        if (!string.IsNullOrWhiteSpace(request.Email))
        {
            user.Email = request.Email.Trim();
            user.NormalizedEmail = _userManager.NormalizeEmail(user.Email);
        }

        if (request.DepartmentId.HasValue)
        {
            user.DepartmentId = request.DepartmentId.Value;
        }

        user.UpdatedAtUtc = DateTime.UtcNow;
        _auditWriter.Stage(currentUserId, actor.DisplayName, "users.update", "User", user.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["targetUserId"] = user.Id, ["departmentId"] = user.DepartmentId });
        await _dbContext.SaveChangesAsync(ct);

        var roles = await _userManager.GetRolesAsync(user);
        return Ok(new UserSummaryDto(user.Id, user.UserName ?? string.Empty, user.DisplayName, user.Email, user.DepartmentId, user.Department?.Name, user.IsActive, roles.ToList(), user.CreatedAtUtc));
    }

    [HttpPost("{id:guid}/disable")]
    public async Task<IActionResult> Disable(Guid id, CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.UsersManage, ct);
        var actor = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);

        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == id, ct)
            ?? throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在");

        if (user.IsActive)
        {
            await EnsureNotLastActiveSystemAdminAsync(user.Id, ct);
            user.IsActive = false;
            user.UpdatedAtUtc = DateTime.UtcNow;
            await _userManager.UpdateSecurityStampAsync(user);

            _auditWriter.Stage(currentUserId, actor.DisplayName, "users.disable", "User", user.Id.ToString(), "Success", HttpContext.TraceIdentifier,
                new Dictionary<string, object?> { ["targetUserId"] = user.Id });
            await _dbContext.SaveChangesAsync(ct);
        }

        return NoContent();
    }

    [HttpPost("{id:guid}/enable")]
    public async Task<IActionResult> Enable(Guid id, CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.UsersManage, ct);
        var actor = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);

        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == id, ct)
            ?? throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在");

        user.IsActive = true;
        user.UpdatedAtUtc = DateTime.UtcNow;
        _auditWriter.Stage(currentUserId, actor.DisplayName, "users.enable", "User", user.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["targetUserId"] = user.Id });
        await _dbContext.SaveChangesAsync(ct);
        return NoContent();
    }

    [HttpPut("{id:guid}/roles")]
    public async Task<IActionResult> AssignRoles(Guid id, [FromBody] AssignUserRolesRequest request, CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(currentUserId, PermissionCatalog.UsersManage, ct);
        var actor = await _authScope.GetCurrentUserContextAsync(currentUserId, ct);

        var user = await _dbContext.Users.FirstOrDefaultAsync(u => u.Id == id, ct)
            ?? throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在");

        var currentRoles = (await _userManager.GetRolesAsync(user)).ToList();
        var targetRoles = request.Roles.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        EnsureCanDelegateRoles(actor.Roles, targetRoles);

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
            await _userManager.RemoveFromRolesAsync(user, toRemove);
        }

        if (toAdd.Count > 0)
        {
            await _userManager.AddToRolesAsync(user, toAdd);
        }

        await _userManager.UpdateSecurityStampAsync(user);
        _auditWriter.Stage(currentUserId, actor.DisplayName, "users.assign_roles", "User", user.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["targetUserId"] = user.Id, ["roleName"] = string.Join(",", targetRoles) });
        await _dbContext.SaveChangesAsync(ct);
        return NoContent();
    }

    private async Task EnsureNotLastActiveSystemAdminAsync(Guid targetUserId, CancellationToken ct)
    {
        var sysAdminRoleId = await _dbContext.Roles
            .AsNoTracking()
            .Where(r => r.Name == SystemAdminRoleName)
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
