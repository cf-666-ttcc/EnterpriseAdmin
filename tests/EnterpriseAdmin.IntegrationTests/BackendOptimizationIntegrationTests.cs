using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class BackendOptimizationIntegrationTests
{
    [PostgresFact]
    public async Task ResponseCompression_CompressesPublicJsonButSkipsAuthEndpoints()
    {
        await using var app = PostgresApp.CreateUnseeded();
        using var rawClient = app.CreateDefaultClient();
        rawClient.DefaultRequestHeaders.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));

        var openApiResponse = await rawClient.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);
        Assert.Contains("gzip", openApiResponse.Content.Headers.ContentEncoding, StringComparer.OrdinalIgnoreCase);

        var csrfResponse = await rawClient.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrfResponse.StatusCode);
        Assert.Empty(csrfResponse.Content.Headers.ContentEncoding);
    }

    [PostgresFact]
    public async Task PublicBrandAndDictionaries_CacheIsInvalidatedOnMutation()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");

        var initialBrand = await admin.GetFromJsonAsync<JsonElement>("/api/v1/settings/public");
        Assert.True(initialBrand.TryGetProperty("siteName", out _));

        var groups = await admin.GetFromJsonAsync<JsonElement>("/api/v1/settings/groups");
        var brandGroup = groups.EnumerateArray().Single(g => g.GetProperty("group").GetString() == "brand");
        var version = brandGroup.GetProperty("versionNumber").GetInt32();

        var patchBrand = await admin.PatchAsJsonAsync("/api/v1/settings/groups/brand", new
        {
            expectedVersion = version,
            reason = "Verify public brand cache invalidation",
            values = new Dictionary<string, string?> { ["SiteName"] = "Updated Cached Brand" }
        });
        patchBrand.EnsureSuccessStatusCode();

        var updatedBrand = await admin.GetFromJsonAsync<JsonElement>("/api/v1/settings/public");
        Assert.Equal("Updated Cached Brand", updatedBrand.GetProperty("siteName").GetString());

        var initialDicts = await admin.GetFromJsonAsync<JsonElement>("/api/v1/dictionaries");
        var initialCount = initialDicts.GetArrayLength();

        var createDict = await admin.PostAsJsonAsync("/api/v1/dictionaries", new
        {
            code = "cache_test_dict",
            name = "Cache Test Dict",
            description = "Testing HybridCache invalidation"
        });
        Assert.Equal(HttpStatusCode.Created, createDict.StatusCode);

        var refreshedDicts = await admin.GetFromJsonAsync<JsonElement>("/api/v1/dictionaries");
        Assert.Equal(initialCount + 1, refreshedDicts.GetArrayLength());
    }

    [PostgresFact]
    public async Task FluentValidation_And_OpenApiEnums_WorkEndToEnd()
    {
        await using var app = new PostgresApp();
        using var admin = await app.LoginAsync("sysadmin");

        var badPreview = await admin.PostAsJsonAsync("/api/v1/schedules/preview", new
        {
            scheduleKind = "OneShot",
            timezone = "UTC"
        });
        Assert.Equal(HttpStatusCode.BadRequest, badPreview.StatusCode);
        var problem = await badPreview.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("VALIDATION_ERROR", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty("oneShotAtUtc", out _));

        var openApiDoc = await admin.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        var jobStatusEnum = openApiDoc
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("BackgroundJobDto")
            .GetProperty("properties")
            .GetProperty("status")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToArray();
        Assert.Equal(["Pending", "Running", "Succeeded", "Failed"], jobStatusEnum);
    }
}
