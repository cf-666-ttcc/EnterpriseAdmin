using DotNetCore.CAP;
using EnterpriseAdmin.Api.Data;
using Savorboard.CAP.InMemoryMessageQueue;

namespace EnterpriseAdmin.Api.Common.IntegrationEvents;

public static class IntegrationEventExtensions
{
    public static IServiceCollection AddEnterpriseAdminEventBus(
        this IServiceCollection services,
        IConfiguration configuration,
        string? connectionString)
    {
        services.AddOptions<EventBusOptions>()
            .BindConfiguration(EventBusOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var options = configuration.GetSection(EventBusOptions.SectionName).Get<EventBusOptions>() ?? new EventBusOptions();
        var useInMemoryStorage = string.Equals(options.Storage, "InMemory", StringComparison.OrdinalIgnoreCase);

        services.AddCap(cap =>
        {
            cap.FailedRetryCount = options.FailedRetryCount;
            cap.FailedRetryInterval = options.FailedRetryIntervalSeconds;
            cap.SucceedMessageExpiredAfter = options.SucceedMessageExpiredAfterSeconds;
            cap.FailedMessageExpiredAfter = options.FailedMessageExpiredAfterSeconds;
            if (!string.IsNullOrWhiteSpace(options.DefaultGroupName))
            {
                cap.DefaultGroupName = options.DefaultGroupName;
            }

            if (useInMemoryStorage)
            {
                cap.UseInMemoryStorage();
            }
            else
            {
                if (string.IsNullOrWhiteSpace(connectionString))
                {
                    throw new InvalidOperationException("ConnectionStrings:DefaultConnection is required when EventBus:Storage is 'PostgreSql'.");
                }

                cap.UseEntityFramework<AppDbContext>();
                cap.UsePostgreSql(pg =>
                {
                    pg.ConnectionString = connectionString;
                    pg.Schema = options.Schema;
                });
            }

            if (string.Equals(options.Transport, "RabbitMQ", StringComparison.OrdinalIgnoreCase))
            {
                cap.UseRabbitMQ(rmq =>
                {
                    rmq.HostName = options.RabbitMq.HostName;
                    rmq.Port = options.RabbitMq.Port;
                    rmq.UserName = options.RabbitMq.UserName;
                    rmq.Password = options.RabbitMq.Password;
                    rmq.VirtualHost = options.RabbitMq.VirtualHost;
                    rmq.ExchangeName = options.RabbitMq.ExchangeName;
                });
            }
            else
            {
                cap.UseInMemoryMessageQueue();
            }
        }).AddSubscribeFilter<CapEventLogSubscribeFilter>();

        services.AddScoped<IIntegrationEventBus, CapIntegrationEventBus>();
        return services;
    }

    /// <summary>
    /// Registers a CAP-backed integration event subscriber so CAP discovers its [CapSubscribe] methods.
    /// </summary>
    public static IServiceCollection AddIntegrationEventHandler<THandler>(this IServiceCollection services)
        where THandler : class, ICapSubscribe
    {
        services.AddScoped<THandler>();
        return services;
    }
}
