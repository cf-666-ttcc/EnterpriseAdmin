using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Common.Errors;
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
    Guid? ParentId,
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
        await _authScope.RequirePermissionAndScopeAsync(userId, PermissionCatalog.DepartmentsRead, ct);

        var departments = await _dbContext.Departments
            .AsNoTracking()
            .OrderBy(d => d.SortOrder)
            .ThenBy(d => d.Name)
            .ToListAsync(ct);

        var byParent = departments.ToLookup(d => d.ParentId);

        List<DepartmentNodeDto> Build(Guid? parentId) =>
            byParent[parentId]
                .Select(d => new DepartmentNodeDto(
                    d.Id,
                    d.Name,
                    d.Code,
                    d.ParentId,
                    d.IsActive,
                    d.SortOrder,
                    Build(d.Id)))
                .ToList();

        return Ok(Build(null));
    }

    [HttpPost]
    public async Task<ActionResult<DepartmentNodeDto>> Create([FromBody] CreateDepartmentRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, PermissionCatalog.DepartmentsManage, ct);
        var actor = await _authScope.GetCurrentUserContextAsync(userId, ct);

        var code = request.Code.Trim();
        if (await _dbContext.Departments.AnyAsync(d => d.Code == code, ct))
        {
            throw ApiException.Conflict("DEPARTMENT_CODE_EXISTS", "部门编码已存在");
        }

        if (request.ParentId.HasValue && !await _dbContext.Departments.AnyAsync(d => d.Id == request.ParentId.Value, ct))
        {
            throw ApiException.BadRequest("PARENT_DEPARTMENT_NOT_FOUND", "上级部门不存在");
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

        var dto = new DepartmentNodeDto(dept.Id, dept.Name, dept.Code, dept.ParentId, dept.IsActive, dept.SortOrder, []);
        return Created($"/api/v1/departments/{dept.Id}", dto);
    }

    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<DepartmentNodeDto>> Update(Guid id, [FromBody] UpdateDepartmentRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        await _authScope.RequirePermissionAndScopeAsync(userId, PermissionCatalog.DepartmentsManage, ct);
        var actor = await _authScope.GetCurrentUserContextAsync(userId, ct);

        var dept = await _dbContext.Departments.FirstOrDefaultAsync(d => d.Id == id, ct)
            ?? throw ApiException.NotFound("DEPARTMENT_NOT_FOUND", "部门不存在");

        if (request.ParentId != dept.ParentId)
        {
            var parentLookup = await _dbContext.Departments
                .AsNoTracking()
                .ToDictionaryAsync(d => d.Id, d => d.ParentId, ct);
            DepartmentHierarchyValidator.EnsureNoCycle(dept.Id, request.ParentId, parentLookup);
            dept.ParentId = request.ParentId;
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
        else if (request.IsActive == true)
        {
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

        return Ok(new DepartmentNodeDto(dept.Id, dept.Name, dept.Code, dept.ParentId, dept.IsActive, dept.SortOrder, []));
    }
}
