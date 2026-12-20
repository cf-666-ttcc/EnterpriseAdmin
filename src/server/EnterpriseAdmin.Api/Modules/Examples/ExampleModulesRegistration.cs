using EnterpriseAdmin.Api.Modules.Assets;
using EnterpriseAdmin.Api.Modules.Expenses;

namespace EnterpriseAdmin.Api.Modules
{
    public static partial class ModuleCatalog
    {
        static partial void GetEditionName(ref string edition) => edition = "full";

        static partial void CollectOptionalModules(List<ModuleManifest> modules)
        {
            modules.Add(ExpensesModule.Manifest);
            modules.Add(AssetsModule.Manifest);
        }
    }
}

namespace EnterpriseAdmin.Api.Modules.Permissions.Domain
{
    public static partial class SodPolicyValidator
    {
        static partial void EvaluateOptionalBuiltInRoleMenu(
            string role,
            ModuleManifest module,
            ModuleMenuSpec menu,
            ref bool allowed)
        {
            allowed = role switch
            {
                "SYSTEMADMIN" => true,
                "EMPLOYEE" => module.Key == "expenses" && menu.PermissionCode is null or "expenses.read" or "expenses.create",
                "DEPTMANAGER" => module.Key == "expenses" && menu.PermissionCode is null or "expenses.read" or "expenses.create" or "expenses.approve",
                "FINANCE" => module.Key == "expenses" && menu.PermissionCode is null or "expenses.read" or "expenses.export",
                _ => false
            };
        }
    }
}
