namespace EnterpriseAdmin.Api.Modules.Permissions;

/// <summary>Reviewed separation of duties for production default navigation.</summary>
public static class SodPolicyValidator
{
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
                    "SYSTEMADMIN" => module.Key is "organization" or "permissions" or "system",
                    "AUDITOR" => module.Key == "audit",
                    "EMPLOYEE" => module.Key == "expenses" && menu.PermissionCode is null or "expenses.read" or "expenses.create",
                    "DEPTMANAGER" or "FINANCE" when module.Key == "organization" => menu.PermissionCode is null or "departments.read",
                    "DEPTMANAGER" => module.Key == "expenses" && menu.PermissionCode is null or "expenses.read" or "expenses.create" or "expenses.approve",
                    "FINANCE" => module.Key == "expenses" && menu.PermissionCode is null or "expenses.read" or "expenses.export",
                    _ => false
                };
                if (!allowed) yield return new("SOD_VIOLATION", code, $"{role} cannot receive default menu {code}.");
            }
        }
    }
}
