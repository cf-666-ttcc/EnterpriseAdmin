using EnterpriseAdmin.Api.Modules.Agents;
using EnterpriseAdmin.Api.Modules.Files;
using EnterpriseAdmin.Api.Modules.Jobs;
using EnterpriseAdmin.Api.Modules.Logging;
using EnterpriseAdmin.Api.Modules.Monitoring;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Profile;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Domain;
using EnterpriseAdmin.Api.Modules.System;
using EnterpriseAdmin.Api.Common.Authorization;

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
/// Declarative specification of a single permission-aware AI tool contributed by a module.
/// Used for CI manifest validation, F14 module disable impact preview, and module-level AI policy governance.
/// </summary>
public sealed record ModuleAgentToolSpec(
    string Name,
    string Category,
    string? RequiredPermission,
    bool IsWriteOperation = false,
    string? Description = null);

/// <summary>
/// Declarative specification of a quick AI Copilot action exposed on a module's routes.
/// </summary>
public sealed record ModuleAgentActionSpec(
    string Code,
    string TitleKey,
    string TargetRoutePattern,
    string DefaultAgentSlug,
    string PromptTemplate,
    string? RequiredPermission = null,
    bool AutoSend = false);

/// <summary>
/// Declarative AI capability manifest contributed by a module without coupling to AgentsModule.
/// </summary>
public sealed record ModuleAgentSpec(
    IReadOnlyList<ModuleAgentToolSpec>? Tools = null,
    IReadOnlyList<string>? BuiltInAgentSlugs = null,
    IReadOnlyList<ModuleAgentActionSpec>? QuickActions = null,
    string? DefaultAgentSlug = null,
    bool EnabledByDefault = true,
    bool AllowReadToolsByDefault = true,
    bool AllowWriteToolsByDefault = false,
    bool EnableCopilotEntryByDefault = true,
    string? DefaultPromptGuidance = null);

/// <summary>
/// Thin static module manifest for onboarding business modules without runtime code loading
/// or dynamic permission fabrication.
/// </summary>
public sealed record ModuleManifest(
    string Key,
    string DisplayName,
    IReadOnlyList<PermissionDefinition> Permissions,
    IReadOnlyList<ModuleMenuSpec> Menus,
    IReadOnlyCollection<string>? AuditMetadataKeys = null,
    IReadOnlyDictionary<string, string[]>? BuiltInRoleMenus = null,
    string Version = "1.0.0",
    bool IsRequired = false,
    IReadOnlyList<string>? Dependencies = null,
    bool RequiresRestart = false,
    IReadOnlyList<string>? JobTypes = null,
    IReadOnlyList<string>? WorkbenchCardKeys = null,
    ModuleAgentSpec? Agent = null);

public sealed record ManifestValidationError(string Rule, string Target, string Message);

/// <summary>
/// Authoritative registry of all code-registered modules and their default menu specifications.
/// Optional / example modules hook in at compile time via <see cref="CollectOptionalModules"/>.
/// </summary>
public static partial class ModuleCatalog
{
    public static string Edition { get; } = ResolveEdition();

    public static readonly IReadOnlyList<ModuleManifest> All = BuildCatalog();

    public static IReadOnlyList<ModuleMenuSpec> AllMenus { get; } =
        All.SelectMany(m => m.Menus).ToList();

    public static IReadOnlyList<ModuleMenuSpec> ProductionDefaultMenus { get; } =
        AllMenus.Where(m => m.EnabledInProductionMenuByDefault).ToList();

    private static readonly Dictionary<string, string> JobTypeOwners = All
        .Where(m => m.JobTypes is { Count: > 0 })
        .SelectMany(m => m.JobTypes!.Select(jobType => (jobType, m.Key)))
        .ToDictionary(x => x.jobType, x => x.Key, StringComparer.Ordinal);

    private static readonly Dictionary<string, string> MenuCodeOwners = All
        .SelectMany(m => m.Menus.Select(menu => (menu.Code, m.Key)))
        .ToDictionary(x => x.Code, x => x.Key, StringComparer.Ordinal);

    private static readonly Dictionary<string, string> ComponentKeyOwners = All
        .SelectMany(m => m.Menus.Where(menu => !string.IsNullOrWhiteSpace(menu.ComponentKey))
            .Select(menu => (menu.ComponentKey!, m.Key)))
        .GroupBy(x => x.Item1, StringComparer.Ordinal)
        .ToDictionary(g => g.Key, g => g.First().Key, StringComparer.Ordinal);

