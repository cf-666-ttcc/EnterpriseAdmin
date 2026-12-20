using System.Net.Http.Json;
using EnterpriseAdmin.Api.Modules.Auth.Dtos;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class AuthRememberMeTests
{
    [PostgresFact]
    public async Task Login_RememberMe_ControlsWhetherTheSessionCookiePersists()
    {
        await using var app = new PostgresApp();

        using var sessionClient = app.CreateClient();
        using var sessionResponse = await PostLoginAsync(sessionClient, app.SeedPassword, rememberMe: false);
        sessionResponse.EnsureSuccessStatusCode();
        var sessionCookie = GetSessionCookie(sessionResponse);
        Assert.False(sessionCookie.Contains("expires=", StringComparison.OrdinalIgnoreCase));

        using var persistentClient = app.CreateClient();
        using var persistentResponse = await PostLoginAsync(persistentClient, app.SeedPassword, rememberMe: true);
        persistentResponse.EnsureSuccessStatusCode();
        var persistentCookie = GetSessionCookie(persistentResponse);
        Assert.True(persistentCookie.Contains("expires=", StringComparison.OrdinalIgnoreCase));
    }

    private static async Task<HttpResponseMessage> PostLoginAsync(
        HttpClient client,
        string password,
        bool rememberMe)
    {
        var csrf = await client.GetFromJsonAsync<CsrfTokenResponse>("/api/v1/auth/csrf");
        client.DefaultRequestHeaders.Add(csrf!.HeaderName, csrf.Token);
        return await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            userName = "sysadmin",
            password,
            rememberMe
        });
    }

    private static string GetSessionCookie(HttpResponseMessage response) =>
        Assert.Single(response.Headers.GetValues("Set-Cookie"),
            value => value.Contains("Session=", StringComparison.Ordinal));
}
