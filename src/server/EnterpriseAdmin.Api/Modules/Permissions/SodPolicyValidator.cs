namespace EnterpriseAdmin.Api.Modules.Permissions;

/// <summary>Reviewed separation of duties for production default navigation.</summary>
public static partial class SodPolicyValidator
{
    // The grant allowlist is independent of menu visibility. Unloaded modules contribute no codes.
    internal static bool IsOptionalSystemAdminGrant(string module, string code) => module switch
    {
        "transfers" => code is "positions.import" or "positions.export",
        "announcements" => code is "announcements.manage" or "announcements.publish" or "announcements.withdraw" or "announcements.receipts",
        _ => false
    };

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
                    "SYSTEMADMIN" when module.Key is "transfers" or "announcements" =>
                        menu.PermissionCode is { } codeId
                            ? IsOptionalSystemAdminGrant(module.Key, codeId)
                            : code is "menu.announcements",
                    "SYSTEMADMIN" when module.Key == "jobs" =>
                        menu.PermissionCode is null or Jobs.JobsModule.RecurringManage,
                    "SYSTEMADMIN" => module.Key is "organization" or "permissions" or "system",
                    "AUDITOR" => module.Key == "audit",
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
