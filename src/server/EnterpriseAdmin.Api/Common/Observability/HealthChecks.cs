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

public sealed class FileStorageHealthCheck(IOptions<StorageOptions> options, IHostEnvironment env, TimeProvider clock) : IHealthCheck
{
    private readonly string _rootPath = Path.GetFullPath(options.Value.ResolveRootPath(env.ContentRootPath));
    private readonly Lock _gate = new();
    private DateTimeOffset _expires;
    private HealthCheckResult _result;

    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            var now = clock.GetUtcNow();
            if (now >= _expires)
            {
                try
                {
                    Directory.CreateDirectory(_rootPath);
                    using var probe = new FileStream(Path.Combine(_rootPath, $".probe-{Guid.NewGuid():N}"),
                        FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
                    probe.WriteByte(1);
                    var free = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(_rootPath)! : _rootPath).AvailableFreeSpace;
                    _result = free < options.Value.MinFreeSpaceMb * 1024L * 1024
                        ? HealthCheckResult.Unhealthy("Private file storage is low on free space.")
                        : HealthCheckResult.Healthy("Private file storage is writable.");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _result = HealthCheckResult.Unhealthy("Private file storage check failed.", ex);
                }
                _expires = now.AddSeconds(15);
            }
            return Task.FromResult(_result);
        }
    }
}
