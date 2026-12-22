using System.Net;
using System.Text;
using System.Text.Json;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class ApiSurfaceIntegrationTests
{
    private static readonly HashSet<string> PublicReadPaths = new(StringComparer.Ordinal)
    {
        "/api/v1/settings/public",
        "/api/v1/settings/brand-logo",
        "/api/v1/setup/status",
        "/api/v1/setup/preflight",
        "/api/v1/setup/complete",
        "/api/v1/auth/csrf",
        "/api/v1/auth/login"
    };

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task EveryDocumentedOperation_IsRoutedForAnonymousAndSystemAdmin(int partition)
    {
        var operations = LoadOperations();
        var start = operations.Length * partition / 2;
        var end = operations.Length * (partition + 1) / 2;
        var slice = operations.Skip(start).Take(end - start).ToArray();

        await using var app = new PostgresApp();
        using var anonymousClient = app.CreateClient();
        using var adminClient = await app.LoginAsync("sysadmin");
        var failures = new List<string>();

        foreach (var operation in slice.Where(item => !item.Path.EndsWith("/auth/logout", StringComparison.Ordinal)))
        {
            var path = MaterializePath(operation.Path);
            using var anonymousResponse = await SendAsync(anonymousClient, operation, path, refreshCsrf: false);
            if ((int)anonymousResponse.StatusCode >= 500)
            {
                failures.Add($"anonymous {operation.Method} {operation.Path}: HTTP {(int)anonymousResponse.StatusCode} {await GetProblemCodeAsync(anonymousResponse)}");
            }
            else if (!PublicReadPaths.Contains(operation.Path)
                && anonymousResponse.StatusCode is not (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden))
            {
                failures.Add($"anonymous {operation.Method} {operation.Path}: expected 401/403, got HTTP {(int)anonymousResponse.StatusCode}");
            }

            using var adminResponse = await SendAsync(adminClient, operation, path, refreshCsrf: true);
            if ((int)adminResponse.StatusCode >= 500)
            {
                failures.Add($"SystemAdmin {operation.Method} {operation.Path}: HTTP {(int)adminResponse.StatusCode} {await GetProblemCodeAsync(adminResponse)}");
            }
        }

        // Logout is intentionally last because its expected behavior invalidates this test client's session.
        foreach (var operation in slice.Where(item => item.Path.EndsWith("/auth/logout", StringComparison.Ordinal)))
        {
            using var anonymousResponse = await SendAsync(anonymousClient, operation, MaterializePath(operation.Path), refreshCsrf: false);
            if ((int)anonymousResponse.StatusCode >= 500)
            {
                failures.Add($"anonymous {operation.Method} {operation.Path}: HTTP {(int)anonymousResponse.StatusCode} {await GetProblemCodeAsync(anonymousResponse)}");
            }

            using var adminResponse = await SendAsync(adminClient, operation, MaterializePath(operation.Path), refreshCsrf: true);
            if ((int)adminResponse.StatusCode >= 500)
            {
                failures.Add($"SystemAdmin {operation.Method} {operation.Path}: HTTP {(int)adminResponse.StatusCode} {await GetProblemCodeAsync(adminResponse)}");
            }
        }

        Assert.True(failures.Count == 0,
            $"API surface probe found {failures.Count} failure(s) in {ModuleEdition()} partition {partition} ({slice.Length} operations):{Environment.NewLine}{string.Join(Environment.NewLine, failures)}");
    }

    [Fact]
    public async Task RuntimeOpenApi_ContainsEveryEditionOperation_AndHealthRoutesRespond()
    {
        await using var app = PostgresApp.CreateUnseeded();
        using var client = app.CreateClient();

        using var live = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        using var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);

        using var openApiResponse = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResponse.StatusCode);
        using var runtimeDocument = JsonDocument.Parse(await openApiResponse.Content.ReadAsStringAsync());
        var expectedOperations = LoadOperations()
            .Select(item => $"{item.Method} {item.Path}")
            .Order(StringComparer.Ordinal)
            .ToArray();
        var runtimeOperations = GetOperationKeys(runtimeDocument.RootElement)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(expectedOperations, runtimeOperations);
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        ApiOperation operation,
        string path,
        bool refreshCsrf)
    {
        if (refreshCsrf && operation.Method is "POST" or "PUT" or "PATCH" or "DELETE")
        {
            using var tokenResponse = await client.GetAsync("/api/v1/auth/csrf");
            if (tokenResponse.IsSuccessStatusCode)
            {
                using var tokenDocument = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync());
                var token = tokenDocument.RootElement;
                var headerName = token.GetProperty("headerName").GetString();
                var value = token.GetProperty("token").GetString();
                if (!string.IsNullOrWhiteSpace(headerName) && !string.IsNullOrWhiteSpace(value))
                {
                    client.DefaultRequestHeaders.Remove(headerName);
                    client.DefaultRequestHeaders.TryAddWithoutValidation(headerName, value);
                }
            }
        }

        using var request = new HttpRequestMessage(new HttpMethod(operation.Method), path);
        if (operation.HasJsonBody)
        {
            request.Content = new StringContent("{}", Encoding.UTF8, "application/json");
        }
        else if (operation.HasFormBody)
        {
            request.Content = new MultipartFormDataContent();
        }

        return await client.SendAsync(request);
    }

    private static async Task<string> GetProblemCodeAsync(HttpResponseMessage response)
    {
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return document.RootElement.TryGetProperty("code", out var code) ? code.GetString() ?? "<none>" : "<no code>";
        }
        catch
        {
            return "<non-ProblemDetails response>";
        }
    }

    private static ApiOperation[] LoadOperations()
    {
        var repo = FindRepositoryRoot();
        var file = ModuleEdition() == "full" ? "openapi.json" : "openapi.framework.json";
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(repo, "src", "web", file)));
        var result = new List<ApiOperation>();
        foreach (var path in document.RootElement.GetProperty("paths").EnumerateObject())
        {
            foreach (var method in path.Value.EnumerateObject())
            {
                if (!IsHttpMethod(method.Name)) continue;
                var contentTypes = method.Value.TryGetProperty("requestBody", out var requestBody)
                    && requestBody.TryGetProperty("content", out var content)
                    ? content.EnumerateObject().Select(item => item.Name).ToArray()
                    : [];
                result.Add(new ApiOperation(
                    method.Name.ToUpperInvariant(),
                    path.Name,
                    contentTypes.Contains("application/json", StringComparer.OrdinalIgnoreCase),
                    contentTypes.Any(type =>
                        type.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase)
                        || type.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))));
            }
        }

        return result.OrderBy(item => item.Path, StringComparer.Ordinal)
            .ThenBy(item => item.Method, StringComparer.Ordinal)
            .ToArray();
    }

    private static List<string> GetOperationKeys(JsonElement document)
    {
        var operations = new List<string>();
        foreach (var path in document.GetProperty("paths").EnumerateObject())
        {
            foreach (var method in path.Value.EnumerateObject())
            {
                if (IsHttpMethod(method.Name)) operations.Add($"{method.Name.ToUpperInvariant()} {path.Name}");
            }
        }
        return operations;
    }

    private static string MaterializePath(string path) => System.Text.RegularExpressions.Regex.Replace(
        path,
        "\\{([^}:]+)(?::[^}]+)?\\}",
        match => match.Groups[1].Value switch
        {
            "id" or "userId" or "itemId" or "fileId"
                or "alertId" or "collectionId" or "documentId" or "runId" or "messageId" => Guid.NewGuid().ToString("D"),
            "targetVersion" => "1",
            _ => Uri.EscapeDataString($"codex-surface-probe-{Guid.NewGuid():N}")
        });

    private static bool IsHttpMethod(string method) => method is "get" or "post" or "put" or "patch" or "delete" or "head" or "options" or "trace";

    private static string ModuleEdition() => EnterpriseAdmin.Api.Modules.ModuleCatalog.Edition;

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EnterpriseAdmin.slnx")))
        {
            directory = directory.Parent;
        }
        return directory?.FullName ?? throw new DirectoryNotFoundException("Could not find EnterpriseAdmin.slnx.");
    }

    private sealed record ApiOperation(string Method, string Path, bool HasJsonBody, bool HasFormBody);
}
