using System.Globalization;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.Transfers.Dtos;
using EnterpriseAdmin.Api.Modules.Transfers.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Transfers.Jobs;

internal sealed class ScheduledPositionsExportJobHandler(
    PositionTransfers transfers,
    IPositionOperations positions,
    IOptions<ExportsOptions> limits,
    IFileReferences files,
    IAuditWriter audit) : IJobHandler, IJobResultAccess
{
    public static PayloadValidationResult ValidatePayload(string? payloadJson)
    {
        if (string.IsNullOrWhiteSpace(payloadJson))
        {
            return new PayloadValidationResult("{}");
        }

        ScheduledPositionsExportPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<ScheduledPositionsExportPayload>(payloadJson, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return new PayloadValidationResult(null, "定时岗位导出参数必须是合法的 JSON 对象");
        }

        if (payload is null)
        {
            return new PayloadValidationResult("{}");
        }

        string? normalizedTz = null;
        if (!string.IsNullOrWhiteSpace(payload.Timezone))
        {
            if (!SystemSettingValidator.TryNormalizeIanaTimezone(payload.Timezone, out var tz))
            {
                return new PayloadValidationResult(null, $"无效的 IANA 时区标识：{payload.Timezone}");
            }
            normalizedTz = tz;
        }

        string? normalizedLocale = null;
        if (!string.IsNullOrWhiteSpace(payload.Locale))
        {
            var loc = payload.Locale.Trim();
            if (!SystemSettingValidator.SupportedLocales.Contains(loc))
            {
                return new PayloadValidationResult(null, $"不支持的语言标识：{payload.Locale}");
            }
            normalizedLocale = loc;
        }

        var normalized = payload with
        {
            Keyword = string.IsNullOrWhiteSpace(payload.Keyword) ? null : payload.Keyword.Trim(),
            Category = string.IsNullOrWhiteSpace(payload.Category) ? null : payload.Category.Trim(),
            SortBy = string.IsNullOrWhiteSpace(payload.SortBy) ? null : payload.SortBy.Trim(),
            SortDir = string.IsNullOrWhiteSpace(payload.SortDir) ? null : payload.SortDir.Trim(),
            Timezone = normalizedTz,
            Locale = normalizedLocale
        };

        return new PayloadValidationResult(JsonSerializer.Serialize(normalized, JsonSerializerOptions.Web));
    }

    public async Task<JobFile?> ExecuteAsync(BackgroundJob job, CancellationToken ct)
    {
        if (!files.Enabled)
        {
            throw new PermanentJobException("文件服务未启用，无法执行定时岗位导出");
        }

        var payload = ParsePayloadOrThrow(job.PayloadJson);

        try
        {
            var (actor, scope) = await transfers.AccessAsync(job.OwnerId, export: true, ct);
            if (payload.DepartmentId.HasValue
                && !scope.IsCompanyWide
                && !scope.AllowedDepartmentIds.Contains(payload.DepartmentId.Value))
            {
                throw new PermanentJobException("负责人已无权导出目标部门的岗位数据");
            }

            var query = positions.QueryForExport(
                actor,
                scope,
                payload.DepartmentId,
                payload.IsActive,
                payload.Keyword,
                payload.SortBy,
                payload.SortDir,
                payload.Category);

            var rows = await query.Take(limits.Value.MaxRows + 1).ToListAsync(ct);
            if (rows.Count > limits.Value.MaxRows)
            {
                throw new PermanentJobException($"超过 {limits.Value.MaxRows} 行，请缩小筛选范围");
            }

            audit.Stage(
                job.OwnerId,
                actor.DisplayName,
                TransfersModule.ScheduledPositionsExport,
                "BackgroundJob",
                job.Id.ToString(),
                "Success",
                job.CorrelationId ?? job.Id.ToString(),
                new Dictionary<string, object?> { ["rowCount"] = rows.Count });

            var lines = rows
                .Select(r => CsvSecurityHelper.BuildRow(
                    r.Code,
                    r.Name,
                    r.Department,
                    r.SortOrder.ToString(CultureInfo.InvariantCulture)))
                .Prepend(PositionCsv.Header);

            return new JobFile(
                Guid.CreateVersion7(),
                $"scheduled-positions-v1-{rows.Count}.csv",
                "text/csv; charset=utf-8",
                new MemoryStream(CsvSecurityHelper.BuildUtf8Csv(lines)));
        }
        catch (ApiException ex)
        {
            throw new PermanentJobException(ex.Message);
        }
    }

    public async Task<IReadOnlyDictionary<Guid, JobResultDecision>> EvaluateDownloadsAsync(
        Guid ownerId,
        string jobType,
        IReadOnlyList<JobResultRequest> results,
        CancellationToken ct)
    {
        // Strictly enforces owner + active positions.export & positions.read permissions + department scope.
        // Callers holding only schedules.read can inspect run history without gaining result download access.
        var (actor, scope) = await transfers.AccessAsync(ownerId, export: true, ct);
        var decisions = new Dictionary<Guid, JobResultDecision>(results.Count);
        foreach (var result in results)
        {
            var payload = TryParsePayload(result.PayloadJson);
            var denied = payload?.DepartmentId is Guid deptId
                && !scope.IsCompanyWide
                && !scope.AllowedDepartmentIds.Contains(deptId);
            decisions[result.Id] = new JobResultDecision(
                actor.DisplayName,
                denied ? ApiException.Forbidden("TRANSFER_SCOPE_CHANGED", "授权范围已缩小，无法下载该导出结果") : null);
        }
        return decisions;
    }

    public async Task AuthorizeRetryAsync(BackgroundJob job, CancellationToken ct) =>
        await ((IJobResultAccess)this).AuthorizeDownloadAsync(job, ct);

    private static ScheduledPositionsExportPayload ParsePayloadOrThrow(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new ScheduledPositionsExportPayload();
        }
        try
        {
            return JsonSerializer.Deserialize<ScheduledPositionsExportPayload>(json, JsonSerializerOptions.Web)
                ?? new ScheduledPositionsExportPayload();
        }
        catch (JsonException)
        {
            throw new PermanentJobException("定时岗位导出任务参数格式无效");
        }
    }

    private static ScheduledPositionsExportPayload? TryParsePayload(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }
        try
        {
            return JsonSerializer.Deserialize<ScheduledPositionsExportPayload>(json, JsonSerializerOptions.Web);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
