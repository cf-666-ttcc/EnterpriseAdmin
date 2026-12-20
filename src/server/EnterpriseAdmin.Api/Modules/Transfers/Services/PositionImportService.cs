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
    internal async Task<WrittenRow[]> CommitAsync(PositionImportCommitCommand command, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(global::System.Data.IsolationLevel.Serializable, ct);
        var batch = await db.Set<TransferBatch>()
            .FromSqlInterpolated($"SELECT * FROM transfer_batches WHERE \"Id\" = {command.BatchId} FOR UPDATE")
            .SingleAsync(b => b.JobId == command.JobId && b.OwnerId == command.OwnerId, ct);
        if (batch.CompletedAtUtc.HasValue)
            return JsonSerializer.Deserialize<WrittenRow[]>(batch.WrittenJson!)!;

        var (actor, scope) = await transfers.AccessAsync(new TransferAccessQuery(command.OwnerId, Export: false), ct);
        var (_, digest, rows, errors) = await transfers.ReadAsync(
            new PositionImportReadCommand(command.OwnerId, batch.FileId, batch.Version, scope, command.BatchId), ct);
        if (digest != batch.Digest) throw new PermanentJobException("源文件已变化，请重新预览");
        if (errors.Length > 0)
        {
            batch.ErrorsJson = JsonSerializer.Serialize(errors);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            throw new PermanentJobException($"第 {errors[0].Line} 行 {errors[0].Field} {errors[0].Suggestion}，整批未写入");
        }

        var trace = command.CorrelationId ?? command.JobId.ToString();
        var written = rows.Select(row => new WrittenRow(row.Line,
            positions.StageCreation(new StagePositionCreationCommand(command.OwnerId, actor.DisplayName, trace, row.Request)))).ToArray();
        batch.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
        batch.WrittenJson = JsonSerializer.Serialize(written);
        batch.ErrorsJson = "[]";
        await files.ReleaseSourceAsync(new ReleaseFileSourceCommand(batch.FileId, PositionTransfers.Source(command.BatchId)), ct);
        audit.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                command.OwnerId,
                actor.DisplayName,
                PositionsImport,
                "TransferBatch",
                command.BatchId.ToString(),
                "Success",
                trace,
                new Dictionary<string, object?>
                {
                    ["jobId"] = command.JobId,
                    ["jobType"] = PositionsImport,
                    ["batchId"] = command.BatchId,
                    ["rowCount"] = written.Length,
                    ["fileId"] = batch.FileId
                }
            )
        );
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return written;
    }
}
