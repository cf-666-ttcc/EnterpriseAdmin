using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Domain service name representing the persistent background job queue.")]
public sealed class JobQueue(AppDbContext db, IJobWakeupSignal signal, TimeProvider timeProvider)
{
    public Task<Guid?> FindExistingAsync(Guid ownerId, string jobType, string dedupKey, CancellationToken ct) =>
        db.Jobs.Where(j => j.OwnerId == ownerId && j.JobType == jobType
                           && j.DeduplicationKey == dedupKey && j.Status != BackgroundJobStatus.Failed)
            .Select(j => (Guid?)j.Id)
            .Concat(db.JobReceipts.Where(r => r.OwnerId == ownerId && r.JobType == jobType && r.DeduplicationKey == dedupKey)
                .Select(r => (Guid?)r.Id))
            .SingleOrDefaultAsync(ct);

    public BackgroundJob StageEnqueue<T>(
        Guid ownerId,
        string jobType,
        T payload,
        string? dedupKey,
        string? correlationId = null,
        int? payloadVersion = null,
        Guid? scheduleRunId = null) =>
        StageRawEnqueue(ownerId, jobType, JsonSerializer.Serialize(payload), dedupKey, correlationId, payloadVersion, scheduleRunId);

    public BackgroundJob StageRawEnqueue(
        Guid ownerId,
        string jobType,
        string? payloadJson,
        string? dedupKey,
        string? correlationId = null,
        int? payloadVersion = null,
        Guid? scheduleRunId = null)
    {
        var utcNow = timeProvider.GetUtcNow().UtcDateTime;
        var currentActivity = Activity.Current;
        var traceParent = currentActivity?.Id;
        var resolvedCorrelationId = !string.IsNullOrWhiteSpace(correlationId)
            ? correlationId
            : currentActivity?.TraceId.ToString();

        var job = new BackgroundJob
        {
            Id = Guid.CreateVersion7(),
            JobType = jobType,
            OwnerId = ownerId,
            DeduplicationKey = dedupKey,
            PayloadJson = payloadJson,
            PayloadVersion = payloadVersion,
            ScheduleRunId = scheduleRunId,
            TraceParent = traceParent is { Length: > 128 } ? traceParent[..128] : traceParent,
            CorrelationId = resolvedCorrelationId is { Length: > 128 } ? resolvedCorrelationId[..128] : resolvedCorrelationId,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        db.Jobs.Add(job);
        return job;
    }

    public void NotifyCommitted(string jobType) => signal.Notify(jobType);

    public async Task<Guid> EnqueueAsync<T>(
        Guid ownerId,
        string jobType,
        T payload,
        string? dedupKey,
        CancellationToken ct,
        string? correlationId = null,
        int? payloadVersion = null,
        Guid? scheduleRunId = null)
    {
        if (dedupKey is not null && await FindExistingAsync(ownerId, jobType, dedupKey, ct) is Guid priorId)
            return priorId;

        var job = StageEnqueue(ownerId, jobType, payload, dedupKey, correlationId, payloadVersion, scheduleRunId);
        try
        {
            await db.SaveChangesAsync(ct);
            signal.Notify(jobType);
            return job.Id;
        }
        catch (DbUpdateException ex) when (dedupKey is not null
            && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(job).State = EntityState.Detached;
            if (await FindExistingAsync(ownerId, jobType, dedupKey, ct) is Guid existingId)
            {
                return existingId;
            }
            throw;
        }
    }
}
