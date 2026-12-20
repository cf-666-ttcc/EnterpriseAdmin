using EnterpriseAdmin.Api.Modules;

namespace EnterpriseAdmin.UnitTests;

public sealed class ModuleRegistrationCatalogTests
{
    [Fact]
    public void Registration_catalog_matches_manifest_catalog_for_current_edition()
    {
        var manifestKeys = ModuleCatalog.All
            .Select(module => module.Key)
            .Order(StringComparer.Ordinal)
            .ToArray();
        var registeredKeys = ModuleRegistrationCatalog.RegisteredModuleKeys
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(manifestKeys, registeredKeys);
    }
}
