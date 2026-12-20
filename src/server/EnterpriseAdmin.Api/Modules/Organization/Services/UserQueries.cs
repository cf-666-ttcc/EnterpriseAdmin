using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Services;

public sealed class UserQueries(
    AppDbContext db,
    UserManager<ApplicationUser> userManager,
    IAuthorizationScopeService authScope,
    IIdentityRoleReader identityRoles,
    TimeProvider? timeProvider = null)
{
    public async Task<PagedResult<UserSummaryDto>> ListAsync(
        UserListQuery queryParams,
        CancellationToken ct)
    {
        var currentUserId = queryParams.CurrentUserId;
        var scope = await authScope.RequirePermissionAndScopeAsync(new PermissionScopeQuery(currentUserId, OrganizationModule.UsersRead), ct);
        var (normalizedPage, normalizedPageSize) = PaginationHelper.Normalize(queryParams.Page, queryParams.PageSize);
        var now = (timeProvider ?? TimeProvider.System).GetUtcNow();

        var query = authScope.ApplyUserScope(
            db.Users.AsNoTracking(),
            currentUserId,
            scope,
            user => user.Id,
            user => user.DepartmentId);

        if (queryParams.DepartmentId.HasValue)
        {
            query = query.Where(u => u.DepartmentId == queryParams.DepartmentId.Value);
        }

        if (queryParams.PositionId.HasValue)
        {
            query = query.Where(u => u.PositionId == queryParams.PositionId.Value);
        }

        if (queryParams.IsActive.HasValue)
        {
            query = query.Where(u => u.IsActive == queryParams.IsActive.Value);
        }

        if (queryParams.IsLockedOut.HasValue)
        {
            query = queryParams.IsLockedOut.Value
                ? query.Where(u => u.LockoutEnd.HasValue && u.LockoutEnd.Value > now)
                : query.Where(u => !u.LockoutEnd.HasValue || u.LockoutEnd.Value <= now);
        }

        if (!string.IsNullOrWhiteSpace(queryParams.Keyword))
        {
            var pattern = SearchPattern.ContainsLiteral(queryParams.Keyword.Trim());
            query = query.Where(u => (u.UserName != null && EF.Functions.ILike(u.UserName, pattern, "!"))
                || EF.Functions.ILike(u.DisplayName, pattern, "!"));
        }

        var total = await query.CountAsync(ct);
        var users = await query
            .OrderBy(u => u.NormalizedUserName)
            .ThenBy(u => u.Id)
            .Skip((normalizedPage - 1) * normalizedPageSize)
            .Take(normalizedPageSize)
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
            return new PagedResult<UserSummaryDto>([], normalizedPage, normalizedPageSize, total);
        }

        var userIds = users.Select(u => u.Id).ToList();
        var roleAssignments = await identityRoles.GetAssignmentsAsync(userIds, orderByRoleName: false, ct);

        var roleLookup = roleAssignments.ToLookup(assignment => assignment.UserId, assignment => assignment.RoleName);
        var items = users.Select(user =>
        {
            var isLockedOut = user.LockoutEnd.HasValue && user.LockoutEnd.Value > now;
            return new UserSummaryDto(
                user.Id,
                user.UserName,
                user.DisplayName,
                user.Email,
                user.DepartmentId,
                user.DepartmentName,
                user.IsActive,
                roleLookup[user.Id].Where(role => !string.IsNullOrEmpty(role)).ToList(),
                user.CreatedAtUtc,
                user.PositionId,
                user.PositionName,
                isLockedOut,
                isLockedOut ? user.LockoutEnd!.Value.UtcDateTime : null,
                user.MustChangePassword,
                user.PasswordChangedAtUtc);
        }).ToList();

        return new PagedResult<UserSummaryDto>(items, normalizedPage, normalizedPageSize, total);
    }

    public async Task<UserSummaryDto> GetByIdAsync(UserByIdQuery query, CancellationToken ct)
    {
        var currentUserId = query.CurrentUserId;
        var scope = await authScope.RequirePermissionAndScopeAsync(new PermissionScopeQuery(currentUserId, OrganizationModule.UsersRead), ct);
        var user = await db.Users
            .AsNoTracking()
            .Include(u => u.Department)
            .Include(u => u.Position)
            .FirstOrDefaultAsync(u => u.Id == query.UserId, ct);

        if (user is null || !scope.CanAccess(currentUserId, user.Id, user.DepartmentId ?? Guid.Empty))
        {
            throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
        }

        var roles = await userManager.GetRolesAsync(user);
        return UserWriteService.MapUser(new UserSummaryMappingInput(
            user, user.Department?.Name, user.Position?.Name, roles, (timeProvider ?? TimeProvider.System).GetUtcNow()));
    }

    public async Task<PagedResult<UserAssignmentHistoryDto>> GetAssignmentHistoryAsync(
        UserAssignmentHistoryCommand filter,
        CancellationToken ct)
    {
        var currentUserId = filter.CurrentUserId;
        var userId = filter.UserId;
        var scope = await authScope.RequirePermissionAndScopeAsync(new PermissionScopeQuery(currentUserId, OrganizationModule.UsersRead), ct);
        var target = await db.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.Id, u.DepartmentId })
            .FirstOrDefaultAsync(ct);

        if (target is null || !scope.CanAccess(currentUserId, target.Id, target.DepartmentId ?? Guid.Empty))
        {
            throw ApiException.NotFound("USER_NOT_FOUND", "用户不存在或无权访问");
        }

        var (normalizedPage, normalizedPageSize) = PaginationHelper.Normalize(filter.Page, filter.PageSize);
        var query = db.UserAssignmentHistory
            .AsNoTracking()
            .Where(history => history.UserId == userId);

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(history => history.CreatedAtUtc)
            .ThenByDescending(history => history.Id)
            .Skip((normalizedPage - 1) * normalizedPageSize)
            .Take(normalizedPageSize)
            .Select(history => new UserAssignmentHistoryDto(
                history.Id,
                history.UserId,
                history.FromDepartmentId,
                history.FromDepartmentName,
                history.ToDepartmentId,
                history.ToDepartmentName,
                history.FromPositionId,
                history.FromPositionName,
                history.ToPositionId,
                history.ToPositionName,
                history.Reason,
                history.OperatorId,
                history.OperatorName,
                history.BatchId,
                history.CreatedAtUtc))
            .ToListAsync(ct);

        return new PagedResult<UserAssignmentHistoryDto>(items, normalizedPage, normalizedPageSize, total);
    }
}