    private static readonly Dictionary<string, string> PermissionOwners = All
        .SelectMany(m => m.Permissions.Select(p => (p.Code, m.Key)))
        .ToDictionary(x => x.Code, x => x.Key, StringComparer.Ordinal);

    private static readonly Dictionary<string, string> AgentToolOwners = All
        .Where(m => m.Agent?.Tools is { Count: > 0 })
        .SelectMany(m => m.Agent!.Tools!.Select(tool => (tool.Name, m.Key)))
        .ToDictionary(x => x.Name, x => x.Key, StringComparer.Ordinal);

    public static IReadOnlyList<(string ModuleKey, ModuleAgentToolSpec Tool)> AllAgentTools { get; } =
        All.Where(m => m.Agent?.Tools is { Count: > 0 })
            .SelectMany(m => m.Agent!.Tools!.Select(tool => (m.Key, tool)))
            .ToList();

    public static IReadOnlyList<(string ModuleKey, ModuleAgentActionSpec Action)> AllAgentActions { get; } =
        All.Where(m => m.Agent?.QuickActions is { Count: > 0 })
            .SelectMany(m => m.Agent!.QuickActions!.Select(action => (m.Key, action)))
            .ToList();

    public static string? GetOwnerModuleKeyForAgentTool(string toolName) =>
        AgentToolOwners.TryGetValue(toolName, out var owner) ? owner : null;

    public static string? GetOwnerModuleKeyForJobType(string jobType) =>
        JobTypeOwners.TryGetValue(jobType, out var owner) ? owner : null;

    public static string? GetOwnerModuleKeyForMenuCode(string menuCode) =>
        MenuCodeOwners.TryGetValue(menuCode, out var owner) ? owner : null;

    public static string? GetOwnerModuleKeyForComponentKey(string componentKey) =>
        ComponentKeyOwners.TryGetValue(componentKey, out var owner) ? owner : null;

    public static string? GetOwnerModuleKeyForPermission(string permissionCode) =>
        PermissionOwners.TryGetValue(permissionCode, out var owner) ? owner : null;

