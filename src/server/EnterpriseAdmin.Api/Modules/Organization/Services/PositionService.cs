using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Services;

public sealed class PositionService : IPositionOperations
{
    public const string CategoryDictionaryCode = "position_category";

    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly TimeProvider _timeProvider;

    public PositionService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IAuditWriter auditWriter,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _auditWriter = auditWriter;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    [AllowUnscopedQuery("Counts active users per position for positions already filtered by PositionsRead data scope")]
    public async Task<PagedResult<PositionDto>> ListAsync(
        Guid currentUserId,
        int? page,
        int? pageSize,
        Guid? departmentId,
        bool? isActive,
        string? keyword,
        string? sortBy,
        string? sortDir,
        CancellationToken ct,
        string? category = null,
        DateTime? createdFromUtc = null,
        DateTime? createdToUtc = null)
    {
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(currentUserId, OrganizationModule.PositionsRead, ct);
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);

        var ordered = Query(actor, scope, departmentId, isActive, keyword, sortBy, sortDir, category, createdFromUtc, createdToUtc);
        var total = await ordered.CountAsync(ct);

        var rows = await ordered
            .Skip((p - 1) * ps)
            .Take(ps)
            .Select(pos => new
            {
                pos.Id,
                pos.Code,
                pos.Name,
                pos.Description,
                pos.Category,
                pos.DepartmentId,
                DepartmentName = pos.Department != null ? pos.Department.Name : string.Empty,
                pos.SortOrder,
                pos.IsActive,
                pos.RowVersion,
                pos.CreatedAtUtc,
                pos.UpdatedAtUtc
            })
            .ToListAsync(ct);

        if (rows.Count == 0)
        {
            return new PagedResult<PositionDto>([], p, ps, total);
        }

        var ids = rows.Select(r => r.Id).ToList();
        var userCounts = await _dbContext.Users
            .AsNoTracking()
            .Where(u => u.PositionId != null && ids.Contains(u.PositionId.Value) && u.IsActive)
            .GroupBy(u => u.PositionId!.Value)
            .Select(g => new { PositionId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.PositionId, x => x.Count, ct);

        var categoryValues = rows
            .Select(r => r.Category)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var categoryLabels = await LoadCategoryLabelsAsync(categoryValues!, ct);

        var items = rows.Select(r => new PositionDto(
            r.Id,
            r.Code,
            r.Name,
            r.Description,
            r.DepartmentId,
            r.DepartmentName,
            r.SortOrder,
            r.IsActive,
            userCounts.GetValueOrDefault(r.Id),
            r.RowVersion.ToString(),
            r.CreatedAtUtc,
            r.UpdatedAtUtc,
            r.Category,
            r.Category is not null ? categoryLabels.GetValueOrDefault(r.Category) : null)).ToList();

        return new PagedResult<PositionDto>(items, p, ps, total);
    }

    [AllowUnscopedQuery("Counts active users in target position after PositionsRead scope check")]
    public async Task<PositionDto> GetByIdAsync(Guid currentUserId, Guid id, CancellationToken ct)
    {
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(currentUserId, OrganizationModule.PositionsRead, ct);

        var row = await ApplyPositionReadScope(_dbContext.Positions.AsNoTracking(), actor, scope)
            .Where(p => p.Id == id)
            .Select(pos => new
            {
                pos.Id,
                pos.Code,
                pos.Name,
                pos.Description,
                pos.Category,
                pos.DepartmentId,
                DepartmentName = pos.Department != null ? pos.Department.Name : string.Empty,
                pos.SortOrder,
                pos.IsActive,
                pos.RowVersion,
                pos.CreatedAtUtc,
                pos.UpdatedAtUtc
            })
            .FirstOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("POSITION_NOT_FOUND", "岗位不存在或无权访问");

        var activeUserCount = await _dbContext.Users
            .AsNoTracking()
            .CountAsync(u => u.PositionId == id && u.IsActive, ct);

        string? categoryLabel = null;
        if (!string.IsNullOrWhiteSpace(row.Category))
        {
            var labels = await LoadCategoryLabelsAsync([row.Category], ct);
            categoryLabel = labels.GetValueOrDefault(row.Category);
        }

        return new PositionDto(
            row.Id,
            row.Code,
            row.Name,
            row.Description,
            row.DepartmentId,
            row.DepartmentName,
            row.SortOrder,
            row.IsActive,
            activeUserCount,
            row.RowVersion.ToString(),
            row.CreatedAtUtc,
            row.UpdatedAtUtc,
            row.Category,
            categoryLabel);
    }

