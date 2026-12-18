using System.ComponentModel;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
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
public sealed class MenuAuthorizationService(
    AppDbContext db,
    AuthCache cache,
    IModuleStateProvider? moduleStates = null) : IMenuAuthorizationService
{
    private (long Generation, List<MenuItem> Items)? _menus;

    public async Task<IReadOnlyList<MenuItem>> GetAllMenusAsync(CancellationToken ct)
    {
        var generation = cache.Version([AuthCache.Menus]);
        if (_menus is { } current && current.Generation == generation) return current.Items;
        var items = await cache.ReadAsync("menus", [AuthCache.Menus], token => db.MenuItems.AsNoTracking()
            .OrderBy(m => m.SortOrder).ThenBy(m => m.Code).ToListAsync(token), ct, AuthCache.MenusRegionKey);
        _menus = (generation, items);
        return items;
    }

    [ImmutableObject(true)]
    private sealed record RoleNavigationAccess(bool IsSystemAdmin, IReadOnlyList<Guid> MenuIds);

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

        var roleNavigation = await cache.ReadAsync(
            $"role-nav:{string.Join(',', roleIds.Order())}",
            [AuthCache.Menus, .. roleIds.Select(AuthCache.Role)],
            async token =>
            {
                var isSystemAdmin = roleIds.Count > 0 && await db.Roles.AsNoTracking()
                    .AnyAsync(
                        r => roleIds.Contains(r.Id)
                            && (r.NormalizedName == ProductionAdminBootstrap.SystemAdminNormalizedRoleName
                                || r.Name == ProductionAdminBootstrap.SystemAdminRoleName),
                        token);
                if (isSystemAdmin)
                {
                    return new RoleNavigationAccess(true, []);
                }

                var menuIds = await db.RoleMenus.AsNoTracking()
                    .Where(rm => roleIds.Contains(rm.RoleId))
                    .Select(rm => rm.MenuItemId)
                    .Distinct()
                    .ToListAsync(token);
                return new RoleNavigationAccess(false, menuIds);
            },
            ct,
            AuthCache.RolesRegionKey);

        HashSet<string>? enabledModuleSet = null;
        if (moduleStates is ModuleStateProvider concrete)
        {
            var snapshots = await concrete.GetAllSnapshotsAsync(ct);
            enabledModuleSet = snapshots
                .Where(kv => kv.Value.Status is ModuleRuntimeStatus.Enabled or ModuleRuntimeStatus.Draining
                    || (kv.Value.Status == ModuleRuntimeStatus.PendingRestart && kv.Value.DesiredStatus == ModuleRuntimeStatus.Disabled))
                .Select(kv => kv.Key)
                .ToHashSet(StringComparer.Ordinal);
        }
        else if (moduleStates is not null)
        {
            var statuses = await moduleStates.GetAllStatusesAsync(ct);
            enabledModuleSet = statuses
                .Where(kv => kv.Value is ModuleRuntimeStatus.Enabled or ModuleRuntimeStatus.Draining)
                .Select(kv => kv.Key)
                .ToHashSet(StringComparer.Ordinal);
        }

        var grantedSet = roleNavigation.IsSystemAdmin
            ? allMenus.Select(m => m.Id).ToHashSet()
            : new HashSet<Guid>(roleNavigation.MenuIds);
        var permissionSet = new HashSet<string>(userPermissionCodes, StringComparer.Ordinal);
        if (roleNavigation.IsSystemAdmin)
        {
            permissionSet.UnionWith(PermissionCatalog.AllCodes);
        }

        return MenuTreeBuilder.BuildUserNavigation(allMenus, grantedSet, permissionSet, enabledModuleSet);
    }
}