    public static IReadOnlyList<string> GetJobTypesForModules(IEnumerable<string> moduleKeys)
    {
        var keySet = moduleKeys.ToHashSet(StringComparer.Ordinal);
        return All
            .Where(m => keySet.Contains(m.Key) && m.JobTypes is { Count: > 0 })
            .SelectMany(m => m.JobTypes!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static string ResolveEdition()
    {
        var edition = "framework";
        GetEditionName(ref edition);
        return edition;
    }

    private static List<ModuleManifest> BuildCatalog()
    {
        var modules = new List<ModuleManifest>
        {
            new(
                Key: "core",
                DisplayName: "核心工作台",
                Permissions: [],
                Menus:
                [
                    new("menu.dashboard", MenuType.Menu, "工作台", null, "/", "DashboardPage", "DashboardOutlined", null, 10, IsVisible: true, IsPublic: true),
                ],
                IsRequired: true,
                Dependencies: []),
            LoggingModule.Manifest,
            OrganizationModule.Manifest,
            PermissionsModule.Manifest,
            SystemModule.Manifest,
            JobsModule.Manifest,
            FilesModule.Manifest,
            Transfers.TransfersModule.Manifest,
            Announcements.AnnouncementsModule.Manifest,
            ProfileModule.Manifest,
            MonitoringModule.Manifest,
            AgentsModule.Manifest,
        };
        CollectOptionalModules(modules);
        return modules;
    }

    static partial void GetEditionName(ref string edition);
    static partial void CollectOptionalModules(List<ModuleManifest> modules);
}

/// <summary>
/// Validates module manifests for CI gates: duplicate keys/codes, unknown permission codes,
/// missing or cyclic module dependencies, parent-child cycles or invalid parents,
/// route path collisions, and unbound frontend ComponentKeys.
/// </summary>
public static class ModuleManifestValidator
{
    public static IReadOnlyList<ManifestValidationError> Validate(
        IEnumerable<ModuleManifest> manifests,
        IReadOnlySet<string> validPermissionCodes,
        IReadOnlySet<string>? registeredFrontendComponentKeys = null)
    {
        var manifestList = manifests.ToList();
        var errors = new List<ManifestValidationError>();
        var permissionOwners = new HashSet<string>(StringComparer.Ordinal);
        var seenModuleKeys = new HashSet<string>(StringComparer.Ordinal);
        var modulesByKey = new Dictionary<string, ModuleManifest>(StringComparer.Ordinal);
        var menuByCode = new Dictionary<string, ModuleMenuSpec>(StringComparer.Ordinal);
        var pathOwnerByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var agentToolOwners = new HashSet<string>(StringComparer.Ordinal);
        var agentSlugOwners = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var agentActionOwners = new HashSet<string>(StringComparer.Ordinal);

        foreach (var manifest in manifestList)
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
            else
            {
                modulesByKey[manifest.Key] = manifest;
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

            if (manifest.Agent is not null)
            {
                foreach (var tool in manifest.Agent.Tools ?? [])
                {
                    if (string.IsNullOrWhiteSpace(tool.Name))
                    {
                        errors.Add(new("AGENT_TOOL_NAME_EMPTY", manifest.Key, $"Module '{manifest.Key}' declares an agent tool with empty Name."));
                        continue;
                    }

                    if (!agentToolOwners.Add(tool.Name))
                    {
                        errors.Add(new("AGENT_TOOL_NAME_DUPLICATE", tool.Name, $"Agent tool '{tool.Name}' is declared by more than one module."));
                    }

                    if (!string.IsNullOrWhiteSpace(tool.RequiredPermission) &&
                        !validPermissionCodes.Contains(tool.RequiredPermission))
                    {
                        errors.Add(new("AGENT_TOOL_PERMISSION_NOT_FOUND", tool.Name, $"Agent tool '{tool.Name}' in module '{manifest.Key}' references unknown permission '{tool.RequiredPermission}'."));
                    }
                }

                foreach (var slug in manifest.Agent.BuiltInAgentSlugs ?? [])
                {
                    if (!string.IsNullOrWhiteSpace(slug) && !agentSlugOwners.Add(slug))
                    {
                        errors.Add(new("AGENT_SLUG_DUPLICATE", slug, $"Built-in agent slug '{slug}' is declared by more than one module."));
                    }
                }

                foreach (var action in manifest.Agent.QuickActions ?? [])
                {
                    if (string.IsNullOrWhiteSpace(action.Code))
                    {
                        errors.Add(new("AGENT_ACTION_CODE_EMPTY", manifest.Key, $"Module '{manifest.Key}' declares an agent quick action with empty Code."));
                        continue;
                    }

                    if (!agentActionOwners.Add(action.Code))
                    {
                        errors.Add(new("AGENT_ACTION_CODE_DUPLICATE", action.Code, $"Agent quick action '{action.Code}' is declared by more than one module."));
                    }

                    if (!string.IsNullOrWhiteSpace(action.RequiredPermission) &&
                        !validPermissionCodes.Contains(action.RequiredPermission))
                    {
                        errors.Add(new("AGENT_ACTION_PERMISSION_NOT_FOUND", action.Code, $"Agent quick action '{action.Code}' in module '{manifest.Key}' references unknown permission '{action.RequiredPermission}'."));
                    }
                }
            }
        }

        // Validate module dependencies (missing dependencies and full cycle chains)
        var cycleReported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var manifest in modulesByKey.Values)
        {
            if (manifest.Dependencies is null)
            {
                continue;
            }

            foreach (var dep in manifest.Dependencies)
            {
                if (string.IsNullOrWhiteSpace(dep) || !modulesByKey.ContainsKey(dep))
                {
                    errors.Add(new(
                        "DEPENDENCY_NOT_FOUND",
                        manifest.Key,
                        $"Module '{manifest.Key}' depends on missing module '{dep}'."));
                }
            }
        }

        var visitState = new Dictionary<string, int>(StringComparer.Ordinal); // 0=unvisited, 1=visiting, 2=done
        var stack = new List<string>();
        void DetectCycle(string key)
        {
            visitState[key] = 1;
            stack.Add(key);
            if (modulesByKey.TryGetValue(key, out var current) && current.Dependencies is not null)
            {
                foreach (var dep in current.Dependencies)
                {
                    if (!modulesByKey.ContainsKey(dep))
                    {
                        continue;
                    }

                    var state = visitState.GetValueOrDefault(dep);
                    if (state == 1)
                    {
                        var startIdx = stack.IndexOf(dep);
                        var chain = string.Join(" -> ", stack.Skip(startIdx).Append(dep));
                        if (cycleReported.Add(chain))
                        {
                            errors.Add(new(
                                "DEPENDENCY_CYCLE",
                                dep,
                                $"Circular module dependency detected: {chain}."));
                        }
                    }
                    else if (state == 0)
                    {
                        DetectCycle(dep);
                    }
                }
            }

            stack.RemoveAt(stack.Count - 1);
            visitState[key] = 2;
        }

        foreach (var key in modulesByKey.Keys)
        {
            if (visitState.GetValueOrDefault(key) == 0)
            {
                DetectCycle(key);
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
