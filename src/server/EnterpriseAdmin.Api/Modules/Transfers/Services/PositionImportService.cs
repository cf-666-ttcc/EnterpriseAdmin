using System.Text.Json;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.Transfers.Dtos;
using EnterpriseAdmin.Api.Modules.Transfers.Entities;
using Microsoft.EntityFrameworkCore;
using static EnterpriseAdmin.Api.Modules.Transfers.TransfersModule;

namespace EnterpriseAdmin.Api.Modules.Transfers.Services;

internal sealed class PositionImportService(AppDbContext db, PositionTransfers transfers, IPositionOperations positions,
    IFileReferences files, IAuditWriter audit, TimeProvider clock)
{
    // This commit is the recovery boundary. A later lease may only rebuild the result from WrittenJson.
    internal async Task<WrittenRow[]> CommitAsync(BackgroundJob job, Guid id, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(global::System.Data.IsolationLevel.Serializable, ct);
        var batch = await db.Set<TransferBatch>()
            .FromSqlInterpolated($"SELECT * FROM transfer_batches WHERE \"Id\" = {id} FOR UPDATE")
            .SingleAsync(b => b.JobId == job.Id && b.OwnerId == job.OwnerId, ct);
        if (batch.CompletedAtUtc.HasValue)
            return JsonSerializer.Deserialize<WrittenRow[]>(batch.WrittenJson!)!;

        var (actor, scope) = await transfers.AccessAsync(job.OwnerId, false, ct);
        var (_, digest, rows, errors) = await transfers.ReadAsync(job.OwnerId, batch.FileId, batch.Version, scope, ct, id);
        if (digest != batch.Digest) throw new PermanentJobException("源文件已变化，请重新预览");
        if (errors.Length > 0)
        {
            batch.ErrorsJson = JsonSerializer.Serialize(errors);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw new PermanentJobException($"第 {errors[0].Line} 行 {errors[0].Field} {errors[0].Suggestion}，整批未写入");
        }

        var trace = job.CorrelationId ?? job.Id.ToString();
        var written = rows.Select(row => new WrittenRow(row.Line,
            positions.StageCreation(job.OwnerId, actor.DisplayName, trace, row.Request))).ToArray();
        batch.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
        batch.WrittenJson = JsonSerializer.Serialize(written);
        batch.ErrorsJson = "[]";
        await files.ReleaseSourceAsync(batch.FileId, PositionTransfers.Source(id), ct);
        audit.Stage(job.OwnerId, actor.DisplayName, PositionsImport, "TransferBatch", id.ToString(), "Success", trace,
            new Dictionary<string, object?>
            {
                ["jobId"] = job.Id,
                ["jobType"] = PositionsImport,
                ["batchId"] = id,
                ["rowCount"] = written.Length,
                ["fileId"] = batch.FileId
            });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return written;
    }
}
