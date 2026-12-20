using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Assets.Dtos;
using EnterpriseAdmin.Api.Modules.Assets.Entities;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using Microsoft.EntityFrameworkCore;


namespace EnterpriseAdmin.Api.Modules.Assets.Services;

public sealed class AssetService
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly IDepartmentDirectoryReader _departments;
    private readonly TimeProvider _timeProvider;

    public AssetService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        IDepartmentDirectoryReader departments,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _departments = departments;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<PagedResult<AssetSummaryDto>> ListAsync(AssetListQuery filter, CancellationToken ct = default)
    {
        var userId = filter.UserId;
        var keyword = filter.Keyword;
        var isActive = filter.IsActive;
        var page = filter.Page;
        var pageSize = filter.PageSize;
        (page, pageSize) = PaginationHelper.Normalize(page, pageSize);

        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AssetsModule.Read), ct);

        var query = AssetScope.Query(
            _dbContext,
            actor.UserId,
            scope);

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var term = SearchPattern.ContainsLiteral(keyword.Trim());
            query = query.Where(a => EF.Functions.ILike(a.AssetCode, term, "!") || EF.Functions.ILike(a.Name, term, "!") || EF.Functions.ILike(a.Category, term, "!"));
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
                a.RowVersion.ToString(),
                a.UpdatedAtUtc))
            .ToListAsync(ct);

        return new PagedResult<AssetSummaryDto>(items, page, pageSize, total);
    }

    public async Task<AssetDetailDto> GetByIdAsync(AssetLookupQuery query, CancellationToken ct)
    {
        var userId = query.UserId;
        var id = query.AssetId;
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AssetsModule.Read), ct);

        var item = await AssetScope.Query(_dbContext, actor.UserId, scope)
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
                a.RowVersion.ToString(),
                a.CreatedAtUtc,
                a.UpdatedAtUtc))
            .FirstOrDefaultAsync(ct);

        if (item is null)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "ASSET_NOT_FOUND", "资产不存在或无权访问。");
        }

        return item;
    }

    public async Task<AssetDetailDto> CreateAsync(CreateAssetCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var request = command.Request;
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AssetsModule.Manage), ct);

        var targetDepartmentId = request.DepartmentId ?? actor.DepartmentId;
        if (!targetDepartmentId.HasValue)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "ASSET_DEPARTMENT_REQUIRED", "必须指定资产所属部门。");
        }

        if (!scope.CanAccess(actor.UserId, actor.UserId, targetDepartmentId.Value))
        {
            throw new ApiException(StatusCodes.Status404NotFound, "ASSET_DEPARTMENT_OUT_OF_SCOPE", "目标部门不存在或超出管理范围。");
        }

        var department = await _departments.FindAsync(targetDepartmentId.Value, ct);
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

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var entity = new AssetItem
        {
            Id = Guid.CreateVersion7(),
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
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actor.UserId,
                actor.DisplayName,
                "asset.created",
                "Asset",
                entity.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["departmentId"] = entity.DepartmentId
                }
            )
        );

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
            entity.RowVersion.ToString(),
            entity.CreatedAtUtc,
            entity.UpdatedAtUtc);

        return dto;
    }

    public async Task<AssetDetailDto> UpdateAsync(UpdateAssetCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var id = command.AssetId;
        var request = command.Request;
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AssetsModule.Manage), ct);

        var entity = await AssetScope.Query(_dbContext, actor.UserId, scope, trackChanges: true)
            .Include(a => a.Department)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

        if (entity is null)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "ASSET_NOT_FOUND", "资产不存在或超出管理范围。");
        }

        if (!Guid.TryParse(request.RowVersion, out var expected) || entity.RowVersion != expected)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "ASSET_VERSION_CONFLICT", "资产已被其他人修改，请刷新后重试。");
        }

        entity.Name = request.Name.Trim();
        entity.Category = request.Category.Trim();
        entity.Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim();
        entity.RowVersion = Guid.NewGuid();
        entity.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;

        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actor.UserId,
                actor.DisplayName,
                "asset.updated",
                "Asset",
                entity.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["departmentId"] = entity.DepartmentId
                }
            )
        );

        await _dbContext.SaveChangesAsync(ct);

        return new AssetDetailDto(
            entity.Id,
            entity.AssetCode,
            entity.Name,
            entity.Category,
            entity.DepartmentId,
            entity.Department?.Name ?? string.Empty,
            entity.OwnerUserId,
            entity.IsActive,
            entity.Notes,
            entity.RowVersion.ToString(),
            entity.CreatedAtUtc,
            entity.UpdatedAtUtc);
    }

    public async Task<AssetDetailDto> DeactivateAsync(DeactivateAssetCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var id = command.AssetId;
        var request = command.Request;
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AssetsModule.Manage), ct);

        var entity = await AssetScope.Query(_dbContext, actor.UserId, scope, trackChanges: true)
            .Include(a => a.Department)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

        if (entity is null)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "ASSET_NOT_FOUND", "资产不存在或超出管理范围。");
        }

        if (!Guid.TryParse(request.RowVersion, out var expected) || entity.RowVersion != expected)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "ASSET_VERSION_CONFLICT", "资产已被其他人修改，请刷新后重试。");
        }

        if (!entity.IsActive)
        {
            return new AssetDetailDto(
                entity.Id,
                entity.AssetCode,
                entity.Name,
                entity.Category,
                entity.DepartmentId,
                entity.Department?.Name ?? string.Empty,
                entity.OwnerUserId,
                entity.IsActive,
                entity.Notes,
                entity.RowVersion.ToString(),
                entity.CreatedAtUtc,
                entity.UpdatedAtUtc);
        }

        entity.IsActive = false;
        entity.RowVersion = Guid.NewGuid();
        entity.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;

        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actor.UserId,
                actor.DisplayName,
                "asset.deactivated",
                "Asset",
                entity.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["departmentId"] = entity.DepartmentId,
                    ["reason"] = request.Reason
                }
            )
        );

        await _dbContext.SaveChangesAsync(ct);

        return new AssetDetailDto(
            entity.Id,
            entity.AssetCode,
            entity.Name,
            entity.Category,
            entity.DepartmentId,
            entity.Department?.Name ?? string.Empty,
            entity.OwnerUserId,
            entity.IsActive,
            entity.Notes,
            entity.RowVersion.ToString(),
            entity.CreatedAtUtc,
            entity.UpdatedAtUtc);
    }

    public async Task DeleteAsync(DeleteAssetCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var id = command.AssetId;
        var rowVersion = command.RowVersion;
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AssetsModule.Manage), ct);

        var entity = await AssetScope.Query(_dbContext, actor.UserId, scope, trackChanges: true)
            .FirstOrDefaultAsync(a => a.Id == id, ct);

        if (entity is null)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "ASSET_NOT_FOUND", "资产不存在或超出管理范围。");
        }

        if (!Guid.TryParse(rowVersion, out var expected) || entity.RowVersion != expected)
        {
            throw new ApiException(StatusCodes.Status409Conflict, "ASSET_VERSION_CONFLICT", "资产已被其他人修改，请刷新后重试。");
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        entity.IsDeleted = true;
        entity.DeletedAtUtc = utcNow;
        entity.DeletedByUserId = actor.UserId;
        entity.RowVersion = Guid.NewGuid();
        entity.UpdatedAtUtc = utcNow;

        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actor.UserId,
                actor.DisplayName,
                "asset.deleted",
                "Asset",
                entity.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["assetCode"] = entity.AssetCode,
                    ["departmentId"] = entity.DepartmentId
                }
            )
        );

        await _dbContext.SaveChangesAsync(ct);
    }
}
