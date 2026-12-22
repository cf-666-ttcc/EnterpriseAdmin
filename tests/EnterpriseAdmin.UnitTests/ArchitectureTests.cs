using System.Text.RegularExpressions;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Profile.Domain;
using EnterpriseAdmin.Api.Modules.System.Application;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.EntityFrameworkCore;
using NetArchTest.Rules;

namespace EnterpriseAdmin.UnitTests;

public sealed partial class ArchitectureTests
{
    [Fact]
    public void S2_Public_services_do_not_own_business_rules()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "server", "EnterpriseAdmin.Api", "Modules");
        foreach (var file in Directory.GetFiles(Path.Combine(root, "Jobs"), "*.cs", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(file);
            foreach (var literal in new[] { "announcement:", "positions.import", "TransferBatch", "positions-csv", "\"announcement\"", "\"CSV_" })
                Assert.DoesNotContain(literal, source);
        }
        foreach (var module in new[] { "Announcements", "Transfers" })
        {
            var dir = Path.Combine(root, module);
            foreach (var file in Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                var source = File.ReadAllText(file);
                foreach (var dependency in new[] { "db.Files", "db.FileLinks", "db.Notifications", "FilesController." })
                    Assert.DoesNotContain(dependency, source);
            }
        }
    }

    [Theory]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.System(\..*)?$", "EnterpriseAdmin.Api.Modules.Announcements")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.System(\..*)?$", "EnterpriseAdmin.Api.Modules.Jobs")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.Organization(\..*)?$", "EnterpriseAdmin.Api.Modules.System")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.Announcements(\..*)?$", "EnterpriseAdmin.Api.Modules.System.Services")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.(Announcements|Transfers)(\..*)?$", "EnterpriseAdmin.Api.Modules.Jobs.Controllers")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.Transfers(\..*)?$", "EnterpriseAdmin.Api.Modules.Organization.Services")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.(Auth|Permissions)(\..*)?$", "EnterpriseAdmin.Api.Modules.ModuleManagement.Services")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.(Announcements|Transfers)\.Services(\..*)?$", "Microsoft.AspNetCore.Mvc")]
    [InlineData(@".*\.Entities$", "Microsoft.AspNetCore.Mvc")]
    [InlineData(@".*\.Entities$", "Microsoft.EntityFrameworkCore")]
    [InlineData(@".*\.Domain$", "Microsoft.AspNetCore.Mvc")]
    [InlineData(@".*\.Domain$", "Microsoft.EntityFrameworkCore")]
    [InlineData(@".*\.Services$", "Microsoft.AspNetCore.Mvc")]
    [InlineData(@".*\.Application$", "Microsoft.EntityFrameworkCore")]
    [InlineData(@".*\.Application$", "EnterpriseAdmin.Api.Data")]
    [InlineData(@".*\.Dtos$", "Microsoft.EntityFrameworkCore")]
    [InlineData(@".*\.Persistence$", "Microsoft.AspNetCore.Mvc")]
