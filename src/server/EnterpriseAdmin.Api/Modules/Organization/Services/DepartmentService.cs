using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Organization.Domain;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.EntityFrameworkCore;


namespace EnterpriseAdmin.Api.Modules.Organization.Services;

public sealed class DepartmentService
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IAuditWriter _auditWriter;
    private readonly TimeProvider _timeProvider;

    public DepartmentService(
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

    public async Task<IReadOnlyList<DepartmentNodeDto>> GetTreeAsync(Guid userId, CancellationToken ct)
    {
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, OrganizationModule.DepartmentsRead), ct);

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
                return Array.Empty<DepartmentNodeDto>();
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
                    Build(d.Id), d.RowVersion.ToString()));
            }
            return nodes;
        }

        return Build(null);
    }

    public async Task<DepartmentNodeDto> CreateAsync(CreateDepartmentCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var request = command.Request;
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, OrganizationModule.DepartmentsManage), ct);

        if (!manageScope.IsCompanyWide
            && (!request.ParentId.HasValue || !manageScope.AllowedDepartmentIds.Contains(request.ParentId.Value)))
        {
            throw ApiException.Forbidden("DEPARTMENT_SCOPE_FORBIDDEN", "无权在所选上级部门下创建部门");
        }

        return await PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var code = request.Code.Trim();
            if (await _dbContext.Departments.AnyAsync(d => d.Code == code, token))
            {
                throw ApiException.Conflict("DEPARTMENT_CODE_EXISTS", "部门编码已存在");
            }

            if (request.ParentId.HasValue)
            {
                var parent = await _dbContext.Departments
                    .AsNoTracking()
                    .FirstOrDefaultAsync(d => d.Id == request.ParentId.Value, token)
                    ?? throw ApiException.BadRequest("PARENT_DEPARTMENT_NOT_FOUND", "上级部门不存在");

                if (!parent.IsActive)
                {
                    throw ApiException.Conflict("PARENT_DEPARTMENT_INACTIVE", "无法在已停用的上级部门下创建子部门");
                }
            }

            var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
            var dept = new Department
            {
                Id = Guid.CreateVersion7(),
                Name = request.Name.Trim(),
                Code = code,
                ParentId = request.ParentId,
                IsActive = true,
                SortOrder = request.SortOrder,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };

            _dbContext.Departments.Add(dept);
            _auditWriter.Stage(
                new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                    userId,
                    actor.DisplayName,
                    "departments.create",
                    "Department",
                    dept.Id.ToString(),
                    "Success",
                    traceId,
                    new Dictionary<string, object?>
                    {
                        ["departmentId"] = dept.Id
                    }
                )
            );
            await _dbContext.SaveChangesAsync(token);

            return new DepartmentNodeDto(dept.Id, dept.Name, dept.Code, dept.ParentId, dept.IsActive, dept.SortOrder, [], dept.RowVersion.ToString());
        }, ct);
    }

    public async Task<DepartmentNodeDto> UpdateAsync(UpdateDepartmentCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var id = command.DepartmentId;
        var request = command.Request;
        var (actor, manageScope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, OrganizationModule.DepartmentsManage), ct);

        Task<DepartmentNodeDto> ApplyUpdateAsync(CancellationToken token) =>
            ExecuteDepartmentUpdateAsync(id, userId, actor.DisplayName, traceId, manageScope, request, token);

        var updated = request.ParentId.IsSpecified || request.IsActive.HasValue
            ? await PostgresRetry.ExecuteSerializableAsync(_dbContext, ApplyUpdateAsync, ct)
            : await ApplyUpdateAsync(ct);

        return updated;
    }

    [AllowUnscopedQuery("Checks active users in target department after DepartmentsManage scope validation")]
    private async Task<DepartmentNodeDto> ExecuteDepartmentUpdateAsync(
        Guid id,
        Guid userId,
        string actorDisplayName,
        string traceId,
        EffectiveDataScope manageScope,
        UpdateDepartmentRequest request,
        CancellationToken ct)
    {
        var dept = await _dbContext.Departments.FirstOrDefaultAsync(d => d.Id == id, ct);
        if (dept is null || (!manageScope.IsCompanyWide && !manageScope.AllowedDepartmentIds.Contains(dept.Id)))
        {
            throw ApiException.NotFound("DEPARTMENT_NOT_FOUND", "部门不存在或无权访问");
        }

        dept.CheckVersion(request.RowVersion);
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

            // Read live hierarchy inside the transaction instead of 5-minute cached AllDepartments to prevent concurrent cycles.
            var parentLookup = await _dbContext.Departments
                .AsNoTracking()
                .Select(d => new { d.Id, d.ParentId })
                .ToDictionaryAsync(d => d.Id, d => d.ParentId, ct);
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

            var hasActivePositions = await _dbContext.Positions.AnyAsync(p => p.DepartmentId == id && p.IsActive, ct);
            if (hasActivePositions)
            {
                throw ApiException.Conflict("DEPARTMENT_HAS_ACTIVE_POSITIONS", "该部门存在启用状态的岗位，请先停用或迁移岗位后再停用部门");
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

        dept.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                userId,
                actorDisplayName,
                "departments.update",
                "Department",
                dept.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["departmentId"] = dept.Id
                }
            )
        );
        await _dbContext.SaveChangesAsync(ct);

        return new DepartmentNodeDto(dept.Id, dept.Name, dept.Code, dept.ParentId, dept.IsActive, dept.SortOrder, [], dept.RowVersion.ToString());
    }
}
