using EnterpriseAdmin.Api.Modules.Assets;
using EnterpriseAdmin.Api.Modules.Audit;
using EnterpriseAdmin.Api.Modules.Expenses;
using EnterpriseAdmin.Api.Modules.Jobs;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules;

/// <summary>
/// Thin declarative specification for a module menu/directory/button resource.
/// Backend PermissionCatalog remains the sole authority for API authorization;
/// this manifest only declares navigation/UI resources and references existing permission codes.
/// </summary>
public sealed record ModuleMenuSpec(
    string Code,
    MenuType Type,
    string Title,
    string? ParentCode,
    string? Path,
    string? ComponentKey,
    string? Icon,
    string? PermissionCode,
    int SortOrder,
    bool IsVisible = true,
    bool IsPublic = false,
    bool IsSystemProtected = false,
    bool EnabledInProductionMenuByDefault = true);

/// <summary>
/// Thin static module manifest for onboarding business modules without runtime code loading
/// or dynamic permission fabrication.
/// </summary>
public sealed record ModuleManifest(
    string Key,
    string DisplayName,
    IReadOnlyList<PermissionDefinition> Permissions,
    IReadOnlyList<ModuleMenuSpec> Menus,
    Action<IServiceCollection>? RegisterServices = null,
    Action<ModelBuilder>? ConfigureModel = null,
    IReadOnlyCollection<string>? AuditMetadataKeys = null,
    IReadOnlyDictionary<string, string[]>? BuiltInRoleMenus = null);

public sealed record ManifestValidationError(string Rule, string Target, string Message);

/// <summary>
/// Authoritative registry of all code-registered modules and their default menu specifications.
/// </summary>
public static class ModuleCatalog
{
    public static readonly IReadOnlyList<ModuleManifest> All =
    [
        new(
            Key: "core",
            DisplayName: "核心工作台",
            Permissions: [],
            Menus:
            [
                new("menu.dashboard", MenuType.Menu, "工作台", null, "/", "DashboardPage", "DashboardOutlined", null, 10, IsVisible: true, IsPublic: true),
            ]),
        ExpensesModule.Manifest,
        AuditModule.Manifest,
        OrganizationModule.Manifest,
        PermissionsModule.Manifest,
        SystemModule.Manifest,
        AssetsModule.Manifest,
        JobsModule.Manifest,
    ];

    public static IReadOnlyList<ModuleMenuSpec> AllMenus { get; } =
        All.SelectMany(m => m.Menus).ToList();

    public static IReadOnlyList<ModuleMenuSpec> ProductionDefaultMenus { get; } =
        AllMenus.Where(m => m.EnabledInProductionMenuByDefault).ToList();
}

