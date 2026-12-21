using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Data;

/// <summary>
/// Idempotent production initializer for system menus and reviewed built-in role bindings (`--init-menus`).
/// Supports read-only diff preview (`--preview` / `--dry-run`) and conflict detection before writing.
/// Never creates demo accounts, departments, sample expenses, or custom role grants.
/// </summary>
public static partial class ProductionMenuInitializer
{
    public sealed record MenuConflict(string Code, string Reason);

    public sealed record PlannedMenuAddition(
        string Code,
        MenuType Type,
        string Title,
        string? Path,
        string? ParentCode);

    public sealed record PlannedRoleMenuAddition(
        string NormalizedRoleName,
        string MenuCode);

    public sealed record InitPlan(
        IReadOnlyList<PlannedMenuAddition> MenusToCreate,
        IReadOnlyList<PlannedRoleMenuAddition> RoleMenusToCreate,
        IReadOnlyList<string> MatchedRoles,
        IReadOnlyList<MenuConflict> Conflicts)
    {
        public bool HasConflicts => Conflicts.Count > 0;
    }

    public sealed record InitResult(
        int MenusCreated,
        int RoleMenusCreated,
        IReadOnlyList<string> MatchedRoles,
        IReadOnlyList<MenuConflict> Conflicts,
        bool IsPreview = false)
    {
        public bool HasConflicts => Conflicts.Count > 0;
    }

    private static IReadOnlyList<ModuleMenuSpec> SystemMenuSpecs => ModuleCatalog.ProductionDefaultMenus;

    private static readonly IReadOnlyDictionary<string, string[]> BuiltInRoleMenuCodes = BuildBuiltInRoleMenuCodes();

    private static Dictionary<string, string[]> BuildBuiltInRoleMenuCodes()
    {
        var map = ModuleCatalog.All.Where(m => m.BuiltInRoleMenus is not null)
            .SelectMany(m => m.BuiltInRoleMenus!)
            .GroupBy(pair => pair.Key, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.SelectMany(pair => pair.Value).Distinct(StringComparer.Ordinal).ToArray(),
                StringComparer.Ordinal);

        // SystemAdmin automatically receives all production default menus and buttons across all registered modules.
        map[ProductionAdminBootstrap.SystemAdminNormalizedRoleName] = SystemMenuSpecs
            .Select(m => m.Code)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        return map;
    }

    public static async Task<InitResult> RunAsync(
        IServiceProvider services,
        ILogger logger,
        bool preview = false,
        CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var timeProvider = scope.ServiceProvider.GetService<TimeProvider>() ?? TimeProvider.System;
        var result = await EnsureMenusAndBuiltInRoleBindingsAsync(db, timeProvider.GetUtcNow().UtcDateTime, preview, ct);

        if (result.HasConflicts)
        {
            foreach (var conflict in result.Conflicts)
            {
                LogMenuConflict(logger, conflict.Code, conflict.Reason);
            }

            LogMenuInitAborted(logger, result.Conflicts.Count);
            return result;
        }

        if (logger.IsEnabled(LogLevel.Information))
        {
            var matchedRoles = string.Join(",", result.MatchedRoles);
            if (preview)
            {
                LogMenuInitPreview(logger, result.MenusCreated, result.RoleMenusCreated, matchedRoles);
            }
            else
            {
                LogMenuInitCompleted(logger, result.MenusCreated, result.RoleMenusCreated, matchedRoles);
            }
        }

        return result;
    }

    public static async Task<InitPlan> PlanAsync(
        AppDbContext db,
        CancellationToken ct = default)
    {
        var existingItems = await db.MenuItems.AsNoTracking().ToListAsync(ct);
        var existingByCode = existingItems.ToDictionary(m => m.Code, StringComparer.Ordinal);
        var existingByPath = new Dictionary<string, MenuItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in existingItems)
        {
            if (!string.IsNullOrWhiteSpace(item.Path))
            {
                existingByPath.TryAdd(item.Path.Trim(), item);
            }
        }

        var conflicts = new List<MenuConflict>();
        var menusToCreate = new List<PlannedMenuAddition>();

