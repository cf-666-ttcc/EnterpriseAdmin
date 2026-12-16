using System.Text.RegularExpressions;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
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
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.Announcements(\..*)?$", "EnterpriseAdmin.Api.Modules.System.Services")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.(Announcements|Transfers)(\..*)?$", "EnterpriseAdmin.Api.Modules.Jobs.Controllers")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.Transfers(\..*)?$", "EnterpriseAdmin.Api.Modules.Organization.Services")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.(Announcements|Transfers)\.Services(\..*)?$", "Microsoft.AspNetCore.Mvc")]
    [InlineData(@".*\.Entities$", "Microsoft.AspNetCore.Mvc")]
    [InlineData(@".*\.Domain$", "Microsoft.AspNetCore.Mvc")]
    [InlineData(@".*\.Services$", "Microsoft.AspNetCore.Mvc")]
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
