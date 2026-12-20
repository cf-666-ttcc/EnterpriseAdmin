using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Transfers.Dtos;
using EnterpriseAdmin.Api.Modules.Transfers.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Transfers.Services;

internal sealed class PositionImportAuditTraceProvider(
    AppDbContext db,
    PositionTransfers transfers,
    IAuditJobTraceReader jobTraceReader,
    IModuleStateProvider? moduleStates = null) : IAuditTraceProvider
{
    private static readonly JobResultFileEntryDto EmptyFile = new(false, null, "NotGenerated", false, null, null, null);

    public int Order => 10;

    public async Task<AuditTraceContribution?> TryResolveAsync(AuditTraceContext context, CancellationToken ct)
    {
        var ev = context.Event;
        Guid? batchId = null;
        Guid? hintJobId = null;

        if (string.Equals(ev.ResourceType, TransfersModule.ResourceType, StringComparison.OrdinalIgnoreCase))
        {
            if (Guid.TryParse(ev.ResourceId, out var parsedResId))
            {
                batchId = parsedResId;
            }
            else if (context.Metadata.TryGetValue("batchId", out var rawBatchId) && Guid.TryParse(rawBatchId, out var parsedMetaBatch))
            {
                batchId = parsedMetaBatch;
            }

            if (context.Metadata.TryGetValue("jobId", out var rawJobId) && Guid.TryParse(rawJobId, out var parsedJobId))
            {
                hintJobId = parsedJobId;
            }
        }
        else if (string.Equals(ev.ResourceType, "BackgroundJob", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(ev.ResourceId, out var bgJobId))
        {
            context.Metadata.TryGetValue("jobType", out var jobType);
            var isImportOrReport = string.Equals(jobType, TransfersModule.PositionsImport, StringComparison.Ordinal)
                || string.Equals(jobType, TransfersModule.Report, StringComparison.Ordinal);

            if (isImportOrReport)
            {
                hintJobId = bgJobId;
                var matchedBatchId = await db.Set<TransferBatch>()
                    .AsNoTracking()
                    .Where(b => b.JobId == bgJobId)
                    .Select(b => (Guid?)b.Id)
                    .FirstOrDefaultAsync(ct);

                if (!matchedBatchId.HasValue && context.Metadata.TryGetValue("batchId", out var rawBatch) && Guid.TryParse(rawBatch, out var parsedMeta))
                {
                    matchedBatchId = parsedMeta;
                }

                if (!matchedBatchId.HasValue)
                {
                    return null;
                }

                batchId = matchedBatchId;
            }
            else
            {
                var matchedBatchId = await db.Set<TransferBatch>()
                    .AsNoTracking()
                    .Where(b => b.JobId == bgJobId)
                    .Select(b => (Guid?)b.Id)
                    .FirstOrDefaultAsync(ct);

                if (!matchedBatchId.HasValue)
                {
                    return null;
                }

                batchId = matchedBatchId;
                hintJobId = bgJobId;
            }
        }
        else
        {
            return null;
        }

        if (!batchId.HasValue)
        {
            var unlinked = new PositionImportTraceDto(
                BatchId: null,
                LinkStatus: "Unrecorded",
                EnqueueOutcome: "Unrecorded",
                BusinessOutcome: "Unrecorded",
                BatchAccessStatus: "Unavailable",
                BatchDetail: null,
                ImportJob: null,
                ErrorReportJob: null,
                ResultFile: EmptyFile,
                ErrorReportFile: EmptyFile);

            return new AuditTraceContribution(
                ChainType: "PositionImport",
                CorrelationStatus: "Unrecorded",
                PrimaryResourceType: TransfersModule.ResourceType,
                PrimaryResourceId: ev.ResourceId,
                JobId: hintJobId,
                ScheduleRunId: null,
                RelatedResourceKeys: [],
                PositionImport: unlinked);
        }

        var batch = await db.Set<TransferBatch>()
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.Id == batchId.Value, ct);

        if (batch is null)
        {
            JobTraceDto? fallbackJob = hintJobId.HasValue
                ? await jobTraceReader.GetJobTraceAsync(new JobTraceQuery(hintJobId.Value, context.ViewerUserId), ct)
                : null;

            var missingTrace = new PositionImportTraceDto(
                BatchId: batchId,
                LinkStatus: "BatchNotFound",
                EnqueueOutcome: hintJobId.HasValue ? "Confirmed" : "Unrecorded",
                BusinessOutcome: "Unrecorded",
                BatchAccessStatus: "Unavailable",
                BatchDetail: null,
                ImportJob: fallbackJob,
                ErrorReportJob: null,
                ResultFile: fallbackJob?.ResultFile ?? EmptyFile,
                ErrorReportFile: EmptyFile);

            var missingKeys = new List<AuditResourceKey>
            {
                new(TransfersModule.ResourceType, batchId.Value.ToString())
            };
            if (hintJobId.HasValue)
            {
                missingKeys.Add(new("BackgroundJob", hintJobId.Value.ToString()));
            }

            return new AuditTraceContribution(
                ChainType: "PositionImport",
                CorrelationStatus: fallbackJob is not null ? "Linked" : "Unrecorded",
                PrimaryResourceType: TransfersModule.ResourceType,
                PrimaryResourceId: batchId.Value.ToString(),
                JobId: hintJobId,
                ScheduleRunId: null,
                RelatedResourceKeys: missingKeys,
                PositionImport: missingTrace);
        }

        var importJobId = batch.JobId ?? hintJobId;
        JobTraceDto? importJob = importJobId.HasValue
            ? await jobTraceReader.GetJobTraceAsync(new JobTraceQuery(importJobId.Value, context.ViewerUserId), ct)
            : null;

        var errorReportJobId = await jobTraceReader.FindLatestJobIdByDedupKeyAsync(
            new JobDeduplicationQuery(batch.OwnerId, TransfersModule.Report, batch.Id.ToString()), ct);
        JobTraceDto? errorReportJob = errorReportJobId.HasValue
            ? await jobTraceReader.GetJobTraceAsync(new JobTraceQuery(errorReportJobId.Value, context.ViewerUserId), ct)
            : null;

        var (batchAccessStatus, batchDetail) = await EvaluateBatchAccessAsync(batch, context.ViewerUserId, ct);

        var enqueueOutcome = batch.JobId.HasValue ? "Confirmed" : "PreviewOnly";
        var businessOutcome = ResolveBusinessOutcome(batch, importJob);

        var trace = new PositionImportTraceDto(
            BatchId: batch.Id,
            LinkStatus: "Linked",
            EnqueueOutcome: enqueueOutcome,
            BusinessOutcome: businessOutcome,
            BatchAccessStatus: batchAccessStatus,
            BatchDetail: batchDetail,
            ImportJob: importJob,
            ErrorReportJob: errorReportJob,
            ResultFile: importJob?.ResultFile ?? EmptyFile,
            ErrorReportFile: errorReportJob?.ResultFile ?? EmptyFile);

        var relatedKeys = new List<AuditResourceKey>
        {
            new(TransfersModule.ResourceType, batch.Id.ToString())
        };
        if (importJobId.HasValue)
        {
            relatedKeys.Add(new("BackgroundJob", importJobId.Value.ToString()));
        }
        if (errorReportJobId.HasValue)
        {
            relatedKeys.Add(new("BackgroundJob", errorReportJobId.Value.ToString()));
        }

        return new AuditTraceContribution(
            ChainType: "PositionImport",
            CorrelationStatus: "Linked",
            PrimaryResourceType: TransfersModule.ResourceType,
            PrimaryResourceId: batch.Id.ToString(),
            JobId: importJobId,
            ScheduleRunId: null,
            RelatedResourceKeys: relatedKeys,
            PositionImport: trace);
    }

    public async Task<AuditEvent?> TryFindAnchorEventAsync(AuditResourceKey reference, CancellationToken ct)
    {
        if (string.Equals(reference.ResourceType, AuditReferenceTypes.TransferBatch, StringComparison.Ordinal)
            && Guid.TryParse(reference.ResourceId, out var batchId))
        {
            return await FindAnchorForBatchAsync(batchId, ct);
        }

        if (string.Equals(reference.ResourceType, AuditReferenceTypes.BackgroundJob, StringComparison.Ordinal)
            && Guid.TryParse(reference.ResourceId, out var jobId))
        {
            var batchIdForJob = await db.Set<TransferBatch>()
                .AsNoTracking()
                .Where(b => b.JobId == jobId)
                .Select(b => (Guid?)b.Id)
                .FirstOrDefaultAsync(ct);

            if (batchIdForJob.HasValue)
            {
                return await FindAnchorForBatchAsync(batchIdForJob.Value, ct);
            }
        }

        return null;
    }

    private async Task<AuditEvent?> FindAnchorForBatchAsync(Guid batchId, CancellationToken ct)
    {
        var idText = batchId.ToString();
        var events = await db.AuditEvents
            .AsNoTracking()
            .Where(a => a.ResourceType == TransfersModule.ResourceType && a.ResourceId == idText)
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.Id)
            .Take(20)
            .ToListAsync(ct);

        return events.FirstOrDefault(a => string.Equals(a.Action, "positions.confirm", StringComparison.Ordinal))
            ?? events.FirstOrDefault(a => string.Equals(a.Action, TransfersModule.PositionsImport, StringComparison.Ordinal))
            ?? events.FirstOrDefault();
    }

    private async Task<(string AccessStatus, PositionImportBatchSummaryDto? Detail)> EvaluateBatchAccessAsync(
        TransferBatch batch,
        Guid viewerUserId,
        CancellationToken ct)
    {
        if (moduleStates is not null && !await moduleStates.IsEnabledAsync(TransfersModule.ModuleKey, ct))
        {
            return ("ModuleDisabled", null);
        }

        if (batch.OwnerId != viewerUserId)
        {
            return ("Restricted", null);
        }

        try
        {
            var (actor, scope) = await transfers.AccessAsync(new TransferAccessQuery(viewerUserId, Export: false), ct);
            var snapshot = JsonSerializer.Deserialize<ExportScopeSnapshot>(batch.ScopeJson);
            if (snapshot is null)
            {
                return ("Unavailable", null);
            }
            PositionTransfers.RequireCoverage(new TransferScopeCoverageQuery(scope, snapshot, actor.DepartmentId));
        }
        catch (ApiException ex) when (ex.StatusCode is 403 or 404)
        {
            return ("Restricted", null);
        }

        var errors = JsonSerializer.Deserialize<RowError[]>(batch.ErrorsJson) ?? [];
        var invalid = errors.Select(e => e.Line).Distinct().Count();
        var valid = Math.Max(0, batch.Total - invalid);
        var written = batch.CompletedAtUtc.HasValue ? batch.Total : 0;

        return ("Authorized", new PositionImportBatchSummaryDto(
            batch.FileName,
            batch.Version,
            batch.Total,
            valid,
            invalid,
            written,
            batch.ExpiresAtUtc,
            batch.CompletedAtUtc));
    }

    private static string ResolveBusinessOutcome(TransferBatch batch, JobTraceDto? importJob)
    {
        if (batch.CompletedAtUtc.HasValue)
        {
            return "Succeeded";
        }
        if (!batch.JobId.HasValue)
        {
            return "NotEnqueued";
        }
        if (importJob is null)
        {
            return "Unrecorded";
        }

        return importJob.Status switch
        {
            "Pending" => "EnqueuedPending",
            "Running" => "Running",
            "Failed" => "Failed",
            "Succeeded" => "Unrecorded",
            _ => "Unrecorded"
        };
    }
}
