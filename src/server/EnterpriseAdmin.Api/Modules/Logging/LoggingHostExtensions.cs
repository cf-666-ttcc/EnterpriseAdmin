using EnterpriseAdmin.Api.Modules.Logging.Collectors;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace EnterpriseAdmin.Api.Modules.Logging;

/// <summary>
/// Host integration helpers so the Composition Root wires the standalone Logging module cleanly.
/// </summary>
public static class LoggingHostExtensions
{
    /// <summary>Adds the global OperationLogActionFilter to MVC.</summary>
    public static void AddLoggingMvcFilters(this MvcOptions options)
    {
        options.Filters.AddService<OperationLogActionFilter>();
    }

    /// <summary>Wraps the registered IAuthorizationScopeService with PolicyHitLog capture.</summary>
    public static IServiceCollection DecorateAuthorizationScopeWithLogging(this IServiceCollection services)
    {
        var existing = services.LastOrDefault(d => d.ServiceType == typeof(IAuthorizationScopeService));
        if (existing is null)
        {
            return services;
        }

        services.Remove(existing);

        if (existing.ImplementationType is not null)
        {
            services.Add(new ServiceDescriptor(
                existing.ImplementationType,
                existing.ImplementationType,
                existing.Lifetime));

            services.Add(new ServiceDescriptor(
                typeof(IAuthorizationScopeService),
                sp => new LoggingAuthorizationScopeDecorator(
                    (IAuthorizationScopeService)sp.GetRequiredService(existing.ImplementationType),
                    sp.GetRequiredService<ILogPublisher>(),
                    sp.GetRequiredService<IHttpContextAccessor>()),
                existing.Lifetime));
        }
        else if (existing.ImplementationFactory is not null)
        {
            var innerFactory = existing.ImplementationFactory;
            services.Add(new ServiceDescriptor(
                typeof(IAuthorizationScopeService),
                sp => new LoggingAuthorizationScopeDecorator(
                    (IAuthorizationScopeService)innerFactory(sp),
                    sp.GetRequiredService<ILogPublisher>(),
                    sp.GetRequiredService<IHttpContextAccessor>()),
                existing.Lifetime));
        }

        return services;
    }

    /// <summary>Registers the HTTP access log middleware in the ASP.NET Core request pipeline.</summary>
    public static IApplicationBuilder UseLoggingAccessCapture(this IApplicationBuilder app) =>
        app.UseMiddleware<HttpAccessLogMiddleware>();
}
