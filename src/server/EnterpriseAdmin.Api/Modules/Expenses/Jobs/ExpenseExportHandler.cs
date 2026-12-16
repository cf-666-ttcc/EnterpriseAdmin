using EnterpriseAdmin.Api.Common.Models;
using System.Text;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Expenses.Jobs;

public sealed record ExpenseExportJobPayload(
    string? Status,
    bool? MineOnly,
    string? Keyword,
    ExportScopeSnapshot? ScopeSnapshot);

internal sealed class ExpenseExportHandler(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    IAuditWriter auditWriter,
    IOptions<ExportsOptions> options,
    TimeProvider? timeProvider = null) : IJobHandler, IJobResultAccess
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    public const string JobType = "ExpenseExport";

    public async Task AuthorizeRetryAsync(BackgroundJob job, CancellationToken ct)
    {
        var (_, effective) = await authScope.EvaluateExpenseExportScopeAsync(job.OwnerId, ct);
        if (!effective.HasPermission)
        {
            throw ApiException.Forbidden("EXPORT_PERMISSION_REVOKED", "导出权限已变更或撤销，无法重试导出任务");
        }
    }

    public async Task<IReadOnlyDictionary<Guid, JobResultDecision>> EvaluateDownloadsAsync(
        Guid ownerId, string jobType, IReadOnlyList<JobResultRequest> results, CancellationToken ct)
    {
        var (ctx, effective) = await authScope.EvaluateExpenseExportScopeAsync(ownerId, ct);
        if (!effective.HasPermission)
        {
            throw ApiException.Forbidden("EXPORT_PERMISSION_REVOKED", "导出权限已变更或撤销，无法下载历史导出文件");
        }

        return results.ToDictionary(r => r.Id, r =>
        {
            var snapshot = ReadPayload(r.PayloadJson)?.ScopeSnapshot;
            return new JobResultDecision(ctx.DisplayName, snapshot is not null && !effective.Covers(snapshot, ctx.DepartmentId)
                ? ApiException.Forbidden("EXPORT_SCOPE_NARROWED", "导出数据范围已缩小，无法下载历史更宽范围的导出文件") : null);
        });
    }

    private static ExpenseExportJobPayload? ReadPayload(string? json) =>
        string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ExpenseExportJobPayload>(json);

    public async Task<JobFile?> ExecuteAsync(BackgroundJob job, CancellationToken ct)
    {
        // Re-check current permissions at execution time (read ∩ export)
        var (ctx, effective) = await authScope.EvaluateExpenseExportScopeAsync(job.OwnerId, ct);
        if (!effective.HasPermission)
        {
            throw new InvalidOperationException("导出权限已被撤销，拒绝生成导出文件。");
        }

        var exportPayload = ReadPayload(job.PayloadJson);

        // Persist the actual effective scope snapshot used during export for download-time narrowing checks
        job.PayloadJson = JsonSerializer.Serialize(new ExpenseExportJobPayload(
            exportPayload?.Status,
            exportPayload?.MineOnly,
            exportPayload?.Keyword,
            effective.ToSnapshot()));

        var query = ExpenseScope.Query(
            db,
            job.OwnerId,
            effective);

        if (exportPayload?.MineOnly == true)
        {
            query = query.Where(e => e.ApplicantId == job.OwnerId);
        }

        if (!string.IsNullOrWhiteSpace(exportPayload?.Status)
            && Enum.TryParse<ExpenseStatus>(exportPayload.Status, ignoreCase: true, out var statusFilter)
            && Enum.IsDefined(statusFilter))
        {
            query = query.Where(e => e.Status == statusFilter);
        }

        if (!string.IsNullOrWhiteSpace(exportPayload?.Keyword))
        {
            var kw = SearchPattern.ContainsLiteral(exportPayload.Keyword.Trim());
            query = query.Where(e => EF.Functions.ILike(e.Reason, kw, "!") || EF.Functions.ILike(e.Applicant.DisplayName, kw, "!"));
        }

        var maxRows = options.Value.MaxRows;
        // Project only required columns (never pull sensitive ApplicationUser columns like PasswordHash)
        var items = query
            .OrderByDescending(e => e.CreatedAtUtc)
            .ThenByDescending(e => e.Id)
            .Take(maxRows + 1)
            .Select(e => new
            {
                e.Id,
                ApplicantName = e.Applicant.DisplayName,
                DepartmentName = e.DepartmentSnapshot.Name,
                e.Amount,
                e.Currency,
                e.Status,
                e.Reason,
                e.CreatedAtUtc
            })
            .AsAsyncEnumerable();

        var content = new FileStream(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.tmp"),
            FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose);
        try
        {
            await using var writer = new StreamWriter(content, new UTF8Encoding(true), 16384, leaveOpen: true) { NewLine = "\r\n" };
            await writer.WriteLineAsync(CsvSecurityHelper.BuildRow("ID", "申请人", "部门", "金额", "币种", "状态", "事由", "创建时间(UTC)"));
            var count = 0;
            await foreach (var e in items.WithCancellation(ct))
            {
                if (++count > maxRows)
                    throw new PermanentJobException($"导出结果超过 {maxRows} 行，请缩小筛选范围后重新导出。");
                var line = CsvSecurityHelper.BuildRow(e.Id.ToString(), e.ApplicantName, e.DepartmentName,
                    MoneyValidator.FormatAmount(e.Amount), e.Currency, e.Status.ToString(), e.Reason, e.CreatedAtUtc.ToString("O"));
                await writer.WriteLineAsync(line.AsMemory(), ct);
            }
            await writer.FlushAsync(ct);
            content.Position = 0;
            var fileId = Guid.CreateVersion7();
            var auditTraceId = !string.IsNullOrWhiteSpace(job.CorrelationId) ? job.CorrelationId : job.Id.ToString();
            auditWriter.Stage(job.OwnerId, ctx.DisplayName, ExpensesModule.Export, "BackgroundJob", job.Id.ToString(), "Success", auditTraceId,
                new Dictionary<string, object?> { ["fileId"] = fileId, ["jobType"] = job.JobType });
            return new JobFile(fileId, $"expenses-export-{_timeProvider.GetUtcNow().UtcDateTime:yyyyMMddHHmmss}.csv", "text/csv; charset=utf-8", content);
        }
        catch
        {
            await content.DisposeAsync();
            throw;
        }
    }
}
