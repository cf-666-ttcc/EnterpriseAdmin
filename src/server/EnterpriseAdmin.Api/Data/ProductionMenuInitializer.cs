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
public static class ProductionMenuInitializer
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

    private static readonly IReadOnlyDictionary<string, string[]> BuiltInRoleMenuCodes =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            // SystemAdmin: Org + Permissions + System (no Expenses, no Audit -> strict SoD)
            ["SYSTEMADMIN"] =
            [
                "dir.organization", "menu.departments", "btn.departments.create", "btn.departments.edit", "btn.departments.toggle",
                "menu.users", "btn.users.create", "btn.users.edit", "btn.users.assign_roles", "btn.users.toggle",
                "dir.permissions", "menu.roles", "btn.roles.create", "btn.roles.edit", "btn.roles.grant",
                "menu.menus", "btn.menus.create", "btn.menus.edit", "btn.menus.delete",
                "dir.system", "menu.dictionaries", "btn.dictionaries.manage", "menu.settings", "btn.settings.save"
            ],
            // Employee: Expenses read & create buttons
            ["EMPLOYEE"] =
            [
                "dir.expenses", "menu.expenses", "menu.expenses.detail",
                "btn.expenses.create", "btn.expenses.edit", "btn.expenses.submit", "btn.expenses.withdraw", "btn.expenses.copy"
            ],
            // DeptManager: Expenses read/create + Pending Approval + Departments read
            ["DEPTMANAGER"] =
            [
                "dir.expenses", "menu.expenses", "menu.expenses.detail",
                "btn.expenses.create", "btn.expenses.edit", "btn.expenses.submit", "btn.expenses.withdraw", "btn.expenses.copy",
                "menu.expenses.pending", "btn.expenses.approve", "btn.expenses.reject",
                "dir.organization", "menu.departments"
            ],
            // Finance: Expenses read/export + Departments read
            ["FINANCE"] =
            [
                "dir.expenses", "menu.expenses", "menu.expenses.detail", "btn.expenses.export",
                "dir.organization", "menu.departments"
            ],
            // Auditor: Audit read only
            ["AUDITOR"] = ["menu.audit"]
        };

    public static async Task<InitResult> RunAsync(
        IServiceProvider services,
        ILogger logger,
        bool preview = false,
        CancellationToken ct = default)
    {
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var result = await EnsureMenusAndBuiltInRoleBindingsAsync(db, DateTime.UtcNow, preview, ct);

        if (result.HasConflicts)
        {
            foreach (var conflict in result.Conflicts)
            {
                logger.LogError("Menu initialization conflict [{Code}]: {Reason}", conflict.Code, conflict.Reason);
            }

            logger.LogError(
                "Production menu initialization aborted due to {ConflictCount} conflict(s). No changes were applied.",
                result.Conflicts.Count);
            return result;
        }

        if (preview)
        {
            logger.LogInformation(
                "Production menu initialization PREVIEW (no changes applied): MenusToCreate={MenusCreated}, RoleMenusToCreate={RoleMenusCreated}, MatchedRoles={MatchedRoles}.",
                result.MenusCreated,
                result.RoleMenusCreated,
                string.Join(",", result.MatchedRoles));
        }
        else
        {
            logger.LogInformation(
                "Production menu initialization completed idempotently: MenusCreated={MenusCreated}, RoleMenusCreated={RoleMenusCreated}, MatchedRoles={MatchedRoles}.",
                result.MenusCreated,
                result.RoleMenusCreated,
                string.Join(",", result.MatchedRoles));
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
            if (existingByCode.ContainsKey(spec.Code))
            {
                continue;
            }

            Guid? parentId = spec.ParentCode is null ? null : existingByCode[spec.ParentCode].Id;

            var node = new MenuItem
            {
                Id = Guid.NewGuid(),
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
                    Id = Guid.NewGuid(),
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
}
