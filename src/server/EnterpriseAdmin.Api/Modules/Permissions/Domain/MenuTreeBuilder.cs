using System.Text.RegularExpressions;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;

namespace EnterpriseAdmin.Api.Modules.Permissions.Domain;

/// <summary>
/// Pure stateless domain logic for menu/button hierarchy validation, tree construction,
/// cascading active-state pruning, and user navigation resolution.
/// </summary>
public static partial class MenuTreeBuilder
{
    private static readonly HashSet<string> ComponentKeys = ModuleCatalog.AllMenus
        .Select(m => m.ComponentKey).OfType<string>().ToHashSet(StringComparer.Ordinal);

    internal static bool IsAvailable(MenuItem item) =>
        (string.IsNullOrEmpty(item.PermissionCode) || PermissionCatalog.AllCodes.Contains(item.PermissionCode))
        && (string.IsNullOrEmpty(item.ComponentKey) || ComponentKeys.Contains(item.ComponentKey));

    internal static bool IsModuleActive(MenuItem item, IReadOnlySet<string>? enabledModules)
    {
        if (enabledModules is null)
        {
            return true;
        }

        var owner = ModuleCatalog.GetOwnerModuleKeyForMenuCode(item.Code)
            ?? (!string.IsNullOrEmpty(item.ComponentKey) ? ModuleCatalog.GetOwnerModuleKeyForComponentKey(item.ComponentKey) : null)
            ?? (!string.IsNullOrEmpty(item.PermissionCode) ? ModuleCatalog.GetOwnerModuleKeyForPermission(item.PermissionCode) : null);

        return owner is null || enabledModules.Contains(owner);
    }

    [GeneratedRegex("^[a-zA-Z0-9._:-]{2,100}$", RegexOptions.Compiled)]
    private static partial Regex CodeRegex();

    public static MenuType ParseMenuType(string rawType)
    {
        if (!Enum.TryParse<MenuType>(rawType, ignoreCase: true, out var parsed)
            || !Enum.IsDefined(parsed))
        {
            throw ApiException.BadRequest("INVALID_MENU_TYPE", $"无效的菜单类型：{rawType}，仅支持 Directory、Menu、Button");
        }

        return parsed;
    }

    public static string NormalizeAndValidateCode(string rawCode)
    {
        var code = rawCode.Trim();
        if (!CodeRegex().IsMatch(code))
        {
            throw ApiException.BadRequest("INVALID_MENU_CODE", "资源编码须为 2-100 位字母、数字、点、下划线、冒号或短横线");
        }

        return code;
    }

