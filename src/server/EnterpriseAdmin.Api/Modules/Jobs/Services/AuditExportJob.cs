using System.Text;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Audit.Application;
using EnterpriseAdmin.Api.Modules.Audit.Contracts;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using Hangfire;
using Microsoft.Extensions.Options;
using AppJob = EnterpriseAdmin.Api.Modules.Jobs.Entities.BackgroundJob;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

internal sealed class AuditExportJob(
    JobExecutionHelper runner,
    UserJobDispatcher dispatcher,
    IAuthorizationScopeService authScope,
    IAuditWriter auditWriter,
    AuditEventQueries queries,
    IOptions<ExportsOptions> options,
    TimeProvider? timeProvider = null) : IJobResultAccess, IJobRetryDispatcher
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    public const string JobType = AuditExportContract.JobType;

    [Queue("heavy")]
    public Task RunAsync(Guid jobId, CancellationToken ct) =>
        runner.RunAsync(jobId, ExecuteAsync, ct);

    public async Task<IReadOnlyDictionary<Guid, JobResultDecision>> EvaluateDownloadsAsync(
        Guid ownerId, string jobType, IReadOnlyList<JobResultRequest> results, CancellationToken ct)
    {
        try
        {
            var (ctx, _) = await authScope.RequirePermissionWithContextAsync(
                new PermissionScopeQuery(ownerId, AuditExportContract.PermissionCode), ct);
            return results.ToDictionary(r => r.Id, _ => new JobResultDecision(ctx.DisplayName));
        }
        catch (ApiException)
        {
            throw ApiException.Forbidden("EXPORT_PERMISSION_REVOKED", "审计查看权限已变更或撤销，无法下载审计导出文件");
        }
    }

    public async Task<JobRetryDispatch> AuthorizeRetryAsync(AppJob job, Guid actorId, CancellationToken ct)
    {
        var (ctx, _) = await authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(actorId, AuditExportContract.PermissionCode), ct);
        return new JobRetryDispatch(
            ctx.DisplayName,
            id => dispatcher.DispatchToHangfire<AuditExportJob>(id, (j, jid, token) => j.RunAsync(jid, token), "heavy"));
    }

    internal async Task<JobFile?> ExecuteAsync(AppJob job, CancellationToken ct)
    {
        UserAuthContext ctx;
        try
        {
            (ctx, _) = await authScope.RequirePermissionWithContextAsync(
                new PermissionScopeQuery(job.OwnerId, AuditExportContract.PermissionCode), ct);
        }
        catch (ApiException)
        {
            throw new PermanentJobException("审计查看权限已被撤销，拒绝生成导出文件。");
        }

        var payload = string.IsNullOrWhiteSpace(job.PayloadJson)
            ? new AuditExportJobPayload(null, null, null, null, null, null, null, null, null, null)
            : JsonSerializer.Deserialize<AuditExportJobPayload>(job.PayloadJson)
                ?? new AuditExportJobPayload(null, null, null, null, null, null, null, null, null, null);

        var maxRows = options.Value.MaxRows;
        var rows = await queries.StreamForExportAsync(new AuditEventExportQuery(
            job.OwnerId,
            new AuditEventExportFilters(
                payload.Action,
                payload.TraceId,
                payload.ActorId,
                payload.ActorName,
                payload.ResourceType,
                payload.ResourceId,
                payload.Outcome,
                payload.ClientIp,
                payload.FromUtc,
                payload.ToUtc),
            maxRows), ct);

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
                "ID", "时间(UTC)", "操作者", "动作", "资源类型", "资源ID", "结果", "客户端IP", "TraceId", "脱敏变更详情"));

            var count = 0;
            await foreach (var item in rows.WithCancellation(ct))
            {
                if (++count > maxRows)
                {
                    throw new PermanentJobException($"审计导出结果超过 {maxRows} 行，请缩小时间或筛选范围后重试。");
                }

                var line = CsvSecurityHelper.BuildRow(
                    item.Id.ToString(),
                    item.CreatedAtUtc.ToString("O"),
                    item.ActorName,
                    item.Action,
                    item.ResourceType,
                    item.ResourceId ?? string.Empty,
                    item.Outcome,
                    item.ClientIp ?? string.Empty,
                    item.TraceId,
                    item.MetadataJson ?? string.Empty);
                await writer.WriteLineAsync(line.AsMemory(), ct);
            }

            await writer.FlushAsync(ct);
            content.Position = 0;
            var fileId = Guid.CreateVersion7();
            var auditTraceId = !string.IsNullOrWhiteSpace(job.CorrelationId) ? job.CorrelationId : job.Id.ToString();
            auditWriter.Stage(new AuditEventCommand(
                job.OwnerId,
                ctx.DisplayName,
                "audit.export",
                "BackgroundJob",
                job.Id.ToString(),
                "Success",
                auditTraceId,
                new Dictionary<string, object?> { ["fileId"] = fileId, ["jobType"] = job.JobType }));

            return new JobFile(
                fileId,
                $"audit-events-{_timeProvider.GetUtcNow().UtcDateTime:yyyyMMddHHmmss}.csv",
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

internal sealed class AuditExportEnqueuer(UserJobDispatcher dispatcher) : IAuditExportEnqueuer
{
    public Task<Guid> EnqueueAsync(
        Guid ownerId,
        AuditEventExportFilters filters,
        string correlationId,
        CancellationToken ct)
    {
        var payload = new AuditExportJobPayload(
            filters.Action,
            filters.TraceId,
            filters.ActorId,
            filters.ActorName,
            filters.ResourceType,
            filters.ResourceId,
            filters.Outcome,
            filters.ClientIp,
            filters.FromUtc,
            filters.ToUtc);
        return dispatcher.EnqueueAsync<AuditExportJob>(
            ownerId,
            AuditExportContract.JobType,
            payload,
            dedupKey: null,
            jobCall: (job, id, token) => job.RunAsync(id, token),
            ct: ct,
            correlationId: correlationId,
            queue: "heavy");
    }
}