        foreach (var spec in SystemMenuSpecs)
        {
            if (existingByCode.TryGetValue(spec.Code, out var existing))
            {
                if (existing.Type != spec.Type)
                {
                    conflicts.Add(new MenuConflict(
                        spec.Code,
                        $"Existing menu '{spec.Code}' has type '{existing.Type}', expected '{spec.Type}'."));
                }

                continue;
            }

            if (!string.IsNullOrWhiteSpace(spec.Path) &&
                existingByPath.TryGetValue(spec.Path.Trim(), out var pathOwner) &&
                !string.Equals(pathOwner.Code, spec.Code, StringComparison.Ordinal))
            {
                conflicts.Add(new MenuConflict(
                    spec.Code,
                    $"Route path '{spec.Path}' is already occupied by existing menu '{pathOwner.Code}'."));
            }

            if (spec.ParentCode is not null &&
                existingByCode.TryGetValue(spec.ParentCode, out var existingParent) &&
                existingParent.Type == MenuType.Button)
            {
                conflicts.Add(new MenuConflict(
                    spec.Code,
                    $"Parent menu '{spec.ParentCode}' is a Button and cannot hold child '{spec.Code}'."));
            }

            menusToCreate.Add(new PlannedMenuAddition(
                spec.Code,
                spec.Type,
                spec.Title,
                spec.Path,
                spec.ParentCode));
        }

        var builtInNames = BuiltInRoleMenuCodes.Keys.ToArray();
        var rolesByNormalizedName = await db.Roles
            .AsNoTracking()
            .Where(r => r.NormalizedName != null && builtInNames.Contains(r.NormalizedName))
            .ToDictionaryAsync(r => r.NormalizedName!, r => r.Id, StringComparer.Ordinal, ct);

        var existingRoleMenus = (await db.RoleMenus
            .AsNoTracking()
            .Select(rm => new { rm.RoleId, rm.MenuItemId })
            .ToListAsync(ct))
            .Select(x => (x.RoleId, x.MenuItemId))
            .ToHashSet();

        var matchedRoles = new List<string>();
        var roleMenusToCreate = new List<PlannedRoleMenuAddition>();

        foreach (var (normalizedRoleName, menuCodes) in BuiltInRoleMenuCodes)
        {
            if (!rolesByNormalizedName.TryGetValue(normalizedRoleName, out var roleId))
            {
                continue;
            }

            matchedRoles.Add(normalizedRoleName);
            foreach (var code in menuCodes)
            {
                if (existingByCode.TryGetValue(code, out var existingNode) &&
                    existingRoleMenus.Contains((roleId, existingNode.Id)))
                {
                    continue;
                }

                roleMenusToCreate.Add(new PlannedRoleMenuAddition(normalizedRoleName, code));
            }
        }