    public static string? NormalizeAndValidatePath(MenuType type, string? rawPath)
    {
        if (type == MenuType.Button)
        {
            return null;
        }

        var path = rawPath?.Trim();
        if (string.IsNullOrEmpty(path))
        {
            if (type == MenuType.Menu)
            {
                throw ApiException.BadRequest("MENU_PATH_REQUIRED", "页面菜单必须配置路由路径");
            }

            return null;
        }

        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) || path.StartsWith("/\\", StringComparison.Ordinal) || path.Any(char.IsWhiteSpace))
        {
            throw ApiException.BadRequest("INVALID_MENU_PATH", "路由路径必须是以单个 / 开头的站内相对路径且不能包含空白字符");
        }

        return path;
    }

    public static string? NormalizeAndValidatePermissionCode(string? rawPermissionCode)
    {
        var code = rawPermissionCode?.Trim();
        if (string.IsNullOrEmpty(code))
        {
            return null;
        }

        if (!PermissionCatalog.ByCode.ContainsKey(code))
        {
            throw ApiException.BadRequest("INVALID_PERMISSION_CODE", $"未注册的后端权限码：{code}");
        }

        return code;
    }

    /// <summary>
    /// Validates parent-child type compatibility and existing children compatibility on create/update.
    /// </summary>
    public static void ValidateHierarchy(
        MenuType type,
        MenuItem? parent,
        IReadOnlyCollection<MenuItem>? existingChildren = null)
    {
        switch (type)
        {
            case MenuType.Directory:
                if (parent is not null && parent.Type != MenuType.Directory)
                {
                    throw ApiException.BadRequest("INVALID_MENU_HIERARCHY", "目录节点仅能放置在顶级或其他目录下");
                }
                if (existingChildren is not null && existingChildren.Any(c => c.Type == MenuType.Button))
                {
                    throw ApiException.BadRequest("INVALID_MENU_HIERARCHY", "该节点下存在按钮子节点，无法变更为目录类型");
                }
                break;

            case MenuType.Menu:
                if (parent is not null && parent.Type == MenuType.Button)
                {
                    throw ApiException.BadRequest("INVALID_MENU_HIERARCHY", "页面菜单不能放置在按钮节点下");
                }
                if (existingChildren is not null && existingChildren.Any(c => c.Type == MenuType.Directory))
                {
                    throw ApiException.BadRequest("INVALID_MENU_HIERARCHY", "该节点下存在子目录，无法变更为页面菜单类型");
                }
                break;

            case MenuType.Button:
                if (parent is null || parent.Type != MenuType.Menu)
                {
                    throw ApiException.BadRequest("INVALID_MENU_HIERARCHY", "按钮节点必须归属于某个页面菜单");
                }
                if (existingChildren is { Count: > 0 })
                {
                    throw ApiException.BadRequest("INVALID_MENU_HIERARCHY", "该节点存在子节点，无法变更为按钮类型");
                }
                break;
        }
    }

    /// <summary>
    /// Prevents self-parenting and cyclic parent chains in O(depth).
    /// </summary>
    public static void EnsureNoCycle(
        Guid menuId,
        Guid? newParentId,
        IReadOnlyDictionary<Guid, Guid?> parentLookup)
    {
        if (!newParentId.HasValue)
        {
            return;
        }

        if (newParentId.Value == menuId)
        {
            throw ApiException.BadRequest("MENU_CYCLE_DETECTED", "菜单节点不能将自身设为上级节点");
        }

        var visited = new HashSet<Guid> { menuId };
        Guid? cursor = newParentId;
        while (cursor.HasValue)
        {
            if (!visited.Add(cursor.Value))
            {
                throw ApiException.BadRequest("MENU_CYCLE_DETECTED", "菜单层级存在循环引用");
            }

            parentLookup.TryGetValue(cursor.Value, out cursor);
        }
    }

    /// <summary>
    /// Builds the complete administrative menu/button tree in O(N).
    /// </summary>
    public static IReadOnlyList<MenuTreeNodeDto> BuildAdminTree(IReadOnlyList<MenuItem> allItems)
    {
        if (allItems.Count == 0)
        {
            return [];
        }

        var existingIds = new HashSet<Guid>(allItems.Select(x => x.Id));
        var byParent = allItems
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Code, StringComparer.Ordinal)
            .ToLookup(x => x.ParentId.HasValue && existingIds.Contains(x.ParentId.Value) ? x.ParentId : null);

        var visited = new HashSet<Guid>();

        List<MenuTreeNodeDto> Build(Guid? parentId)
        {
            var list = new List<MenuTreeNodeDto>();
            foreach (var item in byParent[parentId])
            {
                if (!visited.Add(item.Id))
                {
                    continue;
                }

                var supportsDataScope = item.PermissionCode is not null
                    && PermissionCatalog.ByCode.TryGetValue(item.PermissionCode, out var def)
                    && def.SupportsDataScope;

                list.Add(new MenuTreeNodeDto(
                    item.Id,
                    item.ParentId,
                    item.Type.ToString(),
                    item.Code,
                    item.Title,
                    item.Path,
                    item.ComponentKey,
                    item.Icon,
                    item.PermissionCode,
                    supportsDataScope,
                    item.SortOrder,
                    item.IsVisible,
                    item.IsActive,
                    item.IsPublic,
                    item.IsSystemProtected,
                    item.RowVersion.ToString(),
                    Build(item.Id)));
            }

            return list;
        }

        return Build(null);
    }

    /// <summary>
    /// Resolves the authenticated user's dynamic visible menu tree, authorized button codes,
    /// and accessible route metadata in a single O(N) pass with cascading disable and empty-directory pruning.
    /// </summary>
    public static UserNavigationResult BuildUserNavigation(
        IReadOnlyList<MenuItem> allItems,
        IReadOnlySet<Guid> grantedMenuIds,
        IReadOnlySet<string> userPermissionCodes,
        IReadOnlySet<string>? enabledModules = null)
    {
        if (allItems.Count == 0)
        {
            return new UserNavigationResult([], [], []);
        }

        var existingIds = new HashSet<Guid>(allItems.Select(x => x.Id));
        var byParent = allItems
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Code, StringComparer.Ordinal)
            .ToLookup(x => x.ParentId.HasValue && existingIds.Contains(x.ParentId.Value) ? x.ParentId : null);

        var visited = new HashSet<Guid>();
        var buttonCodes = new HashSet<string>(StringComparer.Ordinal);
        var accessibleRoutes = new List<AccessibleRouteDto>();

        bool HasRequiredApiPermission(MenuItem item) =>
            string.IsNullOrEmpty(item.PermissionCode) || userPermissionCodes.Contains(item.PermissionCode);

        UserMenuNodeDto? Visit(MenuItem node, IReadOnlyList<string> ancestorTitles)
        {
            if (!visited.Add(node.Id))
            {
                return null;
            }

            // Cascading disable: inactive node or disabled owning module suppresses its entire subtree
            if (!node.IsActive || !IsAvailable(node) || !IsModuleActive(node, enabledModules))
            {
                return null;
            }

            if (node.Type == MenuType.Directory)
            {
                if (!HasRequiredApiPermission(node))
                {
                    return null;
                }

                var nextAncestors = new List<string>(ancestorTitles.Count + 1);
                nextAncestors.AddRange(ancestorTitles);
                nextAncestors.Add(node.Title);

                var visibleChildren = new List<UserMenuNodeDto>();
                foreach (var child in byParent[node.Id])
                {
                    if (child.Type == MenuType.Button)
                    {
                        continue;
                    }

                    var resolvedChild = Visit(child, nextAncestors);
                    if (resolvedChild is not null)
                    {
                        visibleChildren.Add(resolvedChild);
                    }
                }

                // Prune directories that are hidden or have no visible authorized children
                if (!node.IsVisible || visibleChildren.Count == 0)
                {
                    return null;
                }

                return new UserMenuNodeDto(
                    node.Id,
                    node.Code,
                    node.Type.ToString(),
                    node.Title,
                    node.Path,
                    node.ComponentKey,
                    node.Icon,
                    node.SortOrder,
                    visibleChildren);
            }

            if (node.Type == MenuType.Menu)
            {
                var isAuthorized = HasRequiredApiPermission(node)
                    && (node.IsPublic || grantedMenuIds.Contains(node.Id));

                if (!isAuthorized)
                {
                    return null;
                }

                if (!string.IsNullOrWhiteSpace(node.Path))
                {
                    accessibleRoutes.Add(new AccessibleRouteDto(
                        node.Id,
                        node.Code,
                        node.Path,
                        node.Title,
                        node.ComponentKey,
                        ancestorTitles,
                        node.IsVisible));
                }

                var nextAncestors = new List<string>(ancestorTitles.Count + 1);
                nextAncestors.AddRange(ancestorTitles);
                nextAncestors.Add(node.Title);

                var visibleChildMenus = new List<UserMenuNodeDto>();
                foreach (var child in byParent[node.Id])
                {
                    if (child.Type == MenuType.Button)
                    {
                        if (!visited.Add(child.Id) || !child.IsActive || !IsAvailable(child) || !IsModuleActive(child, enabledModules))
                        {
                            continue;
                        }

                        if (HasRequiredApiPermission(child) && (child.IsPublic || grantedMenuIds.Contains(child.Id)))
                        {
                            buttonCodes.Add(child.Code);
                        }
                    }
                    else if (child.Type == MenuType.Menu)
                    {
                        var resolvedSubMenu = Visit(child, nextAncestors);
                        if (resolvedSubMenu is not null)
                        {
                            visibleChildMenus.Add(resolvedSubMenu);
                        }
                    }
                }

                if (!node.IsVisible)
                {
                    return null;
                }

                return new UserMenuNodeDto(
                    node.Id,
                    node.Code,
                    node.Type.ToString(),
                    node.Title,
                    node.Path,
                    node.ComponentKey,
                    node.Icon,
                    node.SortOrder,
                    visibleChildMenus);
            }

            return null;
        }

        var rootMenus = new List<UserMenuNodeDto>();
        foreach (var root in byParent[null])
        {
            var resolved = Visit(root, []);
            if (resolved is not null)
            {
                rootMenus.Add(resolved);
            }
        }

        var sortedButtons = buttonCodes.OrderBy(c => c, StringComparer.Ordinal).ToList();
        return new UserNavigationResult(rootMenus, sortedButtons, accessibleRoutes);
    }
}
