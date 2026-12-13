using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Permissions.Domain;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace EnterpriseAdmin.Api.Modules.Permissions.Services;

public interface IMenuAuthorizationService
{
    Task<IReadOnlyList<MenuItem>> GetAllMenusAsync(CancellationToken ct);
    Task<UserNavigationResult> GetUserNavigationAsync(
        IReadOnlyList<Guid> roleIds,
        IReadOnlyList<string> userPermissionCodes,
        CancellationToken ct);
    void InvalidateMenuCache();
}

/// <summary>
/// Caches the menu/button resource catalog and resolves user-specific navigation
/// on demand (only invoked by login/me endpoints, adding zero overhead to regular API calls).
/// </summary>
public sealed class MenuAuthorizationService : IMenuAuthorizationService
{
    private const string AllMenusCacheKey = "auth:menu-items:v1";
    private static readonly TimeSpan MenuCacheTtl = TimeSpan.FromMinutes(5);

    private readonly AppDbContext _dbContext;
    private readonly IMemoryCache? _memoryCache;

    public MenuAuthorizationService(AppDbContext dbContext, IMemoryCache? memoryCache = null)
    {
        _dbContext = dbContext;
        _memoryCache = memoryCache;
    }

    public void InvalidateMenuCache()
    {
        _memoryCache?.Remove(AllMenusCacheKey);
    }

    public async Task<IReadOnlyList<MenuItem>> GetAllMenusAsync(CancellationToken ct)
    {
        if (_memoryCache is not null
            && _memoryCache.TryGetValue<IReadOnlyList<MenuItem>>(AllMenusCacheKey, out var cached)
            && cached is not null)
        {
            return cached;
        }

        var items = await _dbContext.MenuItems
            .AsNoTracking()
            .OrderBy(m => m.SortOrder)
            .ThenBy(m => m.Code)
            .ToListAsync(ct);

        _memoryCache?.Set(AllMenusCacheKey, (IReadOnlyList<MenuItem>)items, MenuCacheTtl);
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

        // Query role_menus directly using roleIds already loaded in UserAuthContext (avoids redundant user_roles join)
        var grantedMenuIds = roleIds.Count == 0
            ? []
            : await _dbContext.RoleMenus
                .AsNoTracking()
                .Where(rm => roleIds.Contains(rm.RoleId))
                .Select(rm => rm.MenuItemId)
                .Distinct()
                .ToListAsync(ct);

        var grantedSet = new HashSet<Guid>(grantedMenuIds);
        var permissionSet = new HashSet<string>(userPermissionCodes, StringComparer.Ordinal);

        return MenuTreeBuilder.BuildUserNavigation(allMenus, grantedSet, permissionSet);
    }
}
