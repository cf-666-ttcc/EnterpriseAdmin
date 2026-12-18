using System.Globalization;
using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;

namespace EnterpriseAdmin.Api.Modules.Permissions.Services;

internal sealed class AuthUsersCacheRegion : ICacheRegionRegistration
{
    public CacheRegionDescriptor Descriptor { get; } = new(
        Key: AuthCache.UsersRegionKey,
        DisplayName: "用户档案与会话状态",
        ModuleKey: "permissions",
        Tag: "auth:user:*",
        Description: "缓存活跃用户的基础档案、角色成员关系及会话安全戳（SecurityStamp），支撑高并发鉴权零查库。",
        AutoInvalidationNote: "用户资料修改、启停账号、改密、退出或角色分配提交事务后按用户精确失效。",
        SupportsTargetEviction: true,
        TargetKind: "user",
        TargetHint: "输入用户 ID（GUID）精准失效该用户的认证与权限上下文缓存",
        SupportsWarmup: false,
        SupportsPreview: false,
        EvictionWarning: "整域清理将递增授权缓存全局代际号，同步刷新权限域内所有在线用户的鉴权快照。");

    public ValueTask EvictAllAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AuthCache>().InvalidateManuallyAsync();

    public async ValueTask<bool> EvictTargetAsync(IServiceProvider services, string targetId, CancellationToken ct)
    {
        if (!Guid.TryParse(targetId, out var userId))
        {
            return false;
        }

        await services.GetRequiredService<AuthCache>().InvalidateManuallyAsync(
            new HashSet<string>(StringComparer.Ordinal) { AuthCache.User(userId) });
        return true;
    }
}

internal sealed class AuthRolesCacheRegion : ICacheRegionRegistration
{
    public CacheRegionDescriptor Descriptor { get; } = new(
        Key: AuthCache.RolesRegionKey,
        DisplayName: "角色权限与菜单授权",
        ModuleKey: "permissions",
        Tag: "auth:role:*",
        Description: "缓存角色名称、按操作数据范围规则（GrantRule）及角色已授权菜单 ID 集合。",
        AutoInvalidationNote: "角色修改、权限矩阵保存或角色菜单调整提交事务后按角色精确失效。",
        SupportsTargetEviction: true,
        TargetKind: "role",
        TargetHint: "输入角色 ID（GUID）精准失效该角色关联的授权与导航缓存",
        SupportsWarmup: false,
        SupportsPreview: false,
        EvictionWarning: "整域清理将递增授权缓存全局代际号，同步刷新权限域内相关授权快照。");

    public ValueTask EvictAllAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AuthCache>().InvalidateManuallyAsync();

    public async ValueTask<bool> EvictTargetAsync(IServiceProvider services, string targetId, CancellationToken ct)
    {
        if (!Guid.TryParse(targetId, out var roleId))
        {
            return false;
        }

        await services.GetRequiredService<AuthCache>().InvalidateManuallyAsync(
            new HashSet<string>(StringComparer.Ordinal) { AuthCache.Role(roleId) });
        return true;
    }
}

internal sealed class AuthDepartmentsCacheRegion : ICacheRegionRegistration
{
    public CacheRegionDescriptor Descriptor { get; } = new(
        Key: AuthCache.DepartmentsRegionKey,
        DisplayName: "部门组织树快照",
        ModuleKey: "permissions",
        Tag: AuthCache.Departments,
        Description: "全用户共享的部门父子层级只读快照，用于数据范围（本部门及子部门）快速计算。",
        AutoInvalidationNote: "部门新增、编辑、移动层级或启停提交事务后自动失效。",
        SupportsTargetEviction: false,
        SupportsWarmup: true,
        SupportsPreview: true);

    public ValueTask EvictAllAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AuthCache>().InvalidateManuallyAsync(
            new HashSet<string>(StringComparer.Ordinal) { AuthCache.Departments });

    public async ValueTask WarmupAsync(IServiceProvider services, CancellationToken ct)
    {
        var authScope = services.GetRequiredService<AuthorizationScopeService>();
        await authScope.GetDepartmentTreeSnapshotAsync(ct);
    }

