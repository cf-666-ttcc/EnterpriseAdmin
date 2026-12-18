using System.Net;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class ScalarOpenApiTests
{
    [PostgresFact]
    public async Task Development_ExposesOpenApiAndScalarWithoutStrictScriptCsp()
    {
        await using var app = PostgresApp.CreateUnseeded();
        using var client = app.CreateClient();

        var openApiResponse = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);
        var openApiBody = await openApiResponse.Content.ReadAsStringAsync();
        Assert.Contains("/api/v1/auth/me", openApiBody, StringComparison.Ordinal);

        var scalarResponse = await client.GetAsync("/scalar");
        Assert.Equal(HttpStatusCode.OK, scalarResponse.StatusCode);
        var scalarHtml = await scalarResponse.Content.ReadAsStringAsync();
        Assert.Contains("EnterpriseAdmin API", scalarHtml, StringComparison.Ordinal);
        Assert.Contains("scalar", scalarHtml, StringComparison.OrdinalIgnoreCase);
        Assert.False(scalarResponse.Headers.Contains("Content-Security-Policy"));
    }

    [PostgresFact]
    public async Task DisabledOpenApi_ReturnsNotFoundForOpenApiAndScalar()
    {
        await using var app = PostgresApp.CreateUnseeded(disableOpenApi: true);
        using var client = app.CreateClient();

        var openApiResponse = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.NotFound, openApiResponse.StatusCode);

        var scalarResponse = await client.GetAsync("/scalar");
        Assert.Equal(HttpStatusCode.NotFound, scalarResponse.StatusCode);
    }
}