        return new InitPlan(menusToCreate, roleMenusToCreate, matchedRoles, conflicts);
    }

    public static async Task<InitResult> EnsureMenusAndBuiltInRoleBindingsAsync(
        AppDbContext db,
        DateTime utcNow,
        bool preview = false,
        CancellationToken ct = default)
    {
        var plan = await PlanAsync(db, ct);
        if (plan.HasConflicts)
        {
            return new InitResult(0, 0, plan.MatchedRoles, plan.Conflicts, preview);
        }

        if (preview)
        {
            return new InitResult(
                plan.MenusToCreate.Count,
                plan.RoleMenusToCreate.Count,
                plan.MatchedRoles,
                plan.Conflicts,
                IsPreview: true);
        }

        if (plan.MenusToCreate.Count == 0 && plan.RoleMenusToCreate.Count == 0)
        {
            return new InitResult(0, 0, plan.MatchedRoles, plan.Conflicts, IsPreview: false);
        }

        var useTransaction = db.Database.IsRelational() && db.Database.CurrentTransaction is null;
        await using var transaction = useTransaction
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        var existingByCode = await db.MenuItems.ToDictionaryAsync(m => m.Code, StringComparer.Ordinal, ct);
        var menusCreated = 0;

        foreach (var spec in SystemMenuSpecs)
        {
            if (existingByCode.TryGetValue(spec.Code, out var existing))
            {
                // Smoothly adopt legacy top-level audit/login_logs into dir.logs when still ungrouped.
                if (existing.ParentId is null
                    && spec.ParentCode is not null
                    && existingByCode.TryGetValue(spec.ParentCode, out var targetParent)
                    && spec.Code is "menu.audit" or "menu.login_logs")
                {
                    existing.ParentId = targetParent.Id;
                    existing.SortOrder = spec.SortOrder;
                    existing.UpdatedAtUtc = utcNow;
                }
                continue;
            }

            Guid? parentId = spec.ParentCode is null ? null : existingByCode[spec.ParentCode].Id;

            var node = new MenuItem
            {
                Id = Guid.CreateVersion7(),
                ParentId = parentId,
                Type = spec.Type,
                Code = spec.Code,
                Title = spec.Title,
                Path = spec.Path,
                ComponentKey = spec.ComponentKey,
                Icon = spec.Icon,
                PermissionCode = spec.PermissionCode,
                SortOrder = spec.SortOrder,
                IsVisible = spec.Type != MenuType.Button && spec.IsVisible,
                IsActive = true,
                IsPublic = spec.IsPublic,
                IsSystemProtected = spec.IsSystemProtected,
                RowVersion = Guid.NewGuid(),
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow
            };
            db.MenuItems.Add(node);
            existingByCode[spec.Code] = node;
            menusCreated++;
        }

        // Save new MenuItems before linking RoleMenus so FK references are consistent
        await db.SaveChangesAsync(ct);

        var builtInNames = BuiltInRoleMenuCodes.Keys.ToArray();
        var rolesByNormalizedName = await db.Roles
            .AsNoTracking()
            .Where(r => r.NormalizedName != null && builtInNames.Contains(r.NormalizedName))
            .ToDictionaryAsync(r => r.NormalizedName!, r => r.Id, StringComparer.Ordinal, ct);

        var existingRoleMenus = (await db.RoleMenus
            .AsNoTracking()
            .Select(rm => new { rm.RoleId, rm.MenuItemId })
            .ToListAsync(ct))
            .Select(x => (x.RoleId, x.MenuItemId))
            .ToHashSet();

        var roleMenusCreated = 0;
        foreach (var addition in plan.RoleMenusToCreate)
        {
            if (!rolesByNormalizedName.TryGetValue(addition.NormalizedRoleName, out var roleId))
            {
                continue;
            }

            var node = existingByCode[addition.MenuCode];
            if (existingRoleMenus.Add((roleId, node.Id)))
            {
                db.RoleMenus.Add(new RoleMenu
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = roleId,
                    MenuItemId = node.Id
                });
                roleMenusCreated++;
            }
        }

        await db.SaveChangesAsync(ct);

        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        return new InitResult(menusCreated, roleMenusCreated, plan.MatchedRoles, plan.Conflicts, IsPreview: false);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Menu initialization conflict [{Code}]: {Reason}")]
    private static partial void LogMenuConflict(ILogger logger, string code, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Production menu initialization aborted due to {ConflictCount} conflict(s). No changes were applied.")]
    private static partial void LogMenuInitAborted(ILogger logger, int conflictCount);

    [LoggerMessage(Level = LogLevel.Information, Message = "Production menu initialization PREVIEW (no changes applied): MenusToCreate={MenusCreated}, RoleMenusToCreate={RoleMenusCreated}, MatchedRoles={MatchedRoles}.")]
    private static partial void LogMenuInitPreview(ILogger logger, int menusCreated, int roleMenusCreated, string matchedRoles);

    [LoggerMessage(Level = LogLevel.Information, Message = "Production menu initialization completed idempotently: MenusCreated={MenusCreated}, RoleMenusToCreate={RoleMenusCreated}, MatchedRoles={MatchedRoles}.")]
    private static partial void LogMenuInitCompleted(ILogger logger, int menusCreated, int roleMenusCreated, string matchedRoles);
}