    public async Task<CacheRegionPreview?> PreviewAsync(IServiceProvider services, CancellationToken ct)
    {
        var authScope = services.GetRequiredService<AuthorizationScopeService>();
        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var links = await authScope.GetDepartmentTreeSnapshotAsync(ct);

        var parentById = links.ToDictionary(d => d.Id, d => d.ParentId);
        var rootCount = links.Count(d => d.ParentId is null);
        var maxDepth = 0;
        foreach (var link in links)
        {
            var depth = 1;
            var cursor = link.ParentId;
            var guard = 0;
            while (cursor.HasValue && parentById.TryGetValue(cursor.Value, out var next) && guard++ < 64)
            {
                depth++;
                cursor = next;
            }
            if (depth > maxDepth) maxDepth = depth;
        }

        var items = new List<CachePreviewItem>
        {
            new("totalDepartments", "部门节点总数", links.Count.ToString(CultureInfo.InvariantCulture)),
            new("rootDepartments", "顶级部门数", rootCount.ToString(CultureInfo.InvariantCulture)),
            new("maxDepth", "组织树最大层级", maxDepth.ToString(CultureInfo.InvariantCulture)),
        };

        return new CacheRegionPreview(
            Descriptor.Key,
            clock.GetUtcNow().UtcDateTime,
            links.Count,
            $"共 {links.Count} 个部门节点，其中顶级部门 {rootCount} 个，最大深度 {maxDepth} 层。",
            items);
    }
}

internal sealed class AuthMenusCacheRegion : ICacheRegionRegistration
{
    public CacheRegionDescriptor Descriptor { get; } = new(
        Key: AuthCache.MenusRegionKey,
        DisplayName: "菜单与按钮目录",
        ModuleKey: "permissions",
        Tag: AuthCache.Menus,
        Description: "缓存系统全部目录、页面菜单与按钮资源定义，用于侧边栏导航和前端按钮级鉴权。",
        AutoInvalidationNote: "菜单或按钮的新增、编辑、排序或删除提交事务后自动失效。",
        SupportsTargetEviction: false,
        SupportsWarmup: true,
        SupportsPreview: true);

    public ValueTask EvictAllAsync(IServiceProvider services, CancellationToken ct) =>
        services.GetRequiredService<AuthCache>().InvalidateManuallyAsync(
            new HashSet<string>(StringComparer.Ordinal) { AuthCache.Menus });

    public async ValueTask WarmupAsync(IServiceProvider services, CancellationToken ct)
    {
        var menuAuth = services.GetRequiredService<IMenuAuthorizationService>();
        await menuAuth.GetAllMenusAsync(ct);
    }

    public async Task<CacheRegionPreview?> PreviewAsync(IServiceProvider services, CancellationToken ct)
    {
        var menuAuth = services.GetRequiredService<IMenuAuthorizationService>();
        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;
        var menus = await menuAuth.GetAllMenusAsync(ct);

        var dirCount = menus.Count(m => m.Type == MenuType.Directory);
        var pageCount = menus.Count(m => m.Type == MenuType.Menu);
        var buttonCount = menus.Count(m => m.Type == MenuType.Button);

        var items = new List<CachePreviewItem>
        {
            new("directories", "目录节点", dirCount.ToString(CultureInfo.InvariantCulture)),
            new("menus", "页面菜单", pageCount.ToString(CultureInfo.InvariantCulture)),
            new("buttons", "按钮资源", buttonCount.ToString(CultureInfo.InvariantCulture)),
        };

        foreach (var top in menus.Where(m => m.ParentId is null).Take(12))
        {
            items.Add(new CachePreviewItem(
                top.Code,
                top.Title,
                top.Path ?? top.Type.ToString(),
                top.IsVisible ? "Visible" : "Hidden"));
        }

        return new CacheRegionPreview(
            Descriptor.Key,
            clock.GetUtcNow().UtcDateTime,
            menus.Count,
            $"共 {menus.Count} 个导航资源（目录 {dirCount}、页面 {pageCount}、按钮 {buttonCount}）。",
            items);
    }
}
