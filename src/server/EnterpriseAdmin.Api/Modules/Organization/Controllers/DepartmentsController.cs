using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Organization.Domain;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Controllers;

public sealed record CreateDepartmentRequest(
    [Required(ErrorMessage = "部门名称不能为空")] [MaxLength(100)] string Name,
    [Required(ErrorMessage = "部门编码不能为空")] [MaxLength(50)] string Code,
    Guid? ParentId,
    int SortOrder = 0);

public sealed record UpdateDepartmentRequest(
    [MaxLength(100)] string? Name,
    Optional<Guid?> ParentId,
    bool? IsActive,
    int? SortOrder);

[ApiController]
[Route("api/v1/departments")]
[Authorize]
public sealed class DepartmentsController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;

    public DepartmentsController(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
    }

    [HttpGet("tree")]
    public async Task<ActionResult<IReadOnlyList<DepartmentNodeDto>>> GetTree(CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.DepartmentsRead, ct);

        IQueryable<Department> query = _dbContext.Departments.AsNoTracking();
        if (!scope.IsCompanyWide)
        {
            var visibleIds = new HashSet<Guid>(scope.AllowedDepartmentIds);
            if (scope.IncludeSelf && actor.DepartmentId.HasValue)
            {
                visibleIds.Add(actor.DepartmentId.Value);
            }

            if (visibleIds.Count == 0)
            {
                return Ok(Array.Empty<DepartmentNodeDto>());
            }

            var idList = visibleIds.ToList();
            query = query.Where(d => idList.Contains(d.Id));
        }

        var departments = await query
            .OrderBy(d => d.SortOrder)
            .ThenBy(d => d.Name)
            .ToListAsync(ct);

        var visibleSet = departments.Select(d => d.Id).ToHashSet();
        var byParent = departments.ToLookup(d => d.ParentId.HasValue && visibleSet.Contains(d.ParentId.Value) ? d.ParentId : null);
        var visited = new HashSet<Guid>();

        List<DepartmentNodeDto> Build(Guid? parentId)
        {
            var nodes = new List<DepartmentNodeDto>();
            foreach (var d in byParent[parentId])
            {
                // Guard against cycles preventing StackOverflowException
                if (!visited.Add(d.Id))
                {
                    continue;
                }

                nodes.Add(new DepartmentNodeDto(
                    d.Id,
                    d.Name,
                    d.Code,
                    d.ParentId,
                    d.IsActive,
                    d.SortOrder,
                    Build(d.Id)));
            }
            return nodes;
        }

        return Ok(Build(null));
    }

    [HttpPost]
    public async Task<ActionResult<DepartmentNodeDto>> Create([FromBody] CreateDepartmentRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.DepartmentsManage, ct);

        if (!manageScope.IsCompanyWide
            && (!request.ParentId.HasValue || !manageScope.AllowedDepartmentIds.Contains(request.ParentId.Value)))
        {
            throw ApiException.Forbidden("DEPARTMENT_SCOPE_FORBIDDEN", "无权在所选上级部门下创建部门");
        }

        var code = request.Code.Trim();
        if (await _dbContext.Departments.AnyAsync(d => d.Code == code, ct))
        {
            throw ApiException.Conflict("DEPARTMENT_CODE_EXISTS", "部门编码已存在");
        }

        if (request.ParentId.HasValue)
        {
            var parent = await _dbContext.Departments
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == request.ParentId.Value, ct)
                ?? throw ApiException.BadRequest("PARENT_DEPARTMENT_NOT_FOUND", "上级部门不存在");

            if (!parent.IsActive)
            {
                throw ApiException.Conflict("PARENT_DEPARTMENT_INACTIVE", "无法在已停用的上级部门下创建子部门");
            }
        }

        var utcNow = DateTime.UtcNow;
        var dept = new Department
        {
            Id = Guid.NewGuid(),
            Name = request.Name.Trim(),
            Code = code,
            ParentId = request.ParentId,
            IsActive = true,
            SortOrder = request.SortOrder,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };

        _dbContext.Departments.Add(dept);
        _auditWriter.Stage(userId, actor.DisplayName, "departments.create", "Department", dept.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["departmentId"] = dept.Id });
        await _dbContext.SaveChangesAsync(ct);
        _authScope.InvalidateDepartmentCache();

        var dto = new DepartmentNodeDto(dept.Id, dept.Name, dept.Code, dept.ParentId, dept.IsActive, dept.SortOrder, []);
        return Created($"/api/v1/departments/{dept.Id}", dto);
    }

    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<DepartmentNodeDto>> Update(Guid id, [FromBody] UpdateDepartmentRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.DepartmentsManage, ct);

        var dept = await _dbContext.Departments.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dept is null || (!manageScope.IsCompanyWide && !manageScope.AllowedDepartmentIds.Contains(dept.Id)))
        {
            throw ApiException.NotFound("DEPARTMENT_NOT_FOUND", "部门不存在或无权访问");
        }

        var targetIsActive = request.IsActive ?? dept.IsActive;

        if (request.ParentId.IsSpecified && request.ParentId.Value != dept.ParentId)
        {
            var nextParentId = request.ParentId.Value;
            if (nextParentId.HasValue)
            {
                if (!manageScope.IsCompanyWide && !manageScope.AllowedDepartmentIds.Contains(nextParentId.Value))
                {
                    throw ApiException.Forbidden("DEPARTMENT_SCOPE_FORBIDDEN", "无权将部门移至数据范围之外的上级部门");
                }

                var nextParent = await _dbContext.Departments
                    .AsNoTracking()
                    .FirstOrDefaultAsync(d => d.Id == nextParentId.Value, ct)
                    ?? throw ApiException.BadRequest("PARENT_DEPARTMENT_NOT_FOUND", "上级部门不存在");

                if (targetIsActive && !nextParent.IsActive)
                {
                    throw ApiException.Conflict("PARENT_DEPARTMENT_INACTIVE", "无法将启用状态的部门移至已停用的上级部门下");
                }
            }
            else if (!manageScope.IsCompanyWide)
            {
                // Prevent non-company-wide managers from promoting a sub-department to root level
                throw ApiException.Forbidden("DEPARTMENT_SCOPE_FORBIDDEN", "无权将部门提升为顶级部门");
            }

            // Reuse department hierarchy already loaded in actor context (eliminates duplicate full-table query)
            var parentLookup = actor.AllDepartments.ToDictionary(d => d.Id, d => d.ParentId);
            DepartmentHierarchyValidator.EnsureNoCycle(dept.Id, nextParentId, parentLookup);
            dept.ParentId = nextParentId;
        }

        if (request.IsActive == false && dept.IsActive)
        {
            var hasActiveChildren = await _dbContext.Departments.AnyAsync(d => d.ParentId == id && d.IsActive, ct);
            if (hasActiveChildren)
            {
                throw ApiException.Conflict("DEPARTMENT_HAS_ACTIVE_CHILDREN", "该部门存在启用的下级部门，请先转移或停用下级部门");
            }

            var hasActiveUsers = await _dbContext.Users.AnyAsync(u => u.DepartmentId == id && u.IsActive, ct);
            if (hasActiveUsers)
            {
                throw ApiException.Conflict("DEPARTMENT_HAS_ACTIVE_USERS", "该部门存在启用状态的用户，请先转移人员后再停用");
            }

            dept.IsActive = false;
        }
        else if (request.IsActive == true && !dept.IsActive)
        {
            if (dept.ParentId.HasValue)
            {
                var parentActive = await _dbContext.Departments
                    .AsNoTracking()
                    .Where(d => d.Id == dept.ParentId.Value)
                    .Select(d => d.IsActive)
                    .FirstOrDefaultAsync(ct);
                if (!parentActive)
                {
                    throw ApiException.Conflict("PARENT_DEPARTMENT_INACTIVE", "上级部门处于停用状态，无法启用该子部门");
                }
            }

            dept.IsActive = true;
        }

        if (!string.IsNullOrWhiteSpace(request.Name))
        {
            dept.Name = request.Name.Trim();
        }

        if (request.SortOrder.HasValue)
        {
            dept.SortOrder = request.SortOrder.Value;
        }

        dept.UpdatedAtUtc = DateTime.UtcNow;
        _auditWriter.Stage(userId, actor.DisplayName, "departments.update", "Department", dept.Id.ToString(), "Success", HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["departmentId"] = dept.Id });
        await _dbContext.SaveChangesAsync(ct);
        _authScope.InvalidateDepartmentCache();

        return Ok(new DepartmentNodeDto(dept.Id, dept.Name, dept.Code, dept.ParentId, dept.IsActive, dept.SortOrder, []));
    }
}
