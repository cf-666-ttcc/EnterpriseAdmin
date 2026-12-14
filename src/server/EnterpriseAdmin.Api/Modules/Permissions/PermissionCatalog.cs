namespace EnterpriseAdmin.Api.Modules.Permissions;

public sealed record PermissionDefinition(
    string Code,
    string Resource,
    string Operation,
    string DisplayName,
    bool SupportsDataScope);

/// <summary>
/// Authoritative code-registered catalog of permission codes.
/// Business pages cannot arbitrarily fabricate permission codes.
/// </summary>
public static class PermissionCatalog
{
    public static readonly IReadOnlyList<PermissionDefinition> All =
        ModuleCatalog.All.SelectMany(module => module.Permissions).ToArray();

    public static readonly IReadOnlyDictionary<string, PermissionDefinition> ByCode =
        All.ToDictionary(p => p.Code, StringComparer.Ordinal);

    public static readonly IReadOnlySet<string> AllCodes =
        new HashSet<string>(All.Select(p => p.Code), StringComparer.Ordinal);
}
