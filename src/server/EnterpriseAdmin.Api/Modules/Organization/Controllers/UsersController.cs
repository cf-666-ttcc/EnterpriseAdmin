using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Controllers;

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}/users")]
[Authorize]
[ModuleOwner("organization")]
public sealed class UsersController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly IAuthorizationScopeService _authScope;
    private readonly UserWriteService _writes;
    private readonly TimeProvider _timeProvider;

    public UsersController(
        AppDbContext dbContext,
        UserManager<ApplicationUser> userManager,
        IAuthorizationScopeService authScope,
        UserWriteService writes,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _userManager = userManager;
        _authScope = authScope;
        _writes = writes;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    [HttpGet]
    [RequirePermission(OrganizationModule.UsersRead)]
    public async Task<ActionResult<PagedResult<UserSummaryDto>>> List(
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] Guid? departmentId,
        [FromQuery] Guid? positionId,
        [FromQuery] bool? isActive,
        [FromQuery] bool? isLockedOut,
        [FromQuery] string? keyword,
        CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        var scope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, OrganizationModule.UsersRead, ct);
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var utcNowOffset = _timeProvider.GetUtcNow();

        var query = _authScope.ApplyUserScope(
            _dbContext.Users.AsNoTracking(),
            currentUserId,
            scope);

        if (departmentId.HasValue)
        {
            query = query.Where(u => u.DepartmentId == departmentId.Value);
        }

        if (positionId.HasValue)
        {
            query = query.Where(u => u.PositionId == positionId.Value);
        }

        if (isActive.HasValue)
        {
            query = query.Where(u => u.IsActive == isActive.Value);
        }

        if (isLockedOut.HasValue)
        {
            query = isLockedOut.Value
                ? query.Where(u => u.LockoutEnd != null && u.LockoutEnd > utcNowOffset)
                : query.Where(u => u.LockoutEnd == null || u.LockoutEnd <= utcNowOffset);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = SearchPattern.ContainsLiteral(keyword.Trim());
            query = query.Where(u => (u.UserName != null && EF.Functions.ILike(u.UserName, kw, "!")) || EF.Functions.ILike(u.DisplayName, kw, "!"));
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
                u.PositionId,
                PositionName = u.Position != null ? u.Position.Name : null,
                u.IsActive,
                u.CreatedAtUtc,
                u.LockoutEnd,
                u.MustChangePassword,
                u.PasswordChangedAtUtc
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

        var items = users.Select(u =>
        {
            var locked = u.LockoutEnd.HasValue && u.LockoutEnd.Value > utcNowOffset;
            return new UserSummaryDto(
                u.Id,
                u.UserName,
                u.DisplayName,
                u.Email,
                u.DepartmentId,
                u.DepartmentName,
                u.IsActive,
                roleLookup[u.Id].Where(r => !string.IsNullOrEmpty(r)).ToList(),
                u.CreatedAtUtc,
                u.PositionId,
                u.PositionName,
                locked,
                locked ? u.LockoutEnd!.Value.UtcDateTime : null,
                u.MustChangePassword,
                u.PasswordChangedAtUtc
            );
        }).ToList();

        return Ok(new PagedResult<UserSummaryDto>(items, p, ps, total));
    }

    [HttpGet("{id:guid}")]
    [RequirePermission(OrganizationModule.UsersRead)]
    public async Task<ActionResult<UserSummaryDto>> GetById(Guid id, CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        var scope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, OrganizationModule.UsersRead, ct);

        var user = await _dbContext.Users
            .AsNoTracking()
            .Include(u => u.Department)
            .Include(u => u.Position)
            .FirstOrDefaultAsync(u => u.Id == id, ct);

        if (user is null || !scope.CanAccess(currentUserId, user.Id, user.DepartmentId ?? Guid.Empty))
        {
            throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
        }

        var roles = await _userManager.GetRolesAsync(user);
        return Ok(UserWriteService.MapUser(user, user.Department?.Name, user.Position?.Name, roles, _timeProvider.GetUtcNow()));
    }

    [HttpGet("{id:guid}/assignment-history")]
    [RequirePermission(OrganizationModule.UsersRead)]
    public async Task<ActionResult<PagedResult<UserAssignmentHistoryDto>>> GetAssignmentHistory(
        Guid id,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken ct)
    {
        var currentUserId = User.GetRequiredUserId();
        var scope = await _authScope.RequirePermissionAndScopeAsync(currentUserId, OrganizationModule.UsersRead, ct);

        var target = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == id)
            .Select(u => new { u.Id, u.DepartmentId })
            .FirstOrDefaultAsync(ct);

        if (target is null || !scope.CanAccess(currentUserId, target.Id, target.DepartmentId ?? Guid.Empty))
        {
            throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
        }

        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var query = _dbContext.UserAssignmentHistory
            .AsNoTracking()
            .Where(h => h.UserId == id);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(h => h.CreatedAtUtc)
            .ThenByDescending(h => h.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(h => new UserAssignmentHistoryDto(
                h.Id,
                h.UserId,
                h.FromDepartmentId,
                h.FromDepartmentName,
                h.ToDepartmentId,
                h.ToDepartmentName,
                h.FromPositionId,
                h.FromPositionName,
                h.ToPositionId,
                h.ToPositionName,
                h.Reason,
                h.OperatorId,
                h.OperatorName,
                h.BatchId,
                h.CreatedAtUtc))
            .ToListAsync(ct);

        return Ok(new PagedResult<UserAssignmentHistoryDto>(items, p, ps, total));
    }

    [HttpPost]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<ActionResult<UserSummaryDto>> Create([FromBody] CreateUserRequest request, CancellationToken ct)
    {
        var created = await _writes.CreateAsync(User.GetRequiredUserId(), request, HttpContext.TraceIdentifier, ct);
        return Created($"/api/v1/users/{created.Id}", created);
    }

    [HttpPatch("{id:guid}")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<ActionResult<UserSummaryDto>> Update(Guid id, [FromBody] UpdateUserRequest request, CancellationToken ct)
    {
        return Ok(await _writes.UpdateAsync(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier, ct));
    }

    [HttpPost("{id:guid}/disable")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<IActionResult> Disable(Guid id, CancellationToken ct)
    {
        await _writes.DisableAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/enable")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<IActionResult> Enable(Guid id, CancellationToken ct)
    {
        await _writes.EnableAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPut("{id:guid}/roles")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<ActionResult<UserSummaryDto>> AssignRoles(Guid id, [FromBody] AssignUserRolesRequest request, CancellationToken ct)
    {
        return Ok(await _writes.AssignRolesAsync(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier, ct));
    }

    [HttpPost("{id:guid}/reset-password")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<IActionResult> ResetPassword(Guid id, [FromBody] ResetPasswordRequest request, CancellationToken ct)
    {
        await _writes.ResetPasswordAsync(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPost("{id:guid}/unlock")]
    [RequirePermission(OrganizationModule.UsersManage)]
    public async Task<IActionResult> Unlock(Guid id, CancellationToken ct)
    {
        await _writes.UnlockAsync(User.GetRequiredUserId(), id, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }
}
