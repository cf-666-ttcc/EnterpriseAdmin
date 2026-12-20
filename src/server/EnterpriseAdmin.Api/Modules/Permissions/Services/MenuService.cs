using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Domain;
using EnterpriseAdmin.Api.Modules.Permissions.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;


namespace EnterpriseAdmin.Api.Modules.Permissions.Services;

public sealed class MenuService
{
    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IMenuAuthorizationService _menuAuth;
    private readonly IAuditWriter _auditWriter;
    private readonly TimeProvider _timeProvider;

    public MenuService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IMenuAuthorizationService menuAuth,
        IAuditWriter auditWriter,
        TimeProvider? timeProvider = null)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _menuAuth = menuAuth;
        _auditWriter = auditWriter;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<IReadOnlyList<MenuTreeNodeDto>> GetTreeAsync(Guid userId, CancellationToken ct)
    {
        await _authScope.RequireAnyPermissionWithContextAsync(
            new AnyPermissionQuery(userId,
            [PermissionsModule.MenusRead, PermissionsModule.RolesRead]),
            ct);

        var allItems = await _menuAuth.GetAllMenusAsync(ct);
        return MenuTreeBuilder.BuildAdminTree(allItems);
    }

    public async Task<MenuTreeNodeDto> CreateAsync(CreateMenuCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var request = command.Request;
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, PermissionsModule.MenusManage), ct);

        var type = MenuTreeBuilder.ParseMenuType(request.Type);
        var code = MenuTreeBuilder.NormalizeAndValidateCode(request.Code);
        var title = request.Title.Trim();
        if (string.IsNullOrEmpty(title))
        {
            throw ApiException.BadRequest("MENU_TITLE_REQUIRED", "显示名称不能为空");
        }

        var path = MenuTreeBuilder.NormalizeAndValidatePath(type, request.Path);
        var permissionCode = MenuTreeBuilder.NormalizeAndValidatePermissionCode(request.PermissionCode);

        if (await _dbContext.MenuItems.AsNoTracking().AnyAsync(m => m.Code == code, ct))
        {
            throw ApiException.Conflict("MENU_CODE_EXISTS", $"资源编码已存在：{code}");
        }

        MenuItem? parent = null;
        if (request.ParentId.HasValue)
        {
            parent = await _dbContext.MenuItems
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.Id == request.ParentId.Value, ct)
                ?? throw ApiException.BadRequest("PARENT_MENU_NOT_FOUND", "上级菜单节点不存在");
        }

        MenuTreeBuilder.ValidateHierarchy(type, parent);

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var item = new MenuItem
        {
            Id = Guid.CreateVersion7(),
            ParentId = request.ParentId,
            Type = type,
            Code = code,
            Title = title,
            Path = path,
            ComponentKey = type == MenuType.Button ? null : NormalizeOptional(request.ComponentKey),
            Icon = NormalizeOptional(request.Icon),
            PermissionCode = permissionCode,
            SortOrder = request.SortOrder,
            IsVisible = type != MenuType.Button && request.IsVisible,
            IsActive = request.IsActive,
            IsPublic = request.IsPublic,
            IsSystemProtected = false,
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };

        _dbContext.MenuItems.Add(item);
        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                userId,
                actor.DisplayName,
                "menus.create",
                "MenuItem",
                item.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["code"] = item.Code,
                    ["type"] = item.Type.ToString()
                }
            )
        );
        await _dbContext.SaveChangesAsync(ct);

        return MapSingleNode(item);
    }

    public async Task<MenuTreeNodeDto> UpdateAsync(UpdateMenuCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var id = command.MenuId;
        var request = command.Request;
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, PermissionsModule.MenusManage), ct);

        var item = await _dbContext.MenuItems
            .Include(m => m.Children)
            .FirstOrDefaultAsync(m => m.Id == id, ct)
            ?? throw ApiException.NotFound("MENU_NOT_FOUND", "菜单或按钮节点不存在");

        if (!Guid.TryParse(request.RowVersion, out var expectedVersion) || expectedVersion != item.RowVersion)
        {
            throw ApiException.Conflict("MENU_VERSION_CONFLICT", "菜单配置已被其他操作修改，请刷新后重试");
        }

        var nextType = !string.IsNullOrWhiteSpace(request.Type)
            ? MenuTreeBuilder.ParseMenuType(request.Type)
            : item.Type;

        if (item.IsSystemProtected && nextType != item.Type)
        {
            throw ApiException.Forbidden("SYSTEM_MENU_PROTECTED", "受保护的系统核心菜单不可修改节点类型");
        }

        var nextParentId = request.ParentId.IsSpecified ? request.ParentId.Value : item.ParentId;

        if (nextParentId != item.ParentId || nextType != item.Type)
        {
            var allLinks = await _dbContext.MenuItems
                .AsNoTracking()
                .Select(m => new { m.Id, m.ParentId })
                .ToDictionaryAsync(m => m.Id, m => m.ParentId, ct);

            MenuTreeBuilder.EnsureNoCycle(item.Id, nextParentId, allLinks);

            MenuItem? nextParent = null;
            if (nextParentId.HasValue)
            {
                nextParent = await _dbContext.MenuItems
                    .AsNoTracking()
                    .FirstOrDefaultAsync(m => m.Id == nextParentId.Value, ct)
                    ?? throw ApiException.BadRequest("PARENT_MENU_NOT_FOUND", "上级菜单节点不存在");

                if (item.IsSystemProtected && !nextParent.IsActive)
                {
                    throw ApiException.Forbidden("SYSTEM_MENU_PROTECTED", "受保护的系统核心菜单不可移至已停用的上级节点下");
                }
            }

            MenuTreeBuilder.ValidateHierarchy(nextType, nextParent, item.Children.ToList());
            item.ParentId = nextParentId;
            item.Type = nextType;
        }

        if (!string.IsNullOrWhiteSpace(request.Code))
        {
            var nextCode = MenuTreeBuilder.NormalizeAndValidateCode(request.Code);
            if (!string.Equals(nextCode, item.Code, StringComparison.Ordinal))
            {
                if (item.IsSystemProtected)
                {
                    throw ApiException.Forbidden("SYSTEM_MENU_PROTECTED", "受保护的系统核心菜单不可修改资源编码");
                }

                if (await _dbContext.MenuItems.AsNoTracking().AnyAsync(m => m.Code == nextCode && m.Id != item.Id, ct))
                {
                    throw ApiException.Conflict("MENU_CODE_EXISTS", $"资源编码已存在：{nextCode}");
                }

                item.Code = nextCode;
            }
        }

        if (request.Title is not null)
        {
            var nextTitle = request.Title.Trim();
            if (string.IsNullOrEmpty(nextTitle))
            {
                throw ApiException.BadRequest("MENU_TITLE_REQUIRED", "显示名称不能为空");
            }

            item.Title = nextTitle;
        }

        if (item.Type == MenuType.Directory || item.Type == MenuType.Button)
        {
            item.Path = null;
            item.ComponentKey = null;
        }
        else if (request.Path.IsSpecified)
        {
            var nextPath = MenuTreeBuilder.NormalizeAndValidatePath(item.Type, request.Path.Value);
            if (item.IsSystemProtected && !string.Equals(nextPath, item.Path, StringComparison.Ordinal))
            {
                throw ApiException.Forbidden("SYSTEM_MENU_PROTECTED", "受保护的系统核心菜单不可修改路由路径");
            }
            item.Path = nextPath;
        }
        else if (string.IsNullOrWhiteSpace(item.Path))
        {
            throw ApiException.BadRequest("MENU_PATH_REQUIRED", "页面菜单必须配置路由路径");
        }

        if (item.Type == MenuType.Menu && request.ComponentKey.IsSpecified)
        {
            item.ComponentKey = NormalizeOptional(request.ComponentKey.Value);
        }

        if (request.Icon.IsSpecified)
        {
            item.Icon = NormalizeOptional(request.Icon.Value);
        }

        if (request.PermissionCode.IsSpecified)
        {
            var nextPermissionCode = MenuTreeBuilder.NormalizeAndValidatePermissionCode(request.PermissionCode.Value);
            if (item.IsSystemProtected && !string.Equals(nextPermissionCode, item.PermissionCode, StringComparison.Ordinal))
            {
                throw ApiException.Forbidden("SYSTEM_MENU_PROTECTED", "受保护的系统核心菜单不可修改绑定的后端权限码");
            }
            item.PermissionCode = nextPermissionCode;
        }

        if (request.SortOrder.HasValue)
        {
            item.SortOrder = request.SortOrder.Value;
        }

        if (request.IsVisible.HasValue)
        {
            item.IsVisible = item.Type != MenuType.Button && request.IsVisible.Value;
        }
        else if (item.Type == MenuType.Button)
        {
            item.IsVisible = false;
        }

        if (request.IsActive.HasValue)
        {
            if (item.IsSystemProtected && !request.IsActive.Value)
            {
                throw ApiException.Forbidden("SYSTEM_MENU_PROTECTED", "受保护的系统核心菜单不可停用，防止管理入口锁死");
            }

            item.IsActive = request.IsActive.Value;
        }

        if (request.IsPublic.HasValue)
        {
            item.IsPublic = request.IsPublic.Value;
        }

        item.UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime;
        item.RowVersion = Guid.NewGuid();
        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                userId,
                actor.DisplayName,
                "menus.update",
                "MenuItem",
                item.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["code"] = item.Code,
                    ["isActive"] = item.IsActive
                }
            )
        );
        await _dbContext.SaveChangesAsync(ct);

        return MapSingleNode(item);
    }

    public async Task DeleteAsync(DeleteMenuCommand command, CancellationToken ct)
    {
        var userId = command.UserId;
        var traceId = command.TraceId;
        var id = command.MenuId;
        var (actor, _) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, PermissionsModule.MenusManage), ct);

        var item = await _dbContext.MenuItems.FirstOrDefaultAsync(m => m.Id == id, ct)
            ?? throw ApiException.NotFound("MENU_NOT_FOUND", "菜单或按钮节点不存在");

        if (item.IsSystemProtected)
        {
            throw ApiException.Forbidden("SYSTEM_MENU_PROTECTED", "受保护的系统核心菜单不可删除");
        }

        var hasChildren = await _dbContext.MenuItems.AsNoTracking().AnyAsync(m => m.ParentId == id, ct);
        if (hasChildren)
        {
            throw ApiException.Conflict("MENU_HAS_CHILDREN", "该节点下存在子菜单或按钮，请先删除或移出子节点");
        }

        _dbContext.MenuItems.Remove(item);
        _auditWriter.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                userId,
                actor.DisplayName,
                "menus.delete",
                "MenuItem",
                item.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["code"] = item.Code
                }
            )
        );
        await _dbContext.SaveChangesAsync(ct);

    }

    private static string? NormalizeOptional(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    private static MenuTreeNodeDto MapSingleNode(MenuItem item)
    {
        var supportsDataScope = item.PermissionCode is not null
            && PermissionCatalog.ByCode.TryGetValue(item.PermissionCode, out var def)
            && def.SupportsDataScope;

        return new MenuTreeNodeDto(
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
            []);
    }
}
