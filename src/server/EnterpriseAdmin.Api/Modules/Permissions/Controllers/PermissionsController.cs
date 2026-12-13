using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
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

public sealed record RoleGrantInput(
    [Required] string PermissionCode,
    [Required] string ScopeType,
    bool IncludeSubDepartments = false,
    IReadOnlyCollection<Guid>? SpecificDepartmentIds = null);

public sealed record UpdateRoleGrantsRequest(
    [Required] string RowVersion,
    [Required] IReadOnlyList<RoleGrantInput> Grants,
    IReadOnlyCollection<Guid>? MenuIds = null);

[ApiController]
[Route("api/v1")]
[Authorize]
public sealed class PermissionsController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly RoleManager<ApplicationRole> _roleManager;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;

    public PermissionsController(
        AppDbContext dbContext,
        RoleManager<ApplicationRole> roleManager,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter)
    {
        _dbContext = dbContext;
        _roleManager = roleManager;
        _authScope = authScope;
        _auditWriter = auditWriter;
    }

    [HttpGet("permissions/catalog")]
    public async Task<ActionResult<IReadOnlyList<PermissionDefinition>>> GetCatalog(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequireAnyPermissionWithContextAsync(
            userId,
            [PermissionCatalog.RolesRead, PermissionCatalog.MenusRead],
            ct);
        return Ok(PermissionCatalog.All);
    }

    [HttpGet("roles")]
    public async Task<ActionResult<IReadOnlyList<RoleSummaryDto>>> ListRoles(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, PermissionCatalog.RolesRead, ct);

        var roles = await _dbContext.Roles
            .AsNoTracking()
            .AsSplitQuery()
            .Include(r => r.PermissionGrants)
            .Include(r => r.RoleMenus)
            .OrderBy(r => r.Name)
            .ToListAsync(ct);

        return Ok(roles.Select(MapRole).ToList());
    }

    [HttpGet("roles/{id:guid}")]
    public async Task<ActionResult<RoleSummaryDto>> GetRole(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, PermissionCatalog.RolesRead, ct);

        var role = await _dbContext.Roles
            .AsNoTracking()
            .AsSplitQuery()
            .Include(r => r.PermissionGrants)
            .Include(r => r.RoleMenus)
            .FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw ApiException.NotFound("ROLE_NOT_FOUND", "角色不存在");

        return Ok(MapRole(role));
    }

    [HttpPost("roles")]
    public async Task<ActionResult<RoleSummaryDto>> CreateRole([FromBody] CreateRoleRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.RolesManage, ct);

        var name = request.Name.Trim();
        if (await _roleManager.FindByNameAsync(name) is not null)
        {
            throw ApiException.Conflict("ROLE_ALREADY_EXISTS", "角色名称已存在");
        }

        var utcNow = DateTime.UtcNow;
        var role = new ApplicationRole
        {
            Id = Guid.NewGuid(),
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

        return Created($"/api/v1/roles/{role.Id}", MapRole(role));
    }

    [HttpPatch("roles/{id:guid}")]
    public async Task<ActionResult<RoleSummaryDto>> UpdateRole(Guid id, [FromBody] UpdateRoleRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.RolesManage, ct);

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

        role.UpdatedAtUtc = DateTime.UtcNow;
        role.RowVersion = Guid.NewGuid();
        _auditWriter.Stage(userId, actor.DisplayName, "roles.update", "Role", role.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["roleName"] = role.Name });
        await _dbContext.SaveChangesAsync(ct);

        return Ok(MapRole(role));
    }

    [HttpPut("roles/{id:guid}/grants")]
    public async Task<ActionResult<RoleSummaryDto>> UpdateRoleGrants(
        Guid id,
        [FromBody] UpdateRoleGrantsRequest request,
        CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.RolesManage, ct);

        var role = await _dbContext.Roles
            .AsSplitQuery()
            .Include(r => r.PermissionGrants)
            .Include(r => r.RoleMenus)
            .FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw ApiException.NotFound("ROLE_NOT_FOUND", "角色不存在");

        if (role.IsSystemProtected)
        {
            throw ApiException.Forbidden("SYSTEM_ROLE_PROTECTED", "受保护的系统角色不可修改权限配置");
        }

        if (!string.IsNullOrWhiteSpace(role.Name)
            && actor.Roles.Contains(role.Name, StringComparer.OrdinalIgnoreCase))
        {
            throw ApiException.Forbidden("SELF_ROLE_MODIFICATION_FORBIDDEN", "禁止修改当前登录账号所持有角色的权限配置");
        }

        if (!Guid.TryParse(request.RowVersion, out var expectedVersion) || expectedVersion != role.RowVersion)
        {
            throw ApiException.Conflict("ROLE_VERSION_CONFLICT", "角色权限已变更，请刷新后重试");
        }

        ValidateGrantInputs(request.Grants);

        var specificDeptIds = request.Grants
            .Where(g => g.SpecificDepartmentIds is { Count: > 0 })
            .SelectMany(g => g.SpecificDepartmentIds!)
            .Distinct()
            .ToList();

        if (specificDeptIds.Count > 0)
        {
            var existingCount = await _dbContext.Departments
                .AsNoTracking()
                .CountAsync(d => specificDeptIds.Contains(d.Id), ct);
            if (existingCount != specificDeptIds.Count)
            {
                throw ApiException.BadRequest("DEPARTMENT_NOT_FOUND", "指定的部门范围内包含不存在的部门");
            }
        }

        List<Guid>? distinctMenuIds = null;
        if (request.MenuIds is not null)
        {
            distinctMenuIds = request.MenuIds.Distinct().ToList();
            if (distinctMenuIds.Count > 0)
            {
                var existingMenuCount = await _dbContext.MenuItems
                    .AsNoTracking()
                    .CountAsync(m => distinctMenuIds.Contains(m.Id), ct);
                if (existingMenuCount != distinctMenuIds.Count)
                {
                    throw ApiException.BadRequest("MENU_NOT_FOUND", "授权配置中包含不存在的菜单或按钮节点");
                }
            }
        }

        // Set-diff RolePermissionGrants (avoids unique-index ordering issues and EF Core non-default Guid key tracking bugs)
        var existingGrantsByCode = role.PermissionGrants.ToDictionary(g => g.PermissionCode, StringComparer.Ordinal);
        var incomingGrantCodes = request.Grants.Select(g => g.PermissionCode).ToHashSet(StringComparer.Ordinal);

        var grantsToRemove = role.PermissionGrants
            .Where(g => !incomingGrantCodes.Contains(g.PermissionCode))
            .ToList();
        if (grantsToRemove.Count > 0)
        {
            _dbContext.RolePermissionGrants.RemoveRange(grantsToRemove);
        }

        foreach (var grant in request.Grants)
        {
            var scopeType = Enum.Parse<DataScopeType>(grant.ScopeType, ignoreCase: true);
            var specificJson = grant.SpecificDepartmentIds is { Count: > 0 }
                ? JsonSerializer.Serialize(grant.SpecificDepartmentIds)
                : null;

            if (existingGrantsByCode.TryGetValue(grant.PermissionCode, out var existing))
            {
                existing.ScopeType = scopeType;
                existing.IncludeSubDepartments = grant.IncludeSubDepartments;
                existing.SpecificDepartmentIdsJson = specificJson;
            }
            else
            {
                _dbContext.RolePermissionGrants.Add(new RolePermissionGrant
                {
                    Id = Guid.NewGuid(),
                    RoleId = role.Id,
                    PermissionCode = grant.PermissionCode,
                    ScopeType = scopeType,
                    IncludeSubDepartments = grant.IncludeSubDepartments,
                    SpecificDepartmentIdsJson = specificJson
                });
            }
        }

        if (distinctMenuIds is not null)
        {
            var incomingMenuIdSet = distinctMenuIds.ToHashSet();
            var menusToRemove = role.RoleMenus
                .Where(rm => !incomingMenuIdSet.Contains(rm.MenuItemId))
                .ToList();
            if (menusToRemove.Count > 0)
            {
                _dbContext.RoleMenus.RemoveRange(menusToRemove);
            }

            var existingMenuIdSet = role.RoleMenus.Select(rm => rm.MenuItemId).ToHashSet();
            foreach (var menuId in distinctMenuIds)
            {
                if (!existingMenuIdSet.Contains(menuId))
                {
                    _dbContext.RoleMenus.Add(new RoleMenu
                    {
                        Id = Guid.NewGuid(),
                        RoleId = role.Id,
                        MenuItemId = menuId
                    });
                }
            }
        }

        role.UpdatedAtUtc = DateTime.UtcNow;
        role.RowVersion = Guid.NewGuid();
        _auditWriter.Stage(userId, actor.DisplayName, "roles.update_grants", "Role", role.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?>
            {
                ["roleName"] = role.Name,
                ["grantCount"] = request.Grants.Count,
                ["menuCount"] = distinctMenuIds?.Count ?? role.RoleMenus.Count
            });
        await _dbContext.SaveChangesAsync(ct);

        return Ok(MapRole(role));
    }

    public static void ValidateGrantInputs(IReadOnlyList<RoleGrantInput> grants)
    {
        var seenCodes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var grant in grants)
        {
            if (!PermissionCatalog.ByCode.TryGetValue(grant.PermissionCode, out var definition))
            {
                throw ApiException.BadRequest("INVALID_PERMISSION_CODE", $"未注册的权限码：{grant.PermissionCode}");
            }

            if (!seenCodes.Add(grant.PermissionCode))
            {
                throw ApiException.BadRequest("DUPLICATE_PERMISSION_CODE", $"权限码重复：{grant.PermissionCode}");
            }

            if (!Enum.TryParse<DataScopeType>(grant.ScopeType, ignoreCase: true, out var scopeType)
                || !Enum.IsDefined(scopeType))
            {
                throw ApiException.BadRequest("INVALID_DATA_SCOPE", $"无效的数据范围类型：{grant.ScopeType}");
            }

            if (!definition.SupportsDataScope && scopeType != DataScopeType.Company)
            {
                throw ApiException.BadRequest("INVALID_DATA_SCOPE", $"权限 {grant.PermissionCode} 不支持细粒度数据范围，仅允许 Company");
            }

            if (scopeType == DataScopeType.SpecificDepartments
                && (grant.SpecificDepartmentIds is null || grant.SpecificDepartmentIds.Count == 0))
            {
                throw ApiException.BadRequest("SPECIFIC_DEPARTMENTS_REQUIRED", $"权限 {grant.PermissionCode} 选择指定部门范围时必须至少指定一个部门");
            }
        }
    }

    private static RoleSummaryDto MapRole(ApplicationRole r) => new(
        r.Id,
        r.Name ?? string.Empty,
        r.Description,
        r.IsSystemProtected,
        r.RowVersion.ToString(),
        r.PermissionGrants
            .OrderBy(g => g.PermissionCode)
            .Select(g => new RoleGrantDto(
                g.PermissionCode,
                g.ScopeType.ToString(),
                g.IncludeSubDepartments,
                ScopeEvaluator.ParseSpecificDepartmentIds(g.SpecificDepartmentIdsJson)))
            .ToList(),
        r.RoleMenus
            .Select(rm => rm.MenuItemId)
            .Distinct()
            .OrderBy(id => id)
            .ToList());
}
