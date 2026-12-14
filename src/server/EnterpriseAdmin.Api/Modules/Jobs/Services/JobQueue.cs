using System.Text.Json;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public sealed class JobQueue(AppDbContext db)
{
    public Task<Guid?> FindExistingAsync(Guid ownerId, string jobType, string dedupKey, CancellationToken ct) =>
        db.Jobs.Where(j => j.OwnerId == ownerId && j.JobType == jobType
                           && j.DeduplicationKey == dedupKey && j.Status != BackgroundJobStatus.Failed)
            .Select(j => (Guid?)j.Id).SingleOrDefaultAsync(ct);

    public async Task<Guid> EnqueueAsync<T>(Guid ownerId, string jobType, T payload, string? dedupKey, CancellationToken ct)
    {
        var utcNow = DateTime.UtcNow;
        var job = new BackgroundJob
        {
            Id = Guid.NewGuid(),
            JobType = jobType,
            OwnerId = ownerId,
            DeduplicationKey = dedupKey,
            PayloadJson = JsonSerializer.Serialize(payload),
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow
        };
        db.Jobs.Add(job);
        try
        {
            await db.SaveChangesAsync(ct);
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