/// <summary>
/// Validates module manifests for CI gates: duplicate keys/codes, unknown permission codes,
/// parent-child cycles or invalid parents, route path collisions, and unbound frontend ComponentKeys.
/// </summary>
public static class ModuleManifestValidator
{
    public static IReadOnlyList<ManifestValidationError> Validate(
        IEnumerable<ModuleManifest> manifests,
        IReadOnlySet<string> validPermissionCodes,
        IReadOnlySet<string>? registeredFrontendComponentKeys = null)
    {
        var errors = new List<ManifestValidationError>();
        var permissionOwners = new HashSet<string>(StringComparer.Ordinal);
        var seenModuleKeys = new HashSet<string>(StringComparer.Ordinal);
        var menuByCode = new Dictionary<string, ModuleMenuSpec>(StringComparer.Ordinal);
        var pathOwnerByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var manifest in manifests)
        {
            errors.AddRange(SodPolicyValidator.Validate(manifest));
            if (string.IsNullOrWhiteSpace(manifest.Key))
            {
                errors.Add(new("MODULE_KEY_EMPTY", manifest.DisplayName, "Module Key must not be empty."));
            }
            else if (!seenModuleKeys.Add(manifest.Key))
            {
                errors.Add(new("MODULE_KEY_DUPLICATE", manifest.Key, $"Duplicate module key '{manifest.Key}'."));
            }

            foreach (var definition in manifest.Permissions)
            {
                var perm = definition.Code;
                if (!permissionOwners.Add(perm))
                {
                    errors.Add(new("PERMISSION_DUPLICATE", perm, $"Permission '{perm}' is registered more than once."));
                }

                if (!validPermissionCodes.Contains(perm))
                {
                    errors.Add(new("PERMISSION_NOT_FOUND", perm, $"Module '{manifest.Key}' references unknown permission '{perm}'."));
                }
            }

            foreach (var menu in manifest.Menus)
            {
                if (string.IsNullOrWhiteSpace(menu.Code))
                {
                    errors.Add(new("MENU_CODE_EMPTY", manifest.Key, $"Module '{manifest.Key}' contains a menu with empty Code."));
                    continue;
                }

                if (!menuByCode.TryAdd(menu.Code, menu))
                {
                    errors.Add(new("MENU_CODE_DUPLICATE", menu.Code, $"Duplicate menu/resource code '{menu.Code}'."));
                }

                if (!string.IsNullOrWhiteSpace(menu.PermissionCode) &&
                    !validPermissionCodes.Contains(menu.PermissionCode))
                {
                    errors.Add(new("PERMISSION_NOT_FOUND", menu.Code, $"Menu '{menu.Code}' references unknown permission '{menu.PermissionCode}'."));
                }

                if (!string.IsNullOrWhiteSpace(menu.Path))
                {
                    var normalizedPath = menu.Path.Trim();
                    if (pathOwnerByPath.TryGetValue(normalizedPath, out var existingOwner) &&
                        !string.Equals(existingOwner, menu.Code, StringComparison.Ordinal))
                    {
                        errors.Add(new("ROUTE_CONFLICT", menu.Code, $"Route path '{normalizedPath}' conflicts with '{existingOwner}'."));
                    }
                    else
                    {
                        pathOwnerByPath[normalizedPath] = menu.Code;
                    }
                }

                if (menu.Type == MenuType.Menu)
                {
                    if (string.IsNullOrWhiteSpace(menu.ComponentKey))
                    {
                        errors.Add(new("COMPONENT_KEY_MISSING", menu.Code, $"Delivered menu '{menu.Code}' must bind a frontend ComponentKey."));
                    }
                    else if (registeredFrontendComponentKeys is not null &&
                             !registeredFrontendComponentKeys.Contains(menu.ComponentKey))
                    {
                        errors.Add(new("COMPONENT_KEY_UNREGISTERED", menu.Code, $"Menu '{menu.Code}' references unregistered frontend ComponentKey '{menu.ComponentKey}'."));
                    }
                }
            }
        }

        // Validate parent references and detect parent-child cycles
        foreach (var menu in menuByCode.Values)
        {
            if (menu.ParentCode is null)
            {
                continue;
            }

            if (!menuByCode.TryGetValue(menu.ParentCode, out var parent))
            {
                errors.Add(new("PARENT_NOT_FOUND", menu.Code, $"Menu '{menu.Code}' references missing parent '{menu.ParentCode}'."));
                continue;
            }

            if (parent.Type == MenuType.Button)
            {
                errors.Add(new("PARENT_IS_BUTTON", menu.Code, $"Menu '{menu.Code}' cannot have Button '{parent.Code}' as parent."));
            }

            var visited = new HashSet<string>(StringComparer.Ordinal) { menu.Code };
            var cursor = menu.ParentCode;
            while (cursor is not null && menuByCode.TryGetValue(cursor, out var current))
            {
                if (!visited.Add(current.Code))
                {
                    errors.Add(new("PARENT_CYCLE", menu.Code, $"Menu '{menu.Code}' participates in a parent-child cycle."));
                    break;
                }

                cursor = current.ParentCode;
            }
        }

        return errors;
    }
}
