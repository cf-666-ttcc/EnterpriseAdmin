using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Permissions.Controllers;

public sealed record CreateRoleRequest(
    [Required(ErrorMessage = "角色名称不能为空")] [MaxLength(64)] string Name,
    [MaxLength(300)] string? Description);

public sealed record UpdateRoleRequest(
    [MaxLength(300)] string? Description,
    [Required] string RowVersion);

[ApiController]
[Asp.Versioning.ApiVersion(1.0)]
[Route("api/v{version:apiVersion}")]
[Authorize]
[ModuleOwner("permissions")]
public sealed class PermissionsController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly RoleManager<ApplicationRole> _roleManager;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly RoleGrantService _grants;
    private readonly RoleManagementService? _roleManagement;
    private readonly EffectivePermissionService? _effectivePermissions;
    private readonly TimeProvider _timeProvider;

    public PermissionsController(
        AppDbContext dbContext,
        RoleManager<ApplicationRole> roleManager,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        RoleGrantService grants,
        TimeProvider? timeProvider = null,
        RoleManagementService? roleManagement = null,
        EffectivePermissionService? effectivePermissions = null)
    {
        _dbContext = dbContext;
        _roleManager = roleManager;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _grants = grants;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _roleManagement = roleManagement;
        _effectivePermissions = effectivePermissions;
    }

    [HttpGet("permissions/catalog")]
    [RequirePermission(PermissionsModule.RolesRead, PermissionsModule.MenusRead)]
    public async Task<ActionResult<IReadOnlyList<PermissionDefinition>>> GetCatalog(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequireAnyPermissionWithContextAsync(
            userId,
            [PermissionsModule.RolesRead, PermissionsModule.MenusRead],
            ct);
        return Ok(PermissionCatalog.All);
    }

    [HttpGet("roles")]
    [RequirePermission(PermissionsModule.RolesRead)]
    public async Task<ActionResult<IReadOnlyList<RoleSummaryDto>>> ListRoles(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, PermissionsModule.RolesRead, ct);

        var roles = await _dbContext.Roles
            .AsNoTracking()
            .AsSplitQuery()
            .Include(r => r.PermissionGrants)
            .Include(r => r.RoleMenus)
            .OrderBy(r => r.Name)
            .ToListAsync(ct);

        var memberCounts = await _dbContext.UserRoles
            .AsNoTracking()
            .GroupBy(ur => ur.RoleId)
            .Select(g => new { RoleId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.RoleId, x => x.Count, ct);

        return Ok(roles.Select(r => RoleGrantService.MapRole(r, memberCounts.GetValueOrDefault(r.Id))).ToList());
    }

    [HttpGet("roles/{id:guid}")]
    [RequirePermission(PermissionsModule.RolesRead)]
    public async Task<ActionResult<RoleSummaryDto>> GetRole(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, PermissionsModule.RolesRead, ct);

        var role = await _dbContext.Roles
            .AsNoTracking()
            .AsSplitQuery()
            .Include(r => r.PermissionGrants)
            .Include(r => r.RoleMenus)
            .FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw ApiException.NotFound("ROLE_NOT_FOUND", "角色不存在");

        var memberCount = await _dbContext.UserRoles.AsNoTracking().CountAsync(ur => ur.RoleId == role.Id, ct);
        return Ok(RoleGrantService.MapRole(role, memberCount));
    }

    [HttpPost("roles")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<ActionResult<RoleSummaryDto>> CreateRole([FromBody] CreateRoleRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionsModule.RolesManage, ct);

        var name = request.Name.Trim();
        if (await _roleManager.FindByNameAsync(name) is not null)
        {
            throw ApiException.Conflict("ROLE_ALREADY_EXISTS", "角色名称已存在");
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var role = new ApplicationRole
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            Description = request.Description?.Trim() ?? string.Empty,
            IsSystemProtected = false,
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };

        var result = await _roleManager.CreateAsync(role);
        if (!result.Succeeded)
        {
            throw ApiException.BadRequest("ROLE_CREATE_FAILED", "创建角色失败");
        }

        _auditWriter.Stage(userId, actor.DisplayName, "roles.create", "Role", role.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["roleName"] = role.Name });
        await _dbContext.SaveChangesAsync(ct);

        return Created($"/api/v1/roles/{role.Id}", RoleGrantService.MapRole(role));
    }

    [HttpPatch("roles/{id:guid}")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<ActionResult<RoleSummaryDto>> UpdateRole(Guid id, [FromBody] UpdateRoleRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionsModule.RolesManage, ct);

        var role = await _dbContext.Roles
            .AsSplitQuery()
            .Include(r => r.PermissionGrants)
            .Include(r => r.RoleMenus)
            .FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw ApiException.NotFound("ROLE_NOT_FOUND", "角色不存在");

        if (role.IsSystemProtected)
        {
            throw ApiException.Forbidden("SYSTEM_ROLE_PROTECTED", "受保护的系统角色不可修改");
        }

        if (!Guid.TryParse(request.RowVersion, out var expectedVersion) || expectedVersion != role.RowVersion)
        {
            throw ApiException.Conflict("ROLE_VERSION_CONFLICT", "角色信息已变更，请刷新后重试");
        }

        if (request.Description is not null)
        {
            role.Description = request.Description.Trim();
        }

        role.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        role.RowVersion = Guid.NewGuid();
        _auditWriter.Stage(userId, actor.DisplayName, "roles.update", "Role", role.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["roleName"] = role.Name });
        await _dbContext.SaveChangesAsync(ct);

        var memberCount = await _dbContext.UserRoles.AsNoTracking().CountAsync(ur => ur.RoleId == role.Id, ct);
        return Ok(RoleGrantService.MapRole(role, memberCount));
    }

    [HttpPut("roles/{id:guid}/grants")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<ActionResult<RoleSummaryDto>> UpdateRoleGrants(
        Guid id,
        [FromBody] UpdateRoleGrantsRequest request,
        CancellationToken ct)
    {
        return Ok(await _grants.UpdateAsync(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier, ct));
    }

    [HttpDelete("roles/{id:guid}")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<IActionResult> DeleteRole(Guid id, [FromQuery] string rowVersion, CancellationToken ct)
    {
        var svc = _roleManagement ?? throw new InvalidOperationException("RoleManagementService is not registered.");
        await svc.DeleteRoleAsync(User.GetRequiredUserId(), id, rowVersion, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpPost("roles/{id:guid}/clone")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<ActionResult<RoleSummaryDto>> CloneRole(
        Guid id,
        [FromBody] CloneRoleRequest request,
        CancellationToken ct)
    {
        var svc = _roleManagement ?? throw new InvalidOperationException("RoleManagementService is not registered.");
        var cloned = await svc.CloneRoleAsync(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier, ct);
        return Created($"/api/v1/roles/{cloned.Id}", cloned);
    }

    [HttpGet("roles/{id:guid}/members")]
    [RequirePermission(PermissionsModule.RolesRead)]
    public async Task<ActionResult<RoleMembersPagedDto>> ListRoleMembers(
        Guid id,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        [FromQuery] string? keyword,
        [FromQuery] Guid? departmentId,
        [FromQuery] bool? isActive,
        CancellationToken ct)
    {
        var svc = _roleManagement ?? throw new InvalidOperationException("RoleManagementService is not registered.");
        return Ok(await svc.ListMembersAsync(User.GetRequiredUserId(), id, page, pageSize, keyword, departmentId, isActive, ct));
    }

    [HttpPost("roles/{id:guid}/members")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<ActionResult<AddRoleMembersResultDto>> AddRoleMembers(
        Guid id,
        [FromBody] AddRoleMembersRequest request,
        CancellationToken ct)
    {
        var svc = _roleManagement ?? throw new InvalidOperationException("RoleManagementService is not registered.");
        return Ok(await svc.AddMembersAsync(User.GetRequiredUserId(), id, request, HttpContext.TraceIdentifier, ct));
    }

    [HttpDelete("roles/{id:guid}/members/{userId:guid}")]
    [RequirePermission(PermissionsModule.RolesManage)]
    public async Task<IActionResult> RemoveRoleMember(Guid id, Guid userId, CancellationToken ct)
    {
        var svc = _roleManagement ?? throw new InvalidOperationException("RoleManagementService is not registered.");
        await svc.RemoveMemberAsync(User.GetRequiredUserId(), id, userId, HttpContext.TraceIdentifier, ct);
        return NoContent();
    }

    [HttpGet("permissions/effective")]
    [RequirePermission(PermissionsModule.RolesRead)]
    public async Task<ActionResult<EffectivePermissionsDto>> GetEffectivePermissions(
        [FromQuery] Guid userId,
        CancellationToken ct)
    {
        var svc = _effectivePermissions ?? throw new InvalidOperationException("EffectivePermissionService is not registered.");
        return Ok(await svc.InspectAsync(User.GetRequiredUserId(), userId, ct));
    }
}
