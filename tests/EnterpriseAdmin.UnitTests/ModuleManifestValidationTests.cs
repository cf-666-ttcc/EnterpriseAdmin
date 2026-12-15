using System.Text.Json;
using EnterpriseAdmin.Api.Common.Extensions;
using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.UnitTests;

public sealed class ModuleManifestValidationTests
{
    [Fact]
    public void ModuleCatalog_ExportsValidatedFrontendContract()
    {
        Assert.Empty(ModuleManifestValidator.Validate(ModuleCatalog.All, PermissionCatalog.AllCodes));
        var services = new ServiceCollection().AddEnterpriseAdminModules();
        var routes = ModuleCatalog.AllMenus.Where(menu => menu.Type == MenuType.Menu)
            .Select(menu => new { menu.Path, menu.ComponentKey, menu.PermissionCode }).ToArray();
        Assert.NotEmpty(routes);
        var jobTypes = services.Where(d => d.ServiceType == typeof(IJobHandler))
            .Select(d => Assert.IsType<string>(d.ServiceKey)).ToArray();
        var contract = JsonSerializer.Serialize(new { routes, jobTypes }, JsonSerializerOptions.Web);
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "module-contract.json"), contract);
    }

    [Fact]
    public void Validator_DetectsDuplicatePermissionAcrossModules()
    {
        var permission = PermissionCatalog.All.First();
        var errors = ModuleManifestValidator.Validate([
            new("first", "First", [permission], []),
            new("second", "Second", [permission], [])
        ], PermissionCatalog.AllCodes);
        Assert.Contains(errors, e => e.Rule == "PERMISSION_DUPLICATE" && e.Target == permission.Code);
    }

    [Fact]
    public void AllDeclaredManifestsAndJobHandlersAreRegistered()
    {
        var types = typeof(ModuleCatalog).Assembly.GetTypes();
        var declared = types.Select(t => t.GetField("Manifest"))
            .Where(field => field is { IsStatic: true } && field.FieldType == typeof(ModuleManifest))
            .Select(field => Assert.IsType<ModuleManifest>(field!.GetValue(null)));
        Assert.Equal(declared.OrderBy(m => m.Key), ModuleCatalog.All.Where(m => m.Key != "core").OrderBy(m => m.Key));
        var services = new ServiceCollection().AddEnterpriseAdminModules();
        var handlers = services.Where(d => d.ServiceType == typeof(IJobHandler)).ToArray();
        Assert.All(handlers, d => Assert.Equal(ServiceLifetime.Scoped, d.Lifetime));
        Assert.Equal(types.Where(t => !t.IsAbstract && typeof(IJobHandler).IsAssignableFrom(t)).OrderBy(t => t.Name),
            handlers.Select(d => d.KeyedImplementationType!).OrderBy(t => t.Name));
        var duplicate = Assert.Throws<InvalidOperationException>(() => services.AddEnterpriseAdminModules());
        Assert.Contains("后台任务类型重复注册", duplicate.Message);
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
        foreach (var folder in new[] { "Common", "Modules/Jobs", "Modules/Permissions", "Modules/System", "Modules/Audit" })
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
}
