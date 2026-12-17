using System.Globalization;
using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Transfers.Services;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Transfers.Dtos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Transfers.Jobs;

internal sealed class ExportHandler(PositionTransfers transfers, IPositionOperations positions,
    IOptions<ExportsOptions> limits, IAuditWriter audit) : TransferHandler(transfers)
{
    protected override async Task<JobFile> ExecuteCsvAsync(BackgroundJob job, CancellationToken ct)
    {
        var payload = JsonSerializer.Deserialize<ExportPayload>(job.PayloadJson!)!;
        var (actor, scope) = await Transfers.AccessAsync(job.OwnerId, true, ct);
        PositionTransfers.RequireCoverage(scope, payload.Scope, actor.DepartmentId);
        var filter = payload.Filter;
        var frozen = new EffectiveDataScope(true, payload.Scope.IsCompanyWide, false, payload.Scope.AllowedDepartmentIds.ToHashSet());
        var query = positions.QueryForExport(
            actor,
            frozen,
            filter.DepartmentId,
            filter.IsActive,
            filter.Keyword,
            filter.SortBy,
            filter.SortDir,
            filter.Category,
            filter.CreatedFromUtc,
            filter.CreatedToUtc);
        if (filter.Ids != null) query = query.Where(p => filter.Ids.Contains(p.Id));
        var rows = await query.Take(limits.Value.MaxRows + 1).ToListAsync(ct);
        if (rows.Count > limits.Value.MaxRows)
            throw new PermanentJobException($"超过 {limits.Value.MaxRows} 行，请缩小筛选范围");
        if (filter.Ids != null && rows.Count != filter.Ids.Length)
            throw new PermanentJobException("选择的岗位或授权已变化，请刷新后重新选择");
        audit.Stage(job.OwnerId, actor.DisplayName, TransfersModule.PositionsExport, "BackgroundJob", job.Id.ToString(), "Success",
            job.CorrelationId ?? job.Id.ToString(), new Dictionary<string, object?> { ["rowCount"] = rows.Count });
        return Csv($"positions-v1-{rows.Count}.csv", rows.Select(r => CsvSecurityHelper.BuildRow(
            r.Code, r.Name, r.Department, r.SortOrder.ToString(CultureInfo.InvariantCulture))).Prepend(PositionCsv.Header));
    }
}
