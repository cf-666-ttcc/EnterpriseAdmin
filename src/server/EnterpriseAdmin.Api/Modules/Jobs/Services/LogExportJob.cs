using System.Globalization;
using System.Text;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;
using Hangfire;
using Microsoft.Extensions.Options;
using AppJob = EnterpriseAdmin.Api.Modules.Jobs.Entities.BackgroundJob;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

internal sealed class LogExportJob(
    JobExecutionHelper runner,
    UserJobDispatcher dispatcher,
    IAuthorizationScopeService authScope,
    IOperationLogExportReader exportReader,
    IOptions<ExportsOptions> options,
    TimeProvider? timeProvider = null) : IJobResultAccess, IJobRetryDispatcher
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    public const string JobType = LogExportContract.JobType;

    [Queue("heavy")]
    public Task RunAsync(Guid jobId, CancellationToken ct) =>
        runner.RunAsync(jobId, ExecuteAsync, ct);

    public async Task<IReadOnlyDictionary<Guid, JobResultDecision>> EvaluateDownloadsAsync(
        Guid ownerId,
        string jobType,
        IReadOnlyList<JobResultRequest> results,
        CancellationToken ct)
    {
        try
        {
            var (ctx, _) = await authScope.RequirePermissionWithContextAsync(
                new PermissionScopeQuery(ownerId, LogExportContract.PermissionCode), ct);
            return results.ToDictionary(r => r.Id, _ => new JobResultDecision(ctx.DisplayName));
        }
        catch (ApiException)
        {
            throw ApiException.Forbidden("EXPORT_PERMISSION_REVOKED", "日志导出权限已变更或撤销，无法下载导出文件");
        }
    }

    public async Task<JobRetryDispatch> AuthorizeRetryAsync(AppJob job, Guid actorId, CancellationToken ct)
    {
        var (ctx, _) = await authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(actorId, LogExportContract.PermissionCode), ct);
        return new JobRetryDispatch(
            ctx.DisplayName,
            id => dispatcher.DispatchToHangfire<LogExportJob>(id, (j, jid, token) => j.RunAsync(jid, token), "heavy"));
    }

    internal async Task<JobFile?> ExecuteAsync(AppJob job, CancellationToken ct)
    {
        try
        {
            await authScope.RequirePermissionWithContextAsync(
                new PermissionScopeQuery(job.OwnerId, LogExportContract.PermissionCode), ct);
        }
        catch (ApiException)
        {
            throw new PermanentJobException("日志导出权限已被撤销，拒绝生成导出文件。");
        }

        var filters = string.IsNullOrWhiteSpace(job.PayloadJson)
            ? new OperationLogExportFilters(null, null, null, null, null, null, null, null, null, null, null)
            : JsonSerializer.Deserialize<OperationLogExportFilters>(job.PayloadJson)
              ?? new OperationLogExportFilters(null, null, null, null, null, null, null, null, null, null, null);

        var maxRows = options.Value.MaxRows;
        var rows = await exportReader.StreamForExportAsync(job.OwnerId, filters, maxRows, ct);

        var content = new FileStream(
            Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.tmp"),
            FileMode.CreateNew,
            FileAccess.ReadWrite,
            FileShare.None,
            81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan | FileOptions.DeleteOnClose);

        try
        {
            await using var writer = new StreamWriter(content, new UTF8Encoding(true), 16384, leaveOpen: true) { NewLine = "\r\n" };
            await writer.WriteLineAsync(CsvSecurityHelper.BuildRow(
                "ID", "时间(UTC)", "操作人", "操作标题", "动作", "模块", "资源类型", "资源ID",
                "结果", "状态码", "耗时(ms)", "客户端IP", "IP归属地", "浏览器", "操作系统", "设备", "TraceId", "脱敏请求摘要"));

            var count = 0;
            await foreach (var item in rows.WithCancellation(ct))
            {
                if (++count > maxRows)
                {
                    throw new PermanentJobException($"操作日志导出结果超过 {maxRows} 行，请缩小时间或筛选范围后重试。");
                }

                var line = CsvSecurityHelper.BuildRow(
                    item.Id.ToString(),
                    item.CreatedAtUtc.ToString("O"),
                    item.ActorName ?? string.Empty,
                    item.LocalizedTitle,
                    item.Action,
                    item.ModuleKey,
                    item.ResourceType,
                    item.ResourceId ?? string.Empty,
                    item.Outcome,
                    item.StatusCode.ToString(CultureInfo.InvariantCulture),
                    item.DurationMs.ToString(CultureInfo.InvariantCulture),
                    item.ClientIp ?? string.Empty,
                    item.IpLocation ?? string.Empty,
                    item.Browser ?? string.Empty,
                    item.OperatingSystem ?? string.Empty,
                    item.DeviceType ?? string.Empty,
                    item.TraceId,
                    item.RequestSummary ?? string.Empty);
                await writer.WriteLineAsync(line.AsMemory(), ct);
            }

            await writer.FlushAsync(ct);
            content.Position = 0;
            var fileId = Guid.CreateVersion7();

            return new JobFile(
                fileId,
                $"operation-logs-{_timeProvider.GetUtcNow().UtcDateTime:yyyyMMddHHmmss}.csv",
                "text/csv; charset=utf-8",
                content);
        }
        catch
        {
            await content.DisposeAsync();
            throw;
        }
    }
}

internal sealed class LogExportEnqueuer(UserJobDispatcher dispatcher) : ILogExportEnqueuer
{
    public Task<Guid> EnqueueOperationsExportAsync(
        Guid ownerId,
        OperationLogExportFilters filters,
        string correlationId,
        CancellationToken ct) =>
        dispatcher.EnqueueAsync<LogExportJob>(
            ownerId,
            LogExportContract.JobType,
            filters,
            dedupKey: null,
            jobCall: (job, id, token) => job.RunAsync(id, token),
            ct: ct,
            correlationId: correlationId,
            queue: "heavy");
}
