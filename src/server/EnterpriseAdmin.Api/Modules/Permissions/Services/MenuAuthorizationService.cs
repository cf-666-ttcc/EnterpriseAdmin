using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Permissions.Domain;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Permissions.Services;

public interface IMenuAuthorizationService
{
    Task<IReadOnlyList<MenuItem>> GetAllMenusAsync(CancellationToken ct);
    Task<UserNavigationResult> GetUserNavigationAsync(
        IReadOnlyList<Guid> roleIds,
        IReadOnlyList<string> userPermissionCodes,
        CancellationToken ct);
}

/// <summary>
/// Caches the menu/button resource catalog and resolves user-specific navigation
/// on demand (only invoked by login/me endpoints, adding zero overhead to regular API calls).
/// </summary>
public sealed class MenuAuthorizationService(AppDbContext db, AuthCache cache) : IMenuAuthorizationService
{
    private (long Generation, List<MenuItem> Items)? _menus;

    public async Task<IReadOnlyList<MenuItem>> GetAllMenusAsync(CancellationToken ct)
    {
        var generation = cache.Version([AuthCache.Menus]);
        if (_menus is { } current && current.Generation == generation) return current.Items;
        var items = await cache.ReadAsync("menus", [AuthCache.Menus], token => db.MenuItems.AsNoTracking()
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Code).ToListAsync(token), ct);
        _menus = (generation, items);
        return items;
    }

    public async Task<UserNavigationResult> GetUserNavigationAsync(
        IReadOnlyList<Guid> roleIds,
        IReadOnlyList<string> userPermissionCodes,
        CancellationToken ct)
    {
        var allMenus = await GetAllMenusAsync(ct);
        if (allMenus.Count == 0)
        {
            return new UserNavigationResult([], [], []);
        }

        var grantedMenuIds = await cache.ReadAsync($"roles:{string.Join(',', roleIds.Order())}",
            [AuthCache.Menus, .. roleIds.Select(AuthCache.Role)],
            token => db.RoleMenus.AsNoTracking().Where(rm => roleIds.Contains(rm.RoleId))
                .Select(rm => rm.MenuItemId).Distinct().ToListAsync(token), ct);

        var grantedSet = new HashSet<Guid>(grantedMenuIds);
        var permissionSet = new HashSet<string>(userPermissionCodes, StringComparer.Ordinal);

        return MenuTreeBuilder.BuildUserNavigation(allMenus, grantedSet, permissionSet);
    }
}
