using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

internal sealed class FileCleanupJobHandler(
    AppDbContext db,
    IAuthorizationScopeService auth,
    TimeProvider clock,
    IEnumerable<FailedSourceRetention> policies,
    ILogger<FileCleanupJobHandler> logger,
    IFileStorage? storage = null) : IJobHandler
{
    public const string JobType = "jobs.file_cleanup";

    public async Task AuthorizeRetryAsync(BackgroundJob job, CancellationToken ct) =>
        await auth.GetCurrentUserContextAsync(job.OwnerId, ct);

    public async Task<JobFile?> ExecuteAsync(BackgroundJob job, CancellationToken ct)
    {
        if (storage is null)
        {
            throw new PermanentJobException("当前环境未启用文件存储服务，无法执行过期文件清理");
        }

        await JobWorkerService.CleanupExpiredFilesAsync(db, storage, clock.GetUtcNow().UtcDateTime, ct, logger, policies);
        return null;
    }
}