    public async Task<(Dictionary<string, Guid> Departments, HashSet<string> UsedCodes)> ResolveCodesAsync(
        string[] departments, string[] codes, EffectiveDataScope scope, CancellationToken ct)
    {
        var active = _dbContext.Departments.AsNoTracking().Where(d => d.IsActive && departments.Contains(d.Code));
        if (!scope.IsCompanyWide)
        {
            var allowed = scope.AllowedDepartmentIds.ToArray();
            active = active.Where(d => allowed.Contains(d.Id));
        }
        var map = await active.ToDictionaryAsync(d => d.Code, d => d.Id, ct);
        var used = await _dbContext.Positions.Where(p => codes.Contains(p.Code)).Select(p => p.Code).ToHashSetAsync(ct);
        return (map, used);
    }

    public IQueryable<PositionExportRow> QueryForExport(
        UserAuthContext actor,
        EffectiveDataScope scope,
        Guid? departmentId,
        bool? isActive,
        string? keyword,
        string? sortBy,
        string? sortDir,
        string? category = null,
        DateTime? createdFromUtc = null,
        DateTime? createdToUtc = null) =>
        Query(actor, scope, departmentId, isActive, keyword, sortBy, sortDir, category, createdFromUtc, createdToUtc)
            .Select(p => new PositionExportRow
            {
                Id = p.Id, Code = p.Code, Name = p.Name, Department = p.Department!.Code, SortOrder = p.SortOrder
            });

    Guid IPositionOperations.StageCreation(Guid owner, string actorName, string trace, CreatePositionRequest request) =>
        StageCreation(owner, actorName, trace, request).Id;