#if INCLUDE_EXAMPLE_MODULES
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.Assets(\..*)?$", "EnterpriseAdmin.Api.Modules.Expenses")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.Expenses(\..*)?$", "EnterpriseAdmin.Api.Modules.Assets")]
#endif
    public void Module_dependencies_respect_boundaries(string layer, string forbidden)
    {
        var selected = Types.InAssembly(typeof(AppDbContext).Assembly).That().ResideInNamespaceMatching(layer);
        Assert.NotEmpty(selected.GetTypes());
        var result = selected.ShouldNot().HaveDependencyOn(forbidden).GetResult();
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Theory]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\..*\.Application$", "Microsoft.AspNetCore.Http")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\..*\.Application$", "Microsoft.AspNetCore.Mvc")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\..*\.Application$", "Hangfire")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\..*\.Application$", "DotNetCore.CAP")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\..*\.Domain$", "Microsoft.AspNetCore.Http")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\..*\.Domain$", "Microsoft.AspNetCore.Mvc")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\..*\.Domain$", "Microsoft.EntityFrameworkCore")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\..*\.Domain$", "Hangfire")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\..*\.Domain$", "DotNetCore.CAP")]
    public void Application_and_domain_layers_do_not_reference_http_or_infrastructure(string layer, string forbidden)
    {
        var selected = Types.InAssembly(typeof(AppDbContext).Assembly).That().ResideInNamespaceMatching(layer);
        if (!selected.GetTypes().Any()) return;

        var result = selected.ShouldNot().HaveDependencyOn(forbidden).GetResult();
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void User_controller_does_not_depend_on_entity_framework()
    {
        var result = Types.InAssembly(typeof(AppDbContext).Assembly)
            .That()
            .HaveName("UsersController")
            .ShouldNot()
            .HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Settings_controller_does_not_depend_on_entity_framework()
    {
        var result = Types.InAssembly(typeof(AppDbContext).Assembly)
            .That()
            .HaveName("SettingsController")
            .ShouldNot()
            .HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Controllers_do_not_depend_on_data_or_entity_framework()
    {
        var controllers = Types.InAssembly(typeof(AppDbContext).Assembly)
            .That()
            .ResideInNamespaceMatching(@"^EnterpriseAdmin\.Api\.Modules\..*\.Controllers$");

        var dataDependencies = controllers
            .ShouldNot()
            .HaveDependencyOn("EnterpriseAdmin.Api.Data")
            .GetResult();
        var efDependencies = controllers
            .ShouldNot()
            .HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult();

        var actual = (dataDependencies.FailingTypeNames ?? [])
            .Concat(efDependencies.FailingTypeNames ?? [])
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Empty(actual);
    }

    [Fact]
    public void Logging_module_respects_domain_isolation_and_business_module_decoupling()
    {
        var assembly = typeof(AppDbContext).Assembly;

        // 1. Logging.Domain must remain pure (no ASP.NET Core, EF Core, Npgsql, or AppDbContext)
        foreach (var forbidden in new[]
        {
            "Microsoft.AspNetCore.Http",
            "Microsoft.AspNetCore.Mvc",
            "Microsoft.EntityFrameworkCore",
            "Npgsql",
            "EnterpriseAdmin.Api.Data"
        })
        {
            var domainRes = Types.InAssembly(assembly)
                .That()
                .ResideInNamespaceMatching(@"^EnterpriseAdmin\.Api\.Modules\.Logging\.Domain(\..*)?$")
                .ShouldNot()
                .HaveDependencyOn(forbidden)
                .GetResult();
            Assert.True(domainRes.IsSuccessful, $"Logging.Domain must not depend on {forbidden}: {string.Join(", ", domainRes.FailingTypeNames ?? [])}");
        }

        // 2. Logging API controller must not depend directly on AppDbContext or EF Core
        var ctrlData = Types.InAssembly(assembly)
            .That()
            .HaveName("LoggingController")
            .ShouldNot()
            .HaveDependencyOn("EnterpriseAdmin.Api.Data")
            .GetResult();
        var ctrlEf = Types.InAssembly(assembly)
            .That()
            .HaveName("LoggingController")
            .ShouldNot()
            .HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult();
        Assert.True(ctrlData.IsSuccessful, string.Join(", ", ctrlData.FailingTypeNames ?? []));
        Assert.True(ctrlEf.IsSuccessful, string.Join(", ", ctrlEf.FailingTypeNames ?? []));

        // 3. Business modules must NOT manually depend on Modules.Logging (automatic collection only)
        var modulesRoot = Path.Combine(FindRepoRoot(), "src", "server", "EnterpriseAdmin.Api", "Modules");
        var allowedLoggingConsumers = new HashSet<string>(StringComparer.Ordinal)
        {
            "Logging",
            "Auth",
            "Profile",
            "System",
            "Jobs",
            "Monitoring",
            "ModuleManagement"
        };

        foreach (var dir in Directory.EnumerateDirectories(modulesRoot))
        {
            var moduleName = Path.GetFileName(dir);
            Assert.NotEqual("Audit", moduleName);
            if (allowedLoggingConsumers.Contains(moduleName)) continue;

            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                var source = File.ReadAllText(file);
                Assert.DoesNotContain("Modules.Logging", source, StringComparison.Ordinal);
                Assert.DoesNotContain("ILogPublisher", source, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void Notification_service_does_not_depend_on_data_or_entity_framework()
    {
        var data = Types.InAssembly(typeof(AppDbContext).Assembly)
            .That()
            .HaveName("NotificationService")
            .ShouldNot()
            .HaveDependencyOn("EnterpriseAdmin.Api.Data")
            .GetResult();
        var ef = Types.InAssembly(typeof(AppDbContext).Assembly)
            .That()
            .HaveName("NotificationService")
            .ShouldNot()
            .HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult();

        Assert.True(data.IsSuccessful, string.Join(", ", data.FailingTypeNames ?? []));
        Assert.True(ef.IsSuccessful, string.Join(", ", ef.FailingTypeNames ?? []));
    }

    [Fact]
    public void Role_queries_application_does_not_depend_on_data_or_entity_framework()
    {
        var data = Types.InAssembly(typeof(AppDbContext).Assembly)
            .That()
            .HaveName("RoleQueries")
            .ShouldNot()
            .HaveDependencyOn("EnterpriseAdmin.Api.Data")
            .GetResult();
        var ef = Types.InAssembly(typeof(AppDbContext).Assembly)
            .That()
            .HaveName("RoleQueries")
            .ShouldNot()
            .HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult();

        Assert.True(data.IsSuccessful, string.Join(", ", data.FailingTypeNames ?? []));
        Assert.True(ef.IsSuccessful, string.Join(", ", ef.FailingTypeNames ?? []));
    }

    [Fact]
    public void Architecture_dependency_rule_detects_a_forbidden_test_fixture()
    {
        var result = Types.InAssembly(typeof(ArchitectureTests).Assembly)
            .That()
            .HaveName(nameof(ForbiddenDataDependencyFixture))
            .ShouldNot()
            .HaveDependencyOn("EnterpriseAdmin.Api.Data")
            .GetResult();

        Assert.False(result.IsSuccessful);
        Assert.Contains(
            result.FailingTypeNames ?? [],
            typeName => typeName.Contains(nameof(ForbiddenDataDependencyFixture), StringComparison.Ordinal));
    }

    private sealed class ForbiddenDataDependencyFixture(AppDbContext db)
    {
        public AppDbContext Context { get; } = db;
    }

    [Theory]
    [InlineData("announcements", "organization")]
    [InlineData("jobs", "organization")]
    [InlineData("monitoring", "organization")]
    [InlineData("profile", "organization")]
    [InlineData("profile", "jobs")]
    [InlineData("system", "organization")]
    [InlineData("announcements", "jobs")]
    [InlineData("announcements", "permissions")]
    [InlineData("monitoring", "jobs")]
    [InlineData("system", "permissions")]
    public void Known_cross_module_data_dependencies_are_declared(string consumerKey, string dependencyKey)
    {
        var module = Assert.Single(ModuleCatalog.All, item => item.Key == consumerKey);
        Assert.Contains(dependencyKey, module.Dependencies ?? []);
    }

    [Fact]
    public void Module_manifest_dependencies_cover_direct_namespace_references()
    {
        var apiRoot = Path.Combine(FindRepoRoot(), "src", "server", "EnterpriseAdmin.Api", "Modules");
        var modulesByKey = ModuleCatalog.All.ToDictionary(module => module.Key, StringComparer.Ordinal);
        var namespaceByKey = modulesByKey.Keys.ToDictionary(
            key => key,
            key => key switch
            {
                "modulemanagement" => "ModuleManagement",
                _ => char.ToUpperInvariant(key[0]) + key[1..]
            },
            StringComparer.Ordinal);
        var moduleKeyByNamespace = namespaceByKey.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);
        var violations = new List<string>();

        foreach (var (consumerKey, manifest) in modulesByKey)
        {
            var moduleDir = Path.Combine(apiRoot, namespaceByKey[consumerKey]);
            if (!Directory.Exists(moduleDir)) continue;

            var declared = (manifest.Dependencies ?? []).ToHashSet(StringComparer.Ordinal);
            foreach (var file in Directory.EnumerateFiles(moduleDir, "*.cs", SearchOption.AllDirectories))
            {
                var source = File.ReadAllText(file);
                foreach (Match match in Regex.Matches(
                    source,
                    @"EnterpriseAdmin\.Api\.Modules\.(?<namespace>[A-Z][A-Za-z0-9_]*)",
                    RegexOptions.CultureInvariant))
                {
                    var namespaceName = match.Groups["namespace"].Value;
                    if (!moduleKeyByNamespace.TryGetValue(namespaceName, out var dependencyKey)
                        || string.Equals(dependencyKey, consumerKey, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (!declared.Contains(dependencyKey))
                    {
                        violations.Add($"{consumerKey} -> {dependencyKey}: {Path.GetRelativePath(apiRoot, file)}");
                    }
                }
            }
        }

        var distinctViolations = violations.Distinct(StringComparer.Ordinal).ToArray();
        Assert.True(distinctViolations.Length == 0, string.Join(Environment.NewLine, distinctViolations));
    }

    [Fact]
    public void Application_and_domain_layers_use_contracts_for_cross_module_dependencies()
    {
        var modulesRoot = Path.Combine(FindRepoRoot(), "src", "server", "EnterpriseAdmin.Api", "Modules");
        var internalNamespaceReference = new Regex(
            @"EnterpriseAdmin\.Api\.Modules\.(?<module>[A-Z][A-Za-z0-9_]*)\.(?<layer>Application|Contracts|Controllers|Domain|Dtos|Entities|Jobs|Persistence|Services)\b",
            RegexOptions.CultureInvariant);

        // AuthService is a known transitional use case with four existing infrastructure/service edges.
        // Keep these exact edges visible until authentication is moved behind application ports.
        var legacyAuthReferences = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            ["Auth/Application/AuthService.cs|Organization.Entities"] = 1,
            ["Auth/Application/AuthService.cs|Permissions.Services"] = 1,
            ["Auth/Application/AuthService.cs|System.Services"] = 1
        };
        var observedLegacyAuthReferences = new Dictionary<string, int>(StringComparer.Ordinal);

        var violations = new List<string>();
        foreach (var moduleDirectory in Directory.EnumerateDirectories(modulesRoot))
        {
            var consumer = Path.GetFileName(moduleDirectory);
            foreach (var layer in new[] { "Application", "Domain" })
            {
                var layerDirectory = Path.Combine(moduleDirectory, layer);
                if (!Directory.Exists(layerDirectory)) continue;

                foreach (var file in Directory.EnumerateFiles(layerDirectory, "*.cs", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(modulesRoot, file).Replace('\\', '/');
                    var source = File.ReadAllText(file);
                    foreach (Match match in internalNamespaceReference.Matches(source))
                    {
                        var dependency = match.Groups["module"].Value;
                        if (string.Equals(dependency, consumer, StringComparison.Ordinal)) continue;

                        var target = $"{dependency}.{match.Groups["layer"].Value}";
                        if (layer == "Application" && match.Groups["layer"].Value == "Contracts") continue;
                        var referenceKey = $"{relative}|{target}";
                        if (legacyAuthReferences.ContainsKey(referenceKey))
                        {
                            observedLegacyAuthReferences[referenceKey] = observedLegacyAuthReferences.GetValueOrDefault(referenceKey) + 1;
                            continue;
                        }
                        violations.Add($"{relative} -> {target}");
                    }
                }
            }
        }

        foreach (var (reference, expectedCount) in legacyAuthReferences)
        {
            Assert.Equal(expectedCount, observedLegacyAuthReferences.GetValueOrDefault(reference));
        }
        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public async Task System_settings_catalog_query_maps_saved_values_and_defaults_without_ef()
    {
        var updatedAtUtc = new DateTime(2026, 12, 20, 12, 30, 0, DateTimeKind.Utc);
        var rowVersion = Guid.NewGuid();
        var settings = new SystemSettingValidator(
        [
            new SettingDefinition("SiteName", "Default name", "string", "Site name", value => value, "Invalid"),
            new SettingDefinition("Locale", "zh-CN", "string", "Locale", value => value, "Invalid")
        ]);
        var reader = new StaticSystemSettingsCatalogReader(new Dictionary<string, SystemSettingValueSnapshot>(StringComparer.Ordinal)
        {
            ["SiteName"] = new("Saved name", updatedAtUtc, rowVersion)
        });
        var query = new SystemSettingsCatalogQueries(settings, reader);

        var result = await query.GetAllAsync(CancellationToken.None);

        Assert.Collection(
            result,
            saved =>
            {
                Assert.Equal("SiteName", saved.Key);
                Assert.Equal("Saved name", saved.Value);
                Assert.Equal("string", saved.ValueType);
                Assert.Equal("Site name", saved.Description);
                Assert.Equal(updatedAtUtc, saved.UpdatedAtUtc);
                Assert.Equal(rowVersion.ToString(), saved.RowVersion);
            },
            fallback =>
            {
                Assert.Equal("Locale", fallback.Key);
                Assert.Equal("zh-CN", fallback.Value);
                Assert.Null(fallback.UpdatedAtUtc);
                Assert.Null(fallback.RowVersion);
            });
    }

    [Fact]
    public void Profile_and_system_regional_validation_remain_aligned_without_domain_coupling()
    {
        foreach (var locale in new[] { "zh-CN", "en-US", "fr-FR", "" })
        {
            Assert.Equal(
                SystemSettingValidator.SupportedLocales.Contains(locale),
                PreferenceAccepts("locale", locale));
        }

        foreach (var format in new[] { "YYYY-MM-DD", "YYYY/MM/DD", "MM/DD/YYYY", "DD-MM-YYYY" })
        {
            Assert.Equal(
                SystemSettingValidator.SupportedDateFormats.Contains(format),
                PreferenceAccepts("dateFormat", format));
        }

        foreach (var timezone in new[] { "UTC", "Asia/Tokyo", "China Standard Time", "Not/A_Zone", "" })
        {
            var systemAccepts = SystemSettingValidator.TryNormalizeIanaTimezone(timezone, out _);
            Assert.Equal(systemAccepts, PreferenceAccepts("timezone", timezone));
        }

        static bool PreferenceAccepts(string key, string value) =>
            PreferenceSchemaValidator.TryValidateField(
                PreferenceSchemaValidator.GroupLocale,
                key,
                JsonSerializer.SerializeToElement(value),
                out _,
                out _);
    }

    private sealed class StaticSystemSettingsCatalogReader(
        IReadOnlyDictionary<string, SystemSettingValueSnapshot> values) : ISystemSettingsCatalogReader
    {
        public Task<IReadOnlyDictionary<string, SystemSettingValueSnapshot>> ReadAllAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(values);
        }
    }

    [Fact]
    public void Organization_module_depends_only_on_shared_authorization_contracts()
    {
        var result = Types.InAssembly(typeof(AppDbContext).Assembly)
            .That()
            .ResideInNamespaceMatching(@"^EnterpriseAdmin\.Api\.Modules\.Organization(\..*)?$")
            .ShouldNot()
            .HaveDependencyOn("EnterpriseAdmin.Api.Modules.Permissions")
            .GetResult();

        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }

    [Fact]
    public void Module_manifest_contains_business_metadata_only_and_registry_covers_catalog()
    {
        var manifestType = typeof(ModuleManifest);
        Assert.Null(manifestType.GetProperty("RegisterServices"));
        Assert.Null(manifestType.GetProperty("ConfigureModel"));

        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        foreach (var module in ModuleCatalog.All)
        {
            ModuleRegistrationCatalog.RegisterServices(module.Key, services);
        }
    }

    [Fact]
    public void Monitoring_uses_file_and_user_contracts_instead_of_cross_module_dbsets()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "server", "EnterpriseAdmin.Api", "Modules", "Monitoring");
        var source = string.Join("\n", Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText));

        Assert.DoesNotContain("db.Files", source, StringComparison.Ordinal);
        Assert.DoesNotContain("db.FileLinks", source, StringComparison.Ordinal);
        Assert.DoesNotContain("db.Users", source, StringComparison.Ordinal);
        Assert.Contains("IFileStorageStatisticsReader", source, StringComparison.Ordinal);
        Assert.Contains("IUserDirectoryReader", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Announcements_and_profile_do_not_query_foreign_module_entities()
    {
        var apiRoot = Path.Combine(FindRepoRoot(), "src", "server", "EnterpriseAdmin.Api", "Modules");
        var announcements = string.Join("\n", Directory.EnumerateFiles(
            Path.Combine(apiRoot, "Announcements"), "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));
        var profile = string.Join("\n", Directory.EnumerateFiles(
            Path.Combine(apiRoot, "Profile"), "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));

        Assert.DoesNotContain("db.Users", announcements, StringComparison.Ordinal);
        Assert.DoesNotContain("db.Departments", announcements, StringComparison.Ordinal);
        Assert.DoesNotContain("db.Roles", announcements, StringComparison.Ordinal);
        Assert.DoesNotContain("db.UserRoles", announcements, StringComparison.Ordinal);
        Assert.DoesNotContain("_dbContext.Files", profile, StringComparison.Ordinal);
        Assert.DoesNotContain("_dbContext.FileLinks", profile, StringComparison.Ordinal);
        Assert.Contains("IAudienceDirectory", announcements, StringComparison.Ordinal);
        Assert.Contains("IAvatarFileManager", profile, StringComparison.Ordinal);
    }

    [Fact]
    public void ControlledDbSets_MustBeScopedOrExplicitlyJustified()
    {
        var root = FindRepoRoot();
        var apiRoot = Path.Combine(root, "src", "server", "EnterpriseAdmin.Api", "Modules");
        var controlledDbSets = new[] { "ExpenseRequests", "Assets", "Users" };
        var scopeGuards = new[]
        {
            "ApplyDataScope(",
            "ApplyUserScope(",
            "ExpenseScope.Query(",
            "ExpenseScope.Apply(",
            "AssetScope.Query(",
            "AssetScope.Apply(",
            ".CanAccess(",
            "ApplicantId != currentUserId",
            "ApplicantId == currentUserId"
        };

        var violations = new List<string>();
        foreach (var module in new[] { "Expenses", "Assets", "Organization", "Announcements", "Transfers" })
        {
            var moduleDir = Path.Combine(apiRoot, module);
            if (!Directory.Exists(moduleDir))
            {
                continue;
            }
            foreach (var file in Directory.EnumerateFiles(moduleDir, "*.cs", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(moduleDir, file).Replace('\\', '/');
                if (rel.StartsWith("Entities/", StringComparison.Ordinal)
                    || rel.StartsWith("Persistence/", StringComparison.Ordinal)
                    || rel.StartsWith("Dtos/", StringComparison.Ordinal)
                    || rel.StartsWith("Contracts/", StringComparison.Ordinal))
                {
                    continue;
                }

                var source = File.ReadAllText(file);
                if (!controlledDbSets.Any(dbSet => source.Contains($".{dbSet}", StringComparison.Ordinal)))
                {
                    continue;
                }

                foreach (var method in ExtractMethodBlocks(source))
                {
                    var referencesControlledQuery = controlledDbSets.Any(dbSet =>
                        Regex.IsMatch(method.Body, $@"\.{dbSet}\b(?!\s*\.\s*Add(Range)?\s*\()"));
                    if (!referencesControlledQuery)
                    {
                        continue;
                    }

                    var hasScopeGuard = scopeGuards.Any(guard => method.Body.Contains(guard, StringComparison.Ordinal));
                    var hasAllowAttribute = method.Attributes.Contains("[AllowUnscopedQuery(", StringComparison.Ordinal);

                    if (!hasScopeGuard && !hasAllowAttribute)
                    {
                        violations.Add($"{module}/{rel} -> {method.Signature}");
                    }
                }
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void ControlledDbSets_RoslynSyntaxRule_CoversQueriesAndAllowlistedExceptions()
    {
        var root = Path.Combine(FindRepoRoot(), "src", "server", "EnterpriseAdmin.Api", "Modules");
        var controlled = new HashSet<string>(StringComparer.Ordinal)
        {
            "ExpenseRequests", "Assets", "Users"
        };
        var queryGuards = new HashSet<string>(StringComparer.Ordinal)
        {
            "ApplyDataScope", "ApplyUserScope", "Query", "Apply", "CanAccess"
        };
        var writeOperations = new HashSet<string>(StringComparer.Ordinal)
        {
            "Add", "AddAsync", "AddRange", "AddRangeAsync", "Remove", "RemoveRange", "Update", "UpdateRange"
        };
        var violations = new List<string>();
        var observedControlledQueries = 0;
        var observedAllowlistedQueries = 0;

        foreach (var module in new[] { "Expenses", "Assets", "Organization", "Announcements", "Transfers" })
        {
            var moduleDir = Path.Combine(root, module);
            if (!Directory.Exists(moduleDir)) continue;

            foreach (var file in Directory.EnumerateFiles(moduleDir, "*.cs", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(moduleDir, file).Replace('\\', '/');
                if (relative.StartsWith("Entities/", StringComparison.Ordinal)
                    || relative.StartsWith("Persistence/", StringComparison.Ordinal)
                    || relative.StartsWith("Dtos/", StringComparison.Ordinal)
                    || relative.StartsWith("Contracts/", StringComparison.Ordinal))
                {
                    continue;
                }

                var syntaxRoot = CSharpSyntaxTree.ParseText(File.ReadAllText(file)).GetRoot();
                foreach (var method in syntaxRoot.DescendantNodes().OfType<BaseMethodDeclarationSyntax>())
                {
                    var accesses = method.DescendantNodes()
                        .OfType<MemberAccessExpressionSyntax>()
                        .Where(access => controlled.Contains(access.Name.Identifier.Text))
                        .Where(access => !access.Ancestors().OfType<InvocationExpressionSyntax>()
                            .Select(GetInvocationName)
                            .Any(writeOperations.Contains))
                        .ToArray();
                    if (accesses.Length == 0) continue;

                    observedControlledQueries += accesses.Length;
                    var methodText = method.ToString();
                    var guarded = method.DescendantNodes().OfType<InvocationExpressionSyntax>()
                        .Select(GetInvocationName)
                        .Any(queryGuards.Contains)
                        || methodText.Contains("ApplicantId != currentUserId", StringComparison.Ordinal)
                        || methodText.Contains("ApplicantId == currentUserId", StringComparison.Ordinal);
                    var allowlisted = method.AttributeLists
                        .SelectMany(list => list.Attributes)
                        .Any(attribute => attribute.Name.ToString().EndsWith("AllowUnscopedQuery", StringComparison.Ordinal));

                    if (allowlisted)
                    {
                        observedAllowlistedQueries += accesses.Length;
                    }
                    else if (!guarded)
                    {
                        var line = syntaxRoot.SyntaxTree.GetLineSpan(method.Span).StartLinePosition.Line + 1;
                        violations.Add($"{module}/{relative}:{line}");
                    }
                }
            }
        }

        Assert.True(observedControlledQueries > 0, "The syntax rule must inspect the controlled DbSet collection.");
        Assert.True(observedAllowlistedQueries > 0, "The syntax rule must preserve reviewed AllowUnscopedQuery exceptions.");
        Assert.Empty(violations);
    }

    private static string GetInvocationName(InvocationExpressionSyntax invocation) =>
        invocation.Expression switch
        {
            IdentifierNameSyntax identifier => identifier.Identifier.Text,
            MemberAccessExpressionSyntax member => member.Name.Identifier.Text,
            _ => string.Empty
        };

    [Fact]
    public void SoftDeletableEntities_MustConfigureNamedSoftDeleteFilter()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"ModelCheck_{Guid.NewGuid()}")
            .Options;
        using var db = new AppDbContext(options);

        var softDeletableTypes = db.Model.GetEntityTypes()
            .Where(et => typeof(ISoftDeletable).IsAssignableFrom(et.ClrType))
            .ToList();

#if INCLUDE_EXAMPLE_MODULES
        Assert.NotEmpty(softDeletableTypes);
#endif
        foreach (var entityType in softDeletableTypes)
        {
            Assert.Contains(entityType.GetDeclaredQueryFilters(), f => f.Key == QueryFilterNames.SoftDelete);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EnterpriseAdmin.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    private static IEnumerable<(string Attributes, string Signature, string Body)> ExtractMethodBlocks(string source)
    {
        var lines = source.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].Trim();
            if (!MethodStartRegex().IsMatch(trimmed))
            {
                continue;
            }

            // Skip type declarations or properties
            if (trimmed.Contains(" class ", StringComparison.Ordinal)
                || trimmed.Contains(" record ", StringComparison.Ordinal)
                || trimmed.Contains(" interface ", StringComparison.Ordinal))
            {
                continue;
            }

            var attrStart = i - 1;
            while (attrStart >= 0 && (lines[attrStart].TrimStart().StartsWith('[') || string.IsNullOrWhiteSpace(lines[attrStart])))
            {
                attrStart--;
            }
            var attributes = string.Join('\n', lines[(attrStart + 1)..i]);

            // Find opening brace or arrow expression; stop if we hit a field/property terminator ';'
            var sigEnd = i;
            var openBraceLine = -1;
            for (var j = i; j < lines.Length; j++)
            {
                if (lines[j].Contains("=>") && lines[j].TrimEnd().EndsWith(';'))
                {
                    yield return (attributes, trimmed, lines[j]);
                    i = j;
                    break;
                }
                if (lines[j].TrimEnd().EndsWith(';'))
                {
                    break;
                }
                if (lines[j].Contains('{'))
                {
                    openBraceLine = j;
                    sigEnd = j;
                    break;
                }
            }

            if (openBraceLine < 0)
            {
                continue;
            }

            var depth = 0;
            var bodyEnd = openBraceLine;
            for (var j = openBraceLine; j < lines.Length; j++)
            {
                foreach (var ch in lines[j])
                {
                    if (ch == '{') depth++;
                    else if (ch == '}') depth--;
                }
                if (depth == 0)
                {
                    bodyEnd = j;
                    break;
                }
            }

            var signature = string.Join(' ', lines[i..(sigEnd + 1)].Select(l => l.Trim()));
            var body = string.Join('\n', lines[openBraceLine..(bodyEnd + 1)]);
            yield return (attributes, signature, body);
            i = bodyEnd;
        }
    }

    [GeneratedRegex(@"^(public|internal|private|protected)\s+")]
    private static partial Regex MethodStartRegex();
}
