using System.Globalization;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Transfers.Dtos;
using EnterpriseAdmin.Api.Modules.Transfers.Entities;
using EnterpriseAdmin.Api.Modules.Transfers.Services;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using AppJob = EnterpriseAdmin.Api.Modules.Jobs.Entities.BackgroundJob;

namespace EnterpriseAdmin.Api.Modules.Transfers.Jobs;

internal sealed class PositionsTransferJobs(
    JobExecutionHelper runner,
    PositionTransfers transfers,
    PositionImportService imports,
    IPositionOperations positions,
    IOptions<ExportsOptions> limits,
    IAuditWriter audit)
{
    [Queue("heavy")]
    public Task RunExportAsync(Guid jobId, CancellationToken ct) =>
        runner.RunAsync(jobId, ExecuteExportAsync, ct);

    [Queue("heavy")]
    public Task RunImportAsync(Guid jobId, CancellationToken ct) =>
        runner.RunAsync(jobId, ExecuteImportAsync, ct);

    public Task RunErrorReportAsync(Guid jobId, CancellationToken ct) =>
        runner.RunAsync(jobId, ExecuteErrorReportAsync, ct);

    private async Task<JobFile?> ExecuteExportAsync(AppJob job, CancellationToken ct)
    {
        try
        {
            var payload = JsonSerializer.Deserialize<ExportPayload>(job.PayloadJson!)!;
            var (actor, scope) = await transfers.AccessAsync(new TransferAccessQuery(job.OwnerId, Export: true), ct);
            PositionTransfers.RequireCoverage(new TransferScopeCoverageQuery(scope, payload.Scope, actor.DepartmentId));
            var filter = payload.Filter;
            var frozen = new EffectiveDataScope(true, payload.Scope.IsCompanyWide, false, payload.Scope.AllowedDepartmentIds.ToHashSet());
            var query = positions.QueryForExport(new PositionExportQuery(new PositionQueryContext(
                actor,
                frozen,
                new PositionListFilters(
                    DepartmentId: filter.DepartmentId,
                    IsActive: filter.IsActive,
                    Keyword: filter.Keyword,
                    SortBy: filter.SortBy,
                    SortDir: filter.SortDir,
                    Category: filter.Category,
                    CreatedFromUtc: filter.CreatedFromUtc,
                    CreatedToUtc: filter.CreatedToUtc))));
            if (filter.Ids != null) query = query.Where(p => filter.Ids.Contains(p.Id));
            var rows = await query.Take(limits.Value.MaxRows + 1).ToListAsync(ct);
            if (rows.Count > limits.Value.MaxRows)
                throw new PermanentJobException($"超过 {limits.Value.MaxRows} 行，请缩小筛选范围");
            if (filter.Ids != null && rows.Count != filter.Ids.Length)
                throw new PermanentJobException("选择的岗位或授权已变化，请刷新后重新选择");

            audit.Stage(
                new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                    job.OwnerId,
                    actor.DisplayName,
                    TransfersModule.PositionsExport,
                    "BackgroundJob",
                    job.Id.ToString(),
                    "Success",
                    job.CorrelationId ?? job.Id.ToString(),
                    new Dictionary<string, object?>
                    {
                        ["rowCount"] = rows.Count
                    }
                )
            );
            return Csv($"positions-v1-{rows.Count}.csv", rows.Select(r => CsvSecurityHelper.BuildRow(
                r.Code, r.Name, r.Department, r.SortOrder.ToString(CultureInfo.InvariantCulture))).Prepend(PositionCsv.Header));
        }
        catch (ApiException ex)
        {
            throw new PermanentJobException(ex.Message);
        }
    }

    private async Task<JobFile?> ExecuteImportAsync(AppJob job, CancellationToken ct)
    {
        try
        {
            var id = JsonSerializer.Deserialize<Guid>(job.PayloadJson!);
            var written = await imports.CommitAsync(new PositionImportCommitCommand(
                job.OwnerId, job.Id, id, job.CorrelationId), ct);
            return Csv($"positions-created-{written.Length}.csv", written.Select(r => CsvSecurityHelper.BuildRow(
                r.Line.ToString(CultureInfo.InvariantCulture), r.PositionId.ToString())).Prepend("line,positionId"));
        }
        catch (ApiException ex)
        {
            throw new PermanentJobException(ex.Message);
        }
    }

    private async Task<JobFile?> ExecuteErrorReportAsync(AppJob job, CancellationToken ct)
    {
        try
        {
            var id = JsonSerializer.Deserialize<Guid>(job.PayloadJson!);
            var preview = await transfers.GetAsync(new PositionBatchQuery(job.OwnerId, id), ct);
            return Csv("position-errors.csv", preview.Errors.Select(e => CsvSecurityHelper.BuildRow(
                e.Line.ToString(CultureInfo.InvariantCulture), e.Field, e.Code, e.Suggestion)).Prepend("line,field,code,suggestion"));
        }
        catch (ApiException ex)
        {
            throw new PermanentJobException(ex.Message);
        }
    }

    private static JobFile Csv(string name, IEnumerable<string> lines) =>
        new(Guid.CreateVersion7(), name, "text/csv; charset=utf-8", new MemoryStream(CsvSecurityHelper.BuildUtf8Csv(lines)));
}

internal sealed class PositionsTransferResultAccess(PositionTransfers transfers) : IJobResultAccess
{
    public Task<IReadOnlyDictionary<Guid, JobResultDecision>> EvaluateDownloadsAsync(
        Guid ownerId,
        string jobType,
        IReadOnlyList<JobResultRequest> results,
        CancellationToken ct) =>
        transfers.EvaluateDownloadsAsync(new PositionJobResultAccessQuery(ownerId, jobType, results), ct);
}

internal sealed class PositionsImportRetryDispatcher(
    PositionTransfers transfers,
    UserJobDispatcher queue) : IJobRetryDispatcher
{
    public async Task<JobRetryDispatch> AuthorizeRetryAsync(AppJob job, Guid actorId, CancellationToken ct)
    {
        var batchId = JsonSerializer.Deserialize<Guid>(job.PayloadJson!);
        var actorName = await transfers.AuthorizeImportRetryAsync(
            new AuthorizePositionImportRetryQuery(actorId, batchId), ct);
        return new JobRetryDispatch(actorName, jobId =>
            queue.DispatchToHangfire<PositionsTransferJobs>(
                jobId,
                (j, jid, token) => j.RunImportAsync(jid, token),
                queue: "heavy"));
    }
}
