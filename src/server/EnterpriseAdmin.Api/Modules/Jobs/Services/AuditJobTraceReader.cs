using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

internal sealed class AuditJobTraceReader(
    AppDbContext db,
    IServiceProvider services,
    TimeProvider clock,
    IFileStorage? fileStorage = null,
    IModuleStateProvider? moduleStates = null) : IAuditJobTraceReader, IAuditTraceProvider
{
    public int Order => 100;

    public async Task<Guid?> FindLatestJobIdByDedupKeyAsync(JobDeduplicationQuery query, CancellationToken ct)
    {
        return await db.Jobs
            .AsNoTracking()
            .Where(j => j.OwnerId == query.OwnerId && j.JobType == query.JobType && j.DeduplicationKey == query.DeduplicationKey)
            .OrderByDescending(j => j.CreatedAtUtc)
            .ThenByDescending(j => j.Id)
            .Select(j => (Guid?)j.Id)
            .FirstOrDefaultAsync(ct);
    }

    public async Task<JobTraceDto?> GetJobTraceAsync(JobTraceQuery query, CancellationToken ct)
    {
        var jobId = query.JobId;
        var viewerUserId = query.ViewerUserId;
        var job = await db.Jobs
            .AsNoTracking()
            .FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job is null)
        {
            return null;
        }

        var attempts = await db.JobExecutions
            .AsNoTracking()
            .Where(e => e.JobId == jobId)
            .OrderBy(e => e.StartedAtUtc)
            .ThenBy(e => e.Id)
            .Select(e => new JobExecutionAttemptDto(
                e.Id,
                e.RetryGeneration,
                e.AttemptNumber,
                e.TriggerKind,
                e.TriggeredById,
                e.HangfireJobId,
                e.Status,
                e.TraceId,
                e.ResultFileId,
                e.ErrorCode,
                SafeErrorSummary.SanitizeNullable(e.ErrorSummary, SafeErrorSummary.GenericJobExecutionFailure),
                e.StartedAtUtc,
                e.FinishedAtUtc))
            .ToListAsync(ct);

        var isOwnerViewer = job.OwnerId == viewerUserId;
        var resultFile = await EvaluateResultFileAsync(job, viewerUserId, isOwnerViewer, ct);

        return new JobTraceDto(
            job.Id,
            job.JobType,
            job.Status.ToString(),
            job.Progress,
            Math.Max(1, job.RetryGeneration),
            job.CorrelationId,
            job.HangfireJobId,
            SafeErrorSummary.SanitizeNullable(job.ErrorMessage, SafeErrorSummary.GenericJobExecutionFailure),
            job.CreatedAtUtc,
            job.UpdatedAtUtc,
            isOwnerViewer,
            CanOpenJob: isOwnerViewer,
            ResultFile: resultFile,
            Attempts: attempts);
    }

    public async Task<AuditTraceContribution?> TryResolveAsync(AuditTraceContext context, CancellationToken ct)
    {
        Guid? jobId = null;
        if (string.Equals(context.Event.ResourceType, "BackgroundJob", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(context.Event.ResourceId, out var resJobId))
        {
            jobId = resJobId;
        }
        else if (context.Metadata.TryGetValue("jobId", out var rawJobId)
            && Guid.TryParse(rawJobId, out var metaJobId))
        {
            jobId = metaJobId;
        }

        if (!jobId.HasValue)
        {
            return null;
        }

        var jobTrace = await GetJobTraceAsync(new JobTraceQuery(jobId.Value, context.ViewerUserId), ct);
        var keys = new List<AuditResourceKey>
        {
            new("BackgroundJob", jobId.Value.ToString())
        };

        return new AuditTraceContribution(
            ChainType: "BackgroundJob",
            CorrelationStatus: jobTrace is not null ? "Linked" : "Unrecorded",
            PrimaryResourceType: "BackgroundJob",
            PrimaryResourceId: jobId.Value.ToString(),
            JobId: jobId.Value,
            ScheduleRunId: null,
            RelatedResourceKeys: keys,
            BackgroundJob: jobTrace);
    }

    public async Task<AuditEvent?> TryFindAnchorEventAsync(AuditResourceKey reference, CancellationToken ct)
    {
        if (!string.Equals(reference.ResourceType, AuditReferenceTypes.BackgroundJob, StringComparison.Ordinal)
            || !Guid.TryParse(reference.ResourceId, out var jobId))
        {
            return null;
        }

        var idText = jobId.ToString();
        var direct = await db.AuditEvents
            .AsNoTracking()
            .Where(a => a.ResourceType == "BackgroundJob" && a.ResourceId == idText)
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.Id)
            .FirstOrDefaultAsync(ct);
        if (direct is not null)
        {
            return direct;
        }

        var job = await db.Jobs
            .AsNoTracking()
            .Where(j => j.Id == jobId)
            .Select(j => new { j.CorrelationId })
            .FirstOrDefaultAsync(ct);
        if (job is not null && !string.IsNullOrWhiteSpace(job.CorrelationId))
        {
            return await db.AuditEvents
                .AsNoTracking()
                .Where(a => a.TraceId == job.CorrelationId)
                .OrderByDescending(a => a.CreatedAtUtc)
                .ThenByDescending(a => a.Id)
                .FirstOrDefaultAsync(ct);
        }

        return null;
    }

    private async Task<JobResultFileEntryDto> EvaluateResultFileAsync(
        BackgroundJob job,
        Guid viewerUserId,
        bool isOwnerViewer,
        CancellationToken ct)
    {
        if (!job.ResultFileId.HasValue)
        {
            return new JobResultFileEntryDto(false, null, "NotGenerated", false, null, null, null);
        }

        if (moduleStates is not null
            && ModuleCatalog.GetOwnerModuleKeyForJobType(job.JobType) is { } ownerModule
            && !await moduleStates.IsEnabledAsync(ownerModule, ct))
        {
            return new JobResultFileEntryDto(true, job.ResultFileId, "ModuleDisabled", false, null, null, null);
        }

        if (!isOwnerViewer)
        {
            return new JobResultFileEntryDto(true, job.ResultFileId, "Restricted", false, null, null, null);
        }

        if (fileStorage is null || job.Status != BackgroundJobStatus.Succeeded)
        {
            return new JobResultFileEntryDto(true, job.ResultFileId, "Unavailable", false, null, null, null);
        }

        var access = services.GetKeyedService<IJobResultAccess>(job.JobType);
        if (access is null)
        {
            return new JobResultFileEntryDto(true, job.ResultFileId, "Unavailable", false, null, null, null);
        }

        var file = await db.Files
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.Id == job.ResultFileId.Value && f.OwnerId == job.OwnerId, ct);
        if (file is null)
        {
            return new JobResultFileEntryDto(false, job.ResultFileId, "Unavailable", false, null, null, null);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        if (!string.Equals(file.Status, "Active", StringComparison.OrdinalIgnoreCase)
            || (file.ExpiresAtUtc.HasValue && file.ExpiresAtUtc.Value <= now))
        {
            return new JobResultFileEntryDto(true, file.Id, "Expired", false, null, null, file.ExpiresAtUtc);
        }

        try
        {
            var decisions = await access.EvaluateDownloadsAsync(
                viewerUserId,
                job.JobType,
                [new JobResultRequest(job.Id, job.PayloadJson)],
                ct);
            if (!decisions.TryGetValue(job.Id, out var decision) || decision.Denial is not null)
            {
                return new JobResultFileEntryDto(true, file.Id, "Restricted", false, null, null, null);
            }
        }
        catch (ApiException ex) when (ex.StatusCode is StatusCodes.Status403Forbidden or StatusCodes.Status404NotFound)
        {
            return new JobResultFileEntryDto(true, file.Id, "Restricted", false, null, null, null);
        }

        return new JobResultFileEntryDto(
            Exists: true,
            FileId: file.Id,
            Status: "Available",
            CanDownload: true,
            DownloadUrl: $"/api/v1/jobs/{job.Id}/result",
            FileName: file.OriginalFileName,
            ExpiresAtUtc: file.ExpiresAtUtc);
    }
}
