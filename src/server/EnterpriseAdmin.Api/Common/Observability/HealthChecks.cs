using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Data;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Common.Observability;

public sealed class DatabaseReadinessHealthCheck : IHealthCheck
{
    private readonly AppDbContext _dbContext;

    public DatabaseReadinessHealthCheck(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var canConnect = await _dbContext.Database.CanConnectAsync(cancellationToken);
            return canConnect
                ? HealthCheckResult.Healthy("PostgreSQL connection is healthy.")
                : HealthCheckResult.Unhealthy("Cannot connect to PostgreSQL.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("PostgreSQL readiness check failed.", ex);
        }
    }
}

public sealed class FileStorageHealthCheck : IHealthCheck
{
    private readonly string _rootPath;

    public FileStorageHealthCheck(IOptions<StorageOptions> storageOptions, IHostEnvironment env)
    {
        _rootPath = storageOptions.Value.ResolveRootPath(env.ContentRootPath);
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var probeFile = Path.Combine(_rootPath, $".probe-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(_rootPath);
            await File.WriteAllTextAsync(probeFile, "ok", cancellationToken);
            return HealthCheckResult.Healthy("Private file storage is writable.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("Private file storage check failed.", ex);
        }
        finally
        {
            try
            {
                if (File.Exists(probeFile))
                {
                    File.Delete(probeFile);
                }
            }
            catch
            {
                // Best-effort cleanup of probe file
            }
        }
    }
}
