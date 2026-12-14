using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Assets.Dtos;
using EnterpriseAdmin.Api.Modules.Assets.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Assets.Controllers;

[ApiController]
[Route("api/v1/assets")]
[Authorize]
public sealed class AssetsController : ControllerBase
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;

    public AssetsController(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
    }

    [HttpGet]
    public async Task<ActionResult<PagedResult<AssetSummaryDto>>> List(
        [FromQuery] string? keyword,
        [FromQuery] bool? isActive,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var userId = User.GetRequiredUserId();
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.AssetsRead, ct);

        var query = ApplyAssetScope(_dbContext.Assets.AsNoTracking(), actor.UserId, scope);

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = keyword.Trim();
            query = query.Where(a => a.AssetCode.Contains(term) || a.Name.Contains(term) || a.Category.Contains(term));
        }

        if (isActive.HasValue)
        {
            query = query.Where(a => a.IsActive == isActive.Value);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(a => a.UpdatedAtUtc)
            .ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(a => new AssetSummaryDto(
                a.Id,
                a.AssetCode,
                a.Name,
                a.Category,
                a.DepartmentId,
                a.Department != null ? a.Department.Name : string.Empty,
                a.OwnerUserId,
                a.IsActive,
                a.RowVersion,
                a.UpdatedAtUtc))
            .ToListAsync(ct);

        return Ok(new PagedResult<AssetSummaryDto>(items, page, pageSize, total));
    }

    [HttpGet("{id:guid}")]
    public async Task<ActionResult<AssetDetailDto>> GetById(Guid id, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.AssetsRead, ct);

        var item = await ApplyAssetScope(_dbContext.Assets.AsNoTracking(), actor.UserId, scope)
            .Where(a => a.Id == id)
            .Select(a => new AssetDetailDto(
                a.Id,
                a.AssetCode,
                a.Name,
                a.Category,
                a.DepartmentId,
                a.Department != null ? a.Department.Name : string.Empty,
                a.OwnerUserId,
                a.IsActive,
                a.Notes,
                a.RowVersion,
                a.CreatedAtUtc,
                a.UpdatedAtUtc))
            .FirstOrDefaultAsync(ct);

        if (item is null)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "ASSET_NOT_FOUND", "资产不存在或无权访问。");
        }

        return Ok(item);
    }

    [HttpPost]
    public async Task<ActionResult<AssetDetailDto>> Create([FromBody] CreateAssetRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.AssetsManage, ct);

        var targetDepartmentId = request.DepartmentId ?? actor.DepartmentId;
        if (!targetDepartmentId.HasValue)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "ASSET_DEPARTMENT_REQUIRED", "必须指定资产所属部门。");
        }

        if (!IsDepartmentInScope(targetDepartmentId.Value, actor.UserId, actor.UserId, scope))
        {
            throw new ApiException(StatusCodes.Status404NotFound, "ASSET_DEPARTMENT_OUT_OF_SCOPE", "目标部门不存在或超出管理范围。");
        }

        var department = await _dbContext.Departments
            .AsNoTracking()
            .FirstOrDefaultAsync(d => d.Id == targetDepartmentId.Value, ct);
        if (department is null)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "DEPARTMENT_NOT_FOUND", "目标部门不存在。");
        }

        var code = request.AssetCode.Trim();
        var duplicate = await _dbContext.Assets.AnyAsync(a => a.AssetCode == code, ct);
        if (duplicate)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "ASSET_CODE_DUPLICATE", $"资产编码 '{code}' 已存在。");
        }

        var utcNow = DateTime.UtcNow;
        var entity = new AssetItem
        {
            Id = Guid.NewGuid(),
            AssetCode = code,
            Name = request.Name.Trim(),
            Category = request.Category.Trim(),
            DepartmentId = targetDepartmentId.Value,
            OwnerUserId = actor.UserId,
            IsActive = true,
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };

        _dbContext.Assets.Add(entity);
        _auditWriter.Stage(
            actor.UserId,
            actor.UserName,
            "asset.created",
            "Asset",
            entity.Id.ToString(),
            "Success",
            HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["departmentId"] = entity.DepartmentId });

        await _dbContext.SaveChangesAsync(ct);

        var dto = new AssetDetailDto(
            entity.Id,
            entity.AssetCode,
            entity.Name,
            entity.Category,
            entity.DepartmentId,
            department.Name,
            entity.OwnerUserId,
            entity.IsActive,
            entity.Notes,
            entity.RowVersion,
            entity.CreatedAtUtc,
            entity.UpdatedAtUtc);

        return CreatedAtAction(nameof(GetById), new { id = entity.Id }, dto);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<AssetDetailDto>> Update(Guid id, [FromBody] UpdateAssetRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.AssetsManage, ct);

        var entity = await ApplyAssetScope(_dbContext.Assets.Include(a => a.Department), actor.UserId, scope)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

        if (entity is null)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "ASSET_NOT_FOUND", "资产不存在或超出管理范围。");
        }

        if (entity.RowVersion != request.RowVersion)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "ASSET_VERSION_CONFLICT", "资产已被其他人修改，请刷新后重试。");
        }

        entity.Name = request.Name.Trim();
        entity.Category = request.Category.Trim();
        entity.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        entity.RowVersion = Guid.NewGuid();
        entity.UpdatedAtUtc = DateTime.UtcNow;

        _auditWriter.Stage(
            actor.UserId,
            actor.UserName,
            "asset.updated",
            "Asset",
            entity.Id.ToString(),
            "Success",
            HttpContext.TraceIdentifier,
            new Dictionary<string, object?> { ["departmentId"] = entity.DepartmentId });

        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "ASSET_VERSION_CONFLICT", "资产已被其他人修改，请刷新后重试。");
        }

        return Ok(new AssetDetailDto(
            entity.Id,
            entity.AssetCode,
            entity.Name,
            entity.Category,
            entity.DepartmentId,
            entity.Department?.Name ?? string.Empty,
            entity.OwnerUserId,
            entity.IsActive,
            entity.Notes,
            entity.RowVersion,
            entity.CreatedAtUtc,
            entity.UpdatedAtUtc));
    }

    [HttpPost("{id:guid}/deactivate")]
    public async Task<ActionResult<AssetDetailDto>> Deactivate(Guid id, [FromBody] DeactivateAssetRequest request, CancellationToken ct)
    {
        var userId = User.GetRequiredUserId();
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(userId, PermissionCatalog.AssetsManage, ct);

        var entity = await ApplyAssetScope(_dbContext.Assets.Include(a => a.Department), actor.UserId, scope)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

        if (entity is null)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "ASSET_NOT_FOUND", "资产不存在或超出管理范围。");
        }

        if (entity.RowVersion != request.RowVersion)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "ASSET_VERSION_CONFLICT", "资产已被其他人修改，请刷新后重试。");
        }

        if (!entity.IsActive)
        {
            return Ok(new AssetDetailDto(
                entity.Id,
                entity.AssetCode,
                entity.Name,
                entity.Category,
                entity.DepartmentId,
                entity.Department?.Name ?? string.Empty,
                entity.OwnerUserId,
                entity.IsActive,
                entity.Notes,
                entity.RowVersion,
                entity.CreatedAtUtc,
                entity.UpdatedAtUtc));
        }

        entity.IsActive = false;
        entity.RowVersion = Guid.NewGuid();
        entity.UpdatedAtUtc = DateTime.UtcNow;

        _auditWriter.Stage(
            actor.UserId,
            actor.UserName,
            "asset.deactivated",
            "Asset",
            entity.Id.ToString(),
            "Success",
            HttpContext.TraceIdentifier,
            new Dictionary<string, object?>
            {
                ["departmentId"] = entity.DepartmentId,
                ["reason"] = request.Reason
            });

        try
        {
            await _dbContext.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "ASSET_VERSION_CONFLICT", "资产已被其他人修改，请刷新后重试。");
        }

        return Ok(new AssetDetailDto(
            entity.Id,
            entity.AssetCode,
            entity.Name,
            entity.Category,
            entity.DepartmentId,
            entity.Department?.Name ?? string.Empty,
            entity.OwnerUserId,
            entity.IsActive,
            entity.Notes,
            entity.RowVersion,
            entity.CreatedAtUtc,
            entity.UpdatedAtUtc));
    }

    private static IQueryable<AssetItem> ApplyAssetScope(
        IQueryable<AssetItem> query,
        Guid currentUserId,
        EffectiveDataScope scope)
    {
        if (scope.IsCompanyWide)
        {
            return query;
        }

        var deptIds = scope.AllowedDepartmentIds.ToList();
        if (scope.IncludeSelf && deptIds.Count > 0)
        {
            return query.Where(a => a.OwnerUserId == currentUserId || deptIds.Contains(a.DepartmentId));
        }

        if (deptIds.Count > 0)
        {
            return query.Where(a => deptIds.Contains(a.DepartmentId));
        }

        if (scope.IncludeSelf)
        {
            return query.Where(a => a.OwnerUserId == currentUserId);
        }

        return query.Where(_ => false);
    }

    private static bool IsDepartmentInScope(
        Guid departmentId,
        Guid ownerUserId,
        Guid currentUserId,
        EffectiveDataScope scope)
    {
        if (scope.IsCompanyWide)
        {
            return true;
        }

        if (scope.AllowedDepartmentIds.Contains(departmentId))
        {
            return true;
        }

        return scope.IncludeSelf && ownerUserId == currentUserId;
    }
}
