using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

// The worker takes ownership of the seekable stream positioned at its start.
public sealed record JobFile(Guid Id, string FileName, string ContentType, Stream Content);

public interface IJobHandler
{
    Task<JobFile?> ExecuteAsync(BackgroundJob job, CancellationToken ct);
    Task AuthorizeRetryAsync(BackgroundJob job, CancellationToken ct);
}

public interface IJobResultAccess
{
    Task<string> AuthorizeDownloadAsync(BackgroundJob job, CancellationToken ct);
}

public sealed class PermanentJobException(string message) : Exception(message);

public static class JobHandlerRegistration
{
    public static void AddJobHandler<T>(this IServiceCollection services, string jobType) where T : class, IJobHandler
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(jobType);
        if (services.Any(d => d.ServiceType == typeof(IJobHandler) && Equals(d.ServiceKey, jobType)))
        {
            throw new InvalidOperationException($"后台任务类型重复注册：{jobType}");
        }

        services.AddKeyedScoped<IJobHandler, T>(jobType);
        services.Configure<RetentionOptions>(options => options.RegisteredJobTypes.Add(jobType));
    }
}
