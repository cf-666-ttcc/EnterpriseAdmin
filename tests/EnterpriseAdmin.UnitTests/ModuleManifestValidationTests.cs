using System.Text.Json;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Api.Common.Extensions;
using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.UnitTests;

public sealed class ModuleManifestValidationTests
{
    [Fact]
    public void S2_Announcements_do_not_depend_on_transfers()
    {
        var withoutTransfers = ModuleCatalog.All.Where(m => m.Key != "transfers").ToList();
        Assert.Contains(withoutTransfers, m => m.Key == "announcements");
        Assert.Contains(withoutTransfers, m => m.Key == "logging");
    }

    [Fact]
    public void ModuleCatalog_ExportsValidatedFrontendContract()
    {
        Assert.Empty(ModuleManifestValidator.Validate(ModuleCatalog.All, PermissionCatalog.AllCodes));
        var services = new ServiceCollection().AddEnterpriseAdminModules();
        var modules = ModuleCatalog.All.Select(m => new
        {
            m.Key,
            m.DisplayName,
            m.Version,
            m.IsRequired,
            Dependencies = m.Dependencies ?? []
        }).ToArray();
        var routes = ModuleCatalog.AllMenus.Where(menu => menu.Type == MenuType.Menu)
            .Select(menu => new { menu.Path, menu.ComponentKey, menu.PermissionCode }).ToArray();
        Assert.NotEmpty(routes);
        var jobTypes = ModuleCatalog.All
            .Where(m => m.JobTypes is { Count: > 0 })
            .SelectMany(m => m.JobTypes!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var contract = JsonSerializer.Serialize(
            new { edition = ModuleCatalog.Edition, modules, routes, jobTypes },
            JsonSerializerOptions.Web);
        var contractFileName = ModuleCatalog.Edition == "framework"
            ? "module-contract.framework.json"
            : "module-contract.json";
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, contractFileName), contract);

#if !INCLUDE_EXAMPLE_MODULES
        Assert.Equal("framework", ModuleCatalog.Edition);
        Assert.DoesNotContain(ModuleCatalog.All, m => m.Key is "expenses" or "assets");
        Assert.Equal(
            [
                "announcements.deliver",
                "logging.operations.export",
                "positions.errors",
                "positions.export",
                "positions.import"
            ],
            jobTypes.Order(StringComparer.Ordinal));
#else
        Assert.Equal("full", ModuleCatalog.Edition);
        Assert.Contains(ModuleCatalog.All, m => m.Key == "expenses");
        Assert.Contains(ModuleCatalog.All, m => m.Key == "assets");
#endif
    }

    [Fact]
    public void Validator_DetectsDuplicatePermissionAcrossModules()
    {
        var permission = PermissionCatalog.All[0];
        var errors = ModuleManifestValidator.Validate([
            new("first", "First", [permission], []),
            new("second", "Second", [permission], [])
        ], PermissionCatalog.AllCodes);
        Assert.Contains(errors, e => e.Rule == "PERMISSION_DUPLICATE" && e.Target == permission.Code);
    }

    [Fact]
    public void AllDeclaredManifestsAndJobResultPoliciesAreRegistered()
    {
        var types = typeof(ModuleCatalog).Assembly.GetTypes();
        var declared = types.Select(t => t.GetField("Manifest"))
            .Where(field => field is { IsStatic: true } && field.FieldType == typeof(ModuleManifest))
            .Select(field => Assert.IsType<ModuleManifest>(field!.GetValue(null)));
        Assert.Equal(declared.OrderBy(m => m.Key), ModuleCatalog.All.Where(m => m.Key != "core").OrderBy(m => m.Key));
        var services = new ServiceCollection().AddEnterpriseAdminModules();
        var policies = services.Where(d => d.ServiceType == typeof(IJobResultAccess)).ToArray();
        Assert.All(policies, d => Assert.Equal(ServiceLifetime.Scoped, d.Lifetime));
        Assert.Equal(policies.Length, policies.Select(p => p.ServiceKey).Distinct().Count());
    }

    [Theory]
    [InlineData(null, null, "7")]
    [InlineData("14", null, "14")]
    [InlineData("14", "3", "3")]
    [InlineData("14", "31", "14")]
    [InlineData("14", "invalid", "14")]
    [InlineData("0", null, "1")]
    [InlineData("40", null, "30")]
    public void ExportRetention_ResolvesValidOverrideThenDeploymentThenDefault(string? deployment, string? saved, string expected)
    {
        var configuration = new ConfigurationManager();
        if (deployment is not null)
        {
            configuration["Exports:RetentionDays"] = deployment;
        }
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddEnterpriseAdminModules();
        using var provider = services.BuildServiceProvider();
        var settings = provider.GetRequiredService<SystemSettingValidator>();
        Assert.Equal(expected, settings.Definitions[ExportsOptions.RetentionKey].Resolve(saved));
    }

    [Fact]
    public void PlatformModules_DoNotReferenceExpenseOrAssetImplementations()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EnterpriseAdmin.slnx")))
        {
            directory = directory.Parent;
        }
        Assert.NotNull(directory);
        var api = Path.Combine(directory.FullName, "src", "server", "EnterpriseAdmin.Api");
        foreach (var folder in new[] { "Common", "Modules/Jobs", "Modules/Permissions", "Modules/System", "Modules/Logging", "Modules/Profile", "Modules/Agents" })
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(api, folder), "*.cs", SearchOption.AllDirectories))
            {
                var source = File.ReadAllText(file);
                Assert.DoesNotContain("Modules.Expenses", source);
                Assert.DoesNotContain("Modules.Assets", source);
                Assert.DoesNotContain(".ExpenseRequests", source);
                Assert.DoesNotContain("\"ExpenseExport\"", source);
                Assert.DoesNotContain("\"ExpenseImport\"", source);
            }
        }

        foreach (var coreFile in new[] { "Data/AppDbContext.cs", "Data/SeedData.cs", "Data/ProductionMenuInitializer.cs", "Modules/ModuleManifest.cs" })
        {
            var source = File.ReadAllText(Path.Combine(api, coreFile));
            Assert.DoesNotContain("Modules.Expenses", source);
            Assert.DoesNotContain("Modules.Assets", source);
            Assert.DoesNotContain("ExpenseRequest", source);
            Assert.DoesNotContain("AssetItem", source);
        }
    }

    [Fact]
    public void Validator_DetectsDuplicateResourceCode()
    {
        var manifests = new[]
        {
            new ModuleManifest("m1", "M1", [], [
                new("menu.dup", MenuType.Menu, "A", null, "/a", "DashboardPage", null, null, 1)
            ]),
            new ModuleManifest("m2", "M2", [], [
                new("menu.dup", MenuType.Menu, "B", null, "/b", "DashboardPage", null, null, 2)
            ])
        };

        var errors = ModuleManifestValidator.Validate(manifests, PermissionCatalog.AllCodes);
        Assert.Contains(errors, e => e.Rule == "MENU_CODE_DUPLICATE" && e.Target == "menu.dup");
    }

    [Fact]
    public void Validator_DetectsUnknownPermissionCode()
    {
        var manifests = new[]
        {
            new ModuleManifest("m1", "M1", [new("nonexistent.read", "nonexistent", "read", "Read", false)], [
                new("menu.x", MenuType.Menu, "X", null, "/x", "DashboardPage", null, "nonexistent.write", 1)
            ])
        };

        var errors = ModuleManifestValidator.Validate(manifests, PermissionCatalog.AllCodes);
        Assert.Contains(errors, e => e.Rule == "PERMISSION_NOT_FOUND" && e.Target == "nonexistent.read");
        Assert.Contains(errors, e => e.Rule == "PERMISSION_NOT_FOUND" && e.Target == "menu.x");
    }

    [Fact]
    public void Validator_DetectsParentChildCycle()
    {
        var manifests = new[]
        {
            new ModuleManifest("m1", "M1", [], [
                new("dir.a", MenuType.Directory, "A", "dir.b", null, null, null, null, 1),
                new("dir.b", MenuType.Directory, "B", "dir.a", null, null, null, null, 2)
            ])
        };

        var errors = ModuleManifestValidator.Validate(manifests, PermissionCatalog.AllCodes);
        Assert.Contains(errors, e => e.Rule == "PARENT_CYCLE");
    }

    [Fact]
    public void Validator_DetectsRouteConflict()
    {
        var manifests = new[]
        {
            new ModuleManifest("m1", "M1", [], [
                new("menu.one", MenuType.Menu, "One", null, "/shared", "DashboardPage", null, null, 1),
                new("menu.two", MenuType.Menu, "Two", null, "/SHARED", "DashboardPage", null, null, 2)
            ])
        };

        var errors = ModuleManifestValidator.Validate(manifests, PermissionCatalog.AllCodes);
        Assert.Contains(errors, e => e.Rule == "ROUTE_CONFLICT" && e.Target == "menu.two");
    }

    [Fact]
    public void Validator_DetectsMissingOrUnregisteredFrontendComponentKey()
    {
        var frontendKeys = new HashSet<string>(StringComparer.Ordinal) { "DashboardPage" };
        var manifests = new[]
        {
            new ModuleManifest("m1", "M1", [], [
                new("menu.missing", MenuType.Menu, "Missing", null, "/m1", null, null, null, 1),
                new("menu.unknown", MenuType.Menu, "Unknown", null, "/m2", "GhostPage", null, null, 2)
            ])
        };

        var errors = ModuleManifestValidator.Validate(manifests, PermissionCatalog.AllCodes, frontendKeys);
        Assert.Contains(errors, e => e.Rule == "COMPONENT_KEY_MISSING" && e.Target == "menu.missing");
        Assert.Contains(errors, e => e.Rule == "COMPONENT_KEY_UNREGISTERED" && e.Target == "menu.unknown");
    }

    [Fact]
    public void Validator_DetectsMissingModuleDependency()
    {
        var manifests = new[]
        {
            new ModuleManifest("core", "Core", [], [], IsRequired: true, Dependencies: []),
            new ModuleManifest("feature", "Feature", [], [], Dependencies: ["core", "missing_dep"])
        };

        var errors = ModuleManifestValidator.Validate(manifests, PermissionCatalog.AllCodes);
        Assert.Contains(errors, e => e.Rule == "DEPENDENCY_NOT_FOUND" && e.Target == "feature" && e.Message.Contains("missing_dep"));
    }

    [Fact]
    public void Validator_DetectsCircularModuleDependencyWithFullChain()
    {
        var manifests = new[]
        {
            new ModuleManifest("a", "A", [], [], Dependencies: ["b"]),
            new ModuleManifest("b", "B", [], [], Dependencies: ["c"]),
            new ModuleManifest("c", "C", [], [], Dependencies: ["a"])
        };

        var errors = ModuleManifestValidator.Validate(manifests, PermissionCatalog.AllCodes);
        Assert.Contains(errors, e => e.Rule == "DEPENDENCY_CYCLE" && e.Message.Contains("a -> b -> c -> a"));
    }

    [Fact]
    public void AllNonAuthControllers_MustDeclareValidModuleOwner()
    {
        var validKeys = ModuleCatalog.All.Select(m => m.Key).ToHashSet(StringComparer.Ordinal);
        var controllers = typeof(ModuleCatalog).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(Microsoft.AspNetCore.Mvc.ControllerBase).IsAssignableFrom(t))
            .Where(t => t.Name != "AuthController")
            .ToList();

        Assert.NotEmpty(controllers);
        foreach (var controller in controllers)
        {
            var ownerAttr = controller.GetCustomAttributes(typeof(EnterpriseAdmin.Api.Common.Modules.ModuleOwnerAttribute), inherit: false)
                .OfType<EnterpriseAdmin.Api.Common.Modules.ModuleOwnerAttribute>()
                .SingleOrDefault();
            Assert.NotNull(ownerAttr);
            Assert.Contains(ownerAttr!.ModuleKey, validKeys);
        }
    }

    [Fact]
    public void Validator_DetectsDuplicateAndInvalidAgentManifestDeclarations()
    {
        var manifests = new[]
        {
            new ModuleManifest(
                "m1",
                "M1",
                [],
                [],
                Agent: new ModuleAgentSpec(
                    Tools:
                    [
                        new("dup_tool", "ops", "logging.read"),
                        new("bad_perm_tool", "ops", "unknown.perm")
                    ],
                    BuiltInAgentSlugs: ["dup-agent"],
                    QuickActions:
                    [
                        new("dup.action", "k1", "/a", "dup-agent", "p1", "logging.read"),
                        new("bad.perm.action", "k2", "/b", "dup-agent", "p2", "unknown.action.perm")
                    ])),
            new ModuleManifest(
                "m2",
                "M2",
                [],
                [],
                Agent: new ModuleAgentSpec(
                    Tools: [new("dup_tool", "ops", "logging.read")],
                    BuiltInAgentSlugs: ["dup-agent"],
                    QuickActions: [new("dup.action", "k3", "/c", "dup-agent", "p3", "logging.read")]))
        };

        var errors = ModuleManifestValidator.Validate(manifests, PermissionCatalog.AllCodes);
        Assert.Contains(errors, e => e.Rule == "AGENT_TOOL_NAME_DUPLICATE" && e.Target == "dup_tool");
        Assert.Contains(errors, e => e.Rule == "AGENT_TOOL_PERMISSION_NOT_FOUND" && e.Target == "bad_perm_tool");
        Assert.Contains(errors, e => e.Rule == "AGENT_SLUG_DUPLICATE" && e.Target == "dup-agent");
        Assert.Contains(errors, e => e.Rule == "AGENT_ACTION_CODE_DUPLICATE" && e.Target == "dup.action");
        Assert.Contains(errors, e => e.Rule == "AGENT_ACTION_PERMISSION_NOT_FOUND" && e.Target == "bad.perm.action");
    }

    [Fact]
    public void AgentManifestDeclarations_MatchRegisteredToolCatalogProvidersBidirectionally()
    {
        var services = new ServiceCollection().AddEnterpriseAdminModules();
        var providerTypes = services
            .Where(d => d.ServiceType == typeof(IAgentToolCatalogProvider))
            .Select(d => d.ImplementationType)
            .Where(t => t is not null)
            .Distinct()
            .ToList();

        Assert.NotEmpty(providerTypes);

        var declaredByName = ModuleCatalog.AllAgentTools
            .ToDictionary(x => x.Tool.Name, StringComparer.Ordinal);
        Assert.NotEmpty(declaredByName);

        var catalogByName = new Dictionary<string, AgentToolCatalogItem>(StringComparer.Ordinal);
        foreach (var providerType in providerTypes)
        {
            // Instantiate via RuntimeHelpers.GetUninitializedObject to call static-backed DescribeTools() without DB
            var instance = (IAgentToolCatalogProvider)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(providerType!);
            foreach (var item in instance.DescribeTools())
            {
                Assert.True(catalogByName.TryAdd(item.Name, item), $"Duplicate DI tool catalog entry '{item.Name}'.");
                Assert.Equal(instance.OwnerModuleKey, item.OwnerModuleKey);
            }
        }

        Assert.Equal(
            declaredByName.Keys.Order(StringComparer.Ordinal),
            catalogByName.Keys.Order(StringComparer.Ordinal));

        foreach (var (name, (moduleKey, spec)) in declaredByName)
        {
            var runtimeItem = catalogByName[name];
            Assert.Equal(moduleKey, runtimeItem.OwnerModuleKey);
            Assert.Equal(spec.IsWriteOperation, runtimeItem.IsWriteOperation);
            Assert.Equal(spec.RequiredPermission, runtimeItem.RequiredPermission);
        }
    }
}
