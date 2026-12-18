using System.Text.Json;

namespace EnterpriseAdmin.Api.Common.Realtime;

public static class RealtimeExtensions
{
    public static IServiceCollection AddEnterpriseAdminRealtime(this IServiceCollection services)
    {
        services.AddSignalR().AddJsonProtocol(options =>
        {
            options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        });
        services.AddSingleton<IRealtimePublisher, SignalRRealtimePublisher>();
        return services;
    }

    public static IEndpointRouteBuilder MapEnterpriseAdminRealtime(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapHub<AppRealtimeHub>(RealtimeHubConstants.HubPath)
            .DisableRequestTimeout();
        return endpoints;
    }
}