    private IQueryable<Position> Query(
        UserAuthContext actor,
        EffectiveDataScope scope,
        Guid? departmentId,
        bool? isActive,
        string? keyword,
        string? sortBy,
        string? sortDir,
        string? category = null,
        DateTime? createdFromUtc = null,
        DateTime? createdToUtc = null)
    {
        var query = ApplyPositionReadScope(_dbContext.Positions.AsNoTracking(), actor, scope);

        if (departmentId.HasValue)
        {
            query = query.Where(pos => pos.DepartmentId == departmentId.Value);
        }

        if (isActive.HasValue)
        {
            query = query.Where(pos => pos.IsActive == isActive.Value);
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = SearchPattern.ContainsLiteral(keyword.Trim());
            query = query.Where(pos => EF.Functions.ILike(pos.Code, kw, "!") || EF.Functions.ILike(pos.Name, kw, "!"));
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            var cat = category.Trim();
            query = query.Where(pos => pos.Category == cat);
        }

        DateTime? fromNormalized = createdFromUtc.HasValue ? NormalizeToUtc(createdFromUtc.Value) : null;
        DateTime? toNormalized = createdToUtc.HasValue ? NormalizeToUtc(createdToUtc.Value) : null;
        if (fromNormalized.HasValue && toNormalized.HasValue && fromNormalized.Value > toNormalized.Value)
        {
            throw ApiException.BadRequest("INVALID_DATE_RANGE", "开始时间不能晚于结束时间");
        }

        if (fromNormalized.HasValue)
        {
            query = query.Where(pos => pos.CreatedAtUtc >= fromNormalized.Value);
        }

        if (toNormalized.HasValue)
        {
            query = query.Where(pos => pos.CreatedAtUtc < toNormalized.Value);
        }

        var desc = string.Equals(sortDir, "desc", StringComparison.OrdinalIgnoreCase);
        return (sortBy?.Trim().ToLowerInvariant()) switch
        {
            "code" => desc ? query.OrderByDescending(x => x.Code).ThenBy(x => x.Id) : query.OrderBy(x => x.Code).ThenBy(x => x.Id),
            "name" => desc ? query.OrderByDescending(x => x.Name).ThenBy(x => x.Id) : query.OrderBy(x => x.Name).ThenBy(x => x.Id),
            "createdatutc" => desc ? query.OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id) : query.OrderBy(x => x.CreatedAtUtc).ThenBy(x => x.Id),
            _ => desc
                ? query.OrderByDescending(x => x.SortOrder).ThenByDescending(x => x.Code).ThenBy(x => x.Id)
                : query.OrderBy(x => x.SortOrder).ThenBy(x => x.Code).ThenBy(x => x.Id)
        };
    }

    private Position StageCreation(Guid currentUserId, string actorName, string traceId, CreatePositionRequest request)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var position = new Position
        {
            Id = Guid.CreateVersion7(),
            Code = request.Code.Trim(),
            Name = request.Name.Trim(),
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            Category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim(),
            DepartmentId = request.DepartmentId,
            SortOrder = request.SortOrder,
            IsActive = true,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };

        _dbContext.Positions.Add(position);
        _auditWriter.Stage(
            currentUserId,
            actorName,
            "positions.create",
            "Position",
            position.Id.ToString(),
            "Success",
            traceId,
            new Dictionary<string, object?>
            {
                ["positionId"] = position.Id,
                ["positionCode"] = position.Code,
                ["departmentId"] = position.DepartmentId
            });
        return position;
    }

    public async Task<PositionDto> CreateAsync(Guid currentUserId, string traceId, CreatePositionRequest request, CancellationToken ct)
    {
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(currentUserId, OrganizationModule.PositionsManage, ct);

        if (!manageScope.IsCompanyWide && !manageScope.AllowedDepartmentIds.Contains(request.DepartmentId))
        {
            throw ApiException.Forbidden("POSITION_DEPARTMENT_SCOPE_FORBIDDEN", "无权在所选部门下创建岗位");
        }

        var code = request.Code.Trim();
        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(code))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "岗位编码不能为空", new Dictionary<string, string[]> { ["code"] = ["岗位编码不能为空"] });
        }
        if (string.IsNullOrWhiteSpace(name))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "岗位名称不能为空", new Dictionary<string, string[]> { ["name"] = ["岗位名称不能为空"] });
        }

        var normalizedCategory = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        if (normalizedCategory is not null && normalizedCategory.Length > 64)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "岗位类别编码不能超过 64 个字符",
                new Dictionary<string, string[]> { ["category"] = ["岗位类别编码不能超过 64 个字符"] });
        }

        return await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var dept = await _dbContext.Departments
                .AsNoTracking()
                .FirstOrDefaultAsync(d => d.Id == request.DepartmentId, token)
                ?? throw ApiException.BadRequest("DEPARTMENT_NOT_FOUND", "所属部门不存在");

            if (!dept.IsActive)
            {
                throw ApiException.Conflict("DEPARTMENT_INACTIVE", "无法在已停用的部门下创建岗位");
            }

            if (await _dbContext.Positions.AsNoTracking().AnyAsync(p => p.Code == code, token))
            {
                throw ApiException.Conflict("POSITION_CODE_EXISTS", $"岗位编码 {code} 已存在");
            }

            string? categoryLabel = null;
            if (normalizedCategory is not null)
            {
                categoryLabel = await RequireActiveCategoryLabelAsync(normalizedCategory, token);
            }

            var position = StageCreation(currentUserId, actor.DisplayName, traceId, request with { Category = normalizedCategory });

            await _dbContext.SaveChangesAsync(token);

            return new PositionDto(
                position.Id,
                position.Code,
                position.Name,
                position.Description,
                position.DepartmentId,
                dept.Name,
                position.SortOrder,
                position.IsActive,
                ActiveUserCount: 0,
                position.RowVersion.ToString(),
                position.CreatedAtUtc,
                position.UpdatedAtUtc,
                position.Category,
                categoryLabel);
        }, ct);
    }

    [AllowUnscopedQuery("Checks global active user count in target position after PositionsManage scope validation")]
    public async Task<PositionDto> UpdateAsync(Guid currentUserId, string traceId, Guid id, UpdatePositionRequest request, CancellationToken ct)
    {
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(currentUserId, OrganizationModule.PositionsManage, ct);

        return await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var position = await _dbContext.Positions
                .Include(p => p.Department)
                .FirstOrDefaultAsync(p => p.Id == id, token);

            if (position is null || (!manageScope.IsCompanyWide && !manageScope.AllowedDepartmentIds.Contains(position.DepartmentId)))
            {
                throw ApiException.NotFound("POSITION_NOT_FOUND", "岗位不存在或无权访问");
            }

            position.CheckVersion(request.RowVersion);

            var activeUserCount = await _dbContext.Users
                .AsNoTracking()
                .CountAsync(u => u.PositionId == id && u.IsActive, token);

            var departmentName = position.Department?.Name ?? string.Empty;
            if (request.DepartmentId.HasValue && request.DepartmentId.Value != position.DepartmentId)
            {
                if (!manageScope.IsCompanyWide && !manageScope.AllowedDepartmentIds.Contains(request.DepartmentId.Value))
                {
                    throw ApiException.Forbidden("POSITION_DEPARTMENT_SCOPE_FORBIDDEN", "无权将岗位移动至数据范围之外的部门");
                }

                if (activeUserCount > 0)
                {
                    throw ApiException.Conflict("POSITION_IN_USE", $"该岗位仍有 {activeUserCount} 名在岗人员，请先调岗后再变更所属部门");
                }

                var targetDept = await _dbContext.Departments
                    .AsNoTracking()
                    .FirstOrDefaultAsync(d => d.Id == request.DepartmentId.Value, token)
                    ?? throw ApiException.BadRequest("DEPARTMENT_NOT_FOUND", "目标部门不存在");

                if ((request.IsActive ?? position.IsActive) && !targetDept.IsActive)
                {
                    throw ApiException.Conflict("DEPARTMENT_INACTIVE", "无法将启用状态的岗位移至已停用的部门");
                }

                position.DepartmentId = targetDept.Id;
                departmentName = targetDept.Name;
            }

            if (request.Code is not null)
            {
                var nextCode = request.Code.Trim();
                if (string.IsNullOrWhiteSpace(nextCode))
                {
                    throw ApiException.BadRequest("VALIDATION_ERROR", "岗位编码不能为空", new Dictionary<string, string[]> { ["code"] = ["岗位编码不能为空"] });
                }

                if (!string.Equals(nextCode, position.Code, StringComparison.Ordinal))
                {
                    var duplicate = await _dbContext.Positions.AsNoTracking().AnyAsync(p => p.Id != id && p.Code == nextCode, token);
                    if (duplicate)
                    {
                        throw ApiException.Conflict("POSITION_CODE_EXISTS", $"岗位编码 {nextCode} 已存在");
                    }
                    position.Code = nextCode;
                }
            }

            if (request.Name is not null)
            {
                var nextName = request.Name.Trim();
                if (string.IsNullOrWhiteSpace(nextName))
                {
                    throw ApiException.BadRequest("VALIDATION_ERROR", "岗位名称不能为空", new Dictionary<string, string[]> { ["name"] = ["岗位名称不能为空"] });
                }
                position.Name = nextName;
            }

            if (request.Description.IsSpecified)
            {
                var trimmedDesc = string.IsNullOrWhiteSpace(request.Description.Value)
                    ? null
                    : request.Description.Value.Trim();
                if (trimmedDesc is not null && trimmedDesc.Length > 300)
                {
                    throw ApiException.BadRequest("VALIDATION_ERROR", "岗位说明不能超过 300 个字符", new Dictionary<string, string[]> { ["description"] = ["岗位说明不能超过 300 个字符"] });
                }
                position.Description = trimmedDesc;
            }

            string? resolvedCategoryLabel = null;
            if (request.Category.IsSpecified)
            {
                var nextCategory = string.IsNullOrWhiteSpace(request.Category.Value)
                    ? null
                    : request.Category.Value.Trim();
                if (nextCategory is not null && nextCategory.Length > 64)
                {
                    throw ApiException.BadRequest("VALIDATION_ERROR", "岗位类别编码不能超过 64 个字符",
                        new Dictionary<string, string[]> { ["category"] = ["岗位类别编码不能超过 64 个字符"] });
                }

                // Only enforce active dictionary item when Category actually changes to a new non-empty value;
                // preserving an unchanged historical/deactivated Category during unrelated edits is allowed.
                if (nextCategory is not null && !string.Equals(nextCategory, position.Category, StringComparison.Ordinal))
                {
                    resolvedCategoryLabel = await RequireActiveCategoryLabelAsync(nextCategory, token);
                }

                position.Category = nextCategory;
            }

            if (request.SortOrder.HasValue)
            {
                position.SortOrder = request.SortOrder.Value;
            }

            var auditAction = "positions.update";
            if (request.IsActive == false && position.IsActive)
            {
                if (activeUserCount > 0)
                {
                    throw ApiException.Conflict("POSITION_IN_USE", $"该岗位仍有 {activeUserCount} 名在岗人员，无法直接停用，请先办理调岗");
                }

                position.IsActive = false;
                auditAction = "positions.disable";
            }
            else if (request.IsActive == true && !position.IsActive)
            {
                var deptActive = await _dbContext.Departments
                    .AsNoTracking()
                    .Where(d => d.Id == position.DepartmentId)
                    .Select(d => d.IsActive)
                    .FirstOrDefaultAsync(token);
                if (!deptActive)
                {
                    throw ApiException.Conflict("DEPARTMENT_INACTIVE", "所属部门已停用，无法启用该岗位");
                }

                position.IsActive = true;
                auditAction = "positions.enable";
            }

            position.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
            _auditWriter.Stage(
                currentUserId,
                actor.DisplayName,
                auditAction,
                "Position",
                position.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["positionId"] = position.Id,
                    ["positionCode"] = position.Code,
                    ["departmentId"] = position.DepartmentId
                });

            await _dbContext.SaveChangesAsync(token);

            if (resolvedCategoryLabel is null && !string.IsNullOrWhiteSpace(position.Category))
            {
                var labels = await LoadCategoryLabelsAsync([position.Category], token);
                resolvedCategoryLabel = labels.GetValueOrDefault(position.Category);
            }

            return new PositionDto(
                position.Id,
                position.Code,
                position.Name,
                position.Description,
                position.DepartmentId,
                departmentName,
                position.SortOrder,
                position.IsActive,
                activeUserCount,
                position.RowVersion.ToString(),
                position.CreatedAtUtc,
                position.UpdatedAtUtc,
                position.Category,
                resolvedCategoryLabel);
        }, ct);
    }

    private async Task<string> RequireActiveCategoryLabelAsync(string categoryValue, CancellationToken ct)
    {
        var label = await _dbContext.DictionaryItems
            .AsNoTracking()
            .Where(i => i.DictionaryType.Code == CategoryDictionaryCode
                && i.DictionaryType.IsActive
                && i.Value == categoryValue
                && i.IsActive)
            .Select(i => i.Label)
            .FirstOrDefaultAsync(ct);

        if (label is null)
        {
            throw ApiException.BadRequest(
                "DICTIONARY_ITEM_INACTIVE",
                $"岗位类别字典项不存在或已停用：{categoryValue}",
                new Dictionary<string, string[]> { ["category"] = ["所选岗位类别不存在或已停用，请选择有效字典项"] });
        }

        return label;
    }

    private async Task<Dictionary<string, string>> LoadCategoryLabelsAsync(string[] values, CancellationToken ct)
    {
        if (values.Length == 0)
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        // Include deactivated dictionary items so historical positions keep readable category labels.
        return await _dbContext.DictionaryItems
            .AsNoTracking()
            .Where(i => i.DictionaryType.Code == CategoryDictionaryCode && values.Contains(i.Value))
            .Select(i => new { i.Value, i.Label })
            .ToDictionaryAsync(x => x.Value, x => x.Label, StringComparer.Ordinal, ct);
    }

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static IQueryable<Position> ApplyPositionReadScope(
        IQueryable<Position> query,
        UserAuthContext actor,
        EffectiveDataScope scope)
    {
        if (scope.IsCompanyWide)
        {
            return query;
        }

        var visibleIds = new HashSet<Guid>(scope.AllowedDepartmentIds);
        if (scope.IncludeSelf && actor.DepartmentId.HasValue)
        {
            visibleIds.Add(actor.DepartmentId.Value);
        }

        if (visibleIds.Count == 0)
        {
            return query.Where(_ => false);
        }

        var idList = visibleIds.ToList();
        return query.Where(p => idList.Contains(p.DepartmentId));
    }
}
