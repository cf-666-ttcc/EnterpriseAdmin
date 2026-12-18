using System.Net;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Realtime;

namespace EnterpriseAdmin.IntegrationTests;

public sealed class RealtimeIntegrationTests
{
    [PostgresFact]
    public async Task Negotiate_RequiresAuth_And_AuthenticatedSessionReceivesConnectionToken()
    {
        await using var app = new PostgresApp();
        using var anonymous = app.CreateClient();
        var anonResponse = await anonymous.PostAsync($"{RealtimeHubConstants.HubPath}/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonResponse.StatusCode);

        using var admin = await app.LoginAsync("sysadmin");
        var authResponse = await admin.PostAsync($"{RealtimeHubConstants.HubPath}/negotiate?negotiateVersion=1", null);
        Assert.Equal(HttpStatusCode.OK, authResponse.StatusCode);

        using var payload = JsonDocument.Parse(await authResponse.Content.ReadAsStringAsync());
        Assert.False(string.IsNullOrWhiteSpace(payload.RootElement.GetProperty("connectionToken").GetString()));
        Assert.True(payload.RootElement.GetProperty("availableTransports").GetArrayLength() > 0);
    }
}
