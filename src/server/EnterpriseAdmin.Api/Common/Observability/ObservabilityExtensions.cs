using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Api.Common.Configuration;
using Npgsql;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace EnterpriseAdmin.Api.Common.Observability;

public static class ObservabilityExtensions
{
    public static IServiceCollection AddEnterpriseAdminObservability(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var obsOptions = configuration.GetSection(ObservabilityOptions.SectionName).Get<ObservabilityOptions>()
            ?? new ObservabilityOptions();
        var serviceName = string.IsNullOrWhiteSpace(obsOptions.ServiceName)
            ? AppMetrics.MeterName
            : obsOptions.ServiceName.Trim();
        Uri? otlpEndpoint = null;
        if (!string.IsNullOrWhiteSpace(obsOptions.OtlpEndpoint)
            && Uri.TryCreate(obsOptions.OtlpEndpoint.Trim(), UriKind.Absolute, out var parsedUri)
            && (parsedUri.Scheme == Uri.UriSchemeHttp || parsedUri.Scheme == Uri.UriSchemeHttps))
        {
            otlpEndpoint = parsedUri;
        }

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracing =>
            {
                tracing
                    .AddSource(AppMetrics.MeterName)
                    .AddSource(EnterpriseAgentFactory.OpenTelemetrySourceName)
                    .AddSource("Microsoft.Agents.AI.*")
                    .AddSource("Microsoft.Extensions.AI.*")
                    .AddAspNetCoreInstrumentation(options =>
                    {
                        options.RecordException = true;
                        options.Filter = httpContext =>
                            !httpContext.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase);
                    })
                    .AddHttpClientInstrumentation()
                    .AddNpgsql();

                if (otlpEndpoint is not null)
                {
                    tracing.AddOtlpExporter(exporter => exporter.Endpoint = otlpEndpoint);
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddMeter(AppMetrics.MeterName)
                    .AddMeter(EnterpriseAgentFactory.OpenTelemetrySourceName)
                    .AddMeter("Microsoft.Agents.AI.*")
                    .AddMeter("Microsoft.Extensions.AI.*")
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation();

                if (otlpEndpoint is not null)
                {
                    metrics.AddOtlpExporter(exporter => exporter.Endpoint = otlpEndpoint);
                }
            })
            .WithLogging(logging =>
            {
                if (otlpEndpoint is not null)
                {
                    logging.AddOtlpExporter(exporter => exporter.Endpoint = otlpEndpoint);
                }
            }, options =>
            {
                options.IncludeFormattedMessage = true;
                options.IncludeScopes = true;
            });

        return services;
    }
}
