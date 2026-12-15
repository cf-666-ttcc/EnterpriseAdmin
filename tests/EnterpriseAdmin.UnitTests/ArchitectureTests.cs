using EnterpriseAdmin.Api.Data;
using NetArchTest.Rules;

namespace EnterpriseAdmin.UnitTests;

public sealed class ArchitectureTests
{
    [Theory]
    [InlineData(@".*\.Entities$", "Microsoft.AspNetCore.Mvc")]
    [InlineData(@".*\.Domain$", "Microsoft.AspNetCore.Mvc")]
    [InlineData(@".*\.Services$", "Microsoft.AspNetCore.Mvc")]
    [InlineData(@".*\.Dtos$", "Microsoft.EntityFrameworkCore")]
    [InlineData(@".*\.Persistence$", "Microsoft.AspNetCore.Mvc")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.Assets(\..*)?$", "EnterpriseAdmin.Api.Modules.Expenses")]
    [InlineData(@"^EnterpriseAdmin\.Api\.Modules\.Expenses(\..*)?$", "EnterpriseAdmin.Api.Modules.Assets")]
    public void Module_dependencies_respect_boundaries(string layer, string forbidden)
    {
        var selected = Types.InAssembly(typeof(AppDbContext).Assembly).That().ResideInNamespaceMatching(layer);
        Assert.NotEmpty(selected.GetTypes());
        var result = selected.ShouldNot().HaveDependencyOn(forbidden).GetResult();
        Assert.True(result.IsSuccessful, string.Join(", ", result.FailingTypeNames ?? []));
    }
}
