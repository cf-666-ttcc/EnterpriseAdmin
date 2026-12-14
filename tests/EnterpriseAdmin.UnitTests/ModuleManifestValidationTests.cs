using System.Text.RegularExpressions;
using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;

namespace EnterpriseAdmin.UnitTests;

public sealed class ModuleManifestValidationTests
{
    private static HashSet<string> ReadFrontendRegisteredComponentKeys()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EnterpriseAdmin.sln")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var routesPath = Path.Combine(dir!.FullName, "src", "web", "src", "app", "componentKeys.ts");
        Assert.True(File.Exists(routesPath), $"Frontend componentKeys.ts not found at {routesPath}");

        var content = File.ReadAllText(routesPath);
        var blockMatch = Regex.Match(
            content,
            @"REGISTERED_COMPONENT_KEYS\s*=\s*\[(?<body>[\s\S]*?)\]\s*as const",
            RegexOptions.Multiline);
        Assert.True(blockMatch.Success, "REGISTERED_COMPONENT_KEYS array not found in routes.tsx");

        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in Regex.Matches(blockMatch.Groups["body"].Value, @"'([^']+)'"))
        {
            keys.Add(m.Groups[1].Value);
        }

        Assert.NotEmpty(keys);
        return keys;
    }

    [Fact]
    public void ModuleCatalog_AllManifests_PassAllChecksIncludingFrontendComponentKeys()
    {
        var frontendKeys = ReadFrontendRegisteredComponentKeys();

        var errors = ModuleManifestValidator.Validate(
            ModuleCatalog.All,
            PermissionCatalog.AllCodes,
            frontendKeys);

        Assert.Empty(errors);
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
            new ModuleManifest("m1", "M1", ["nonexistent.read"], [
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
