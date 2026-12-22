using EnterpriseAdmin.Api.Modules;

namespace EnterpriseAdmin.Api.Modules.Permissions.Domain;

/// <summary>Reviewed default navigation policy validation for built-in roles.</summary>
public static partial class SodPolicyValidator
{
    internal static bool IsOptionalSystemAdminGrant(string module, string code) => true;

    public static IEnumerable<ManifestValidationError> Validate(ModuleManifest module)
    {
        if (module.BuiltInRoleMenus is null) yield break;
        foreach (var (role, codes) in module.BuiltInRoleMenus)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var code in codes)
            {
                var menu = module.Menus.FirstOrDefault(m => m.Code == code && m.EnabledInProductionMenuByDefault);
                if (menu is null || !seen.Add(code))
                {
                    yield return new("INVALID_ROLE_MENU", code, $"{role} references an invalid or duplicate default menu {code}.");
                    continue;
                }
                var allowed = role switch
                {
                    "SYSTEMADMIN" => true,
                    "AUDITOR" => module.Key == "logging",
                    "DEPTMANAGER" or "FINANCE" when module.Key == "organization" => menu.PermissionCode is null or "departments.read",
                    _ => false
                };
                if (!allowed)
                {
                    EvaluateOptionalBuiltInRoleMenu(role, module, menu, ref allowed);
                }
                if (!allowed) yield return new("SOD_VIOLATION", code, $"{role} cannot receive default menu {code}.");
            }
        }
    }

    static partial void EvaluateOptionalBuiltInRoleMenu(string role, ModuleManifest module, ModuleMenuSpec menu, ref bool allowed);
}
