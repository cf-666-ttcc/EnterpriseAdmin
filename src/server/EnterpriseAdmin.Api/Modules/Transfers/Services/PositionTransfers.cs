using System.Security.Cryptography;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.Extensions.Options;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.Transfers.Dtos;
using EnterpriseAdmin.Api.Modules.Transfers.Entities;
using Microsoft.EntityFrameworkCore;
using static EnterpriseAdmin.Api.Modules.Transfers.TransfersModule;

namespace EnterpriseAdmin.Api.Modules.Transfers.Services;

public sealed class PositionTransfers(AppDbContext db, IPositionOperations positions, IAuthorizationScopeService auth,
    UserJobDispatcher queue, IAuditWriter audit, TimeProvider clock, IOptions<ExportsOptions> limits, IFileReferences files,
    ISystemSettingsReader? settings = null)
{
    internal static FileResource Source(Guid id) => new(Purpose, ResourceType, id);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    internal async Task<(UserAuthContext Actor, EffectiveDataScope Scope)> AccessAsync(TransferAccessQuery query, CancellationToken ct)
    {
        var owner = query.Owner;
        var export = query.Export;
        var (actor, operation) = await auth.RequirePermissionWithContextAsync(new PermissionScopeQuery(owner,
            export ? PositionsExport : PositionsImport), ct);
        var baseScope = await auth.RequirePermissionAndScopeAsync(new PermissionScopeQuery(owner,
            export ? OrganizationModule.PositionsRead : OrganizationModule.PositionsManage), ct);
        var grant = ScopeEvaluator.Intersect(operation, baseScope, actor.DepartmentId);
        if (export && grant.IncludeSelf && actor.DepartmentId is Guid dept &&
            (grant.SelfRestrictedDepartmentIds == null || grant.SelfRestrictedDepartmentIds.Contains(dept)))
            grant = grant with { AllowedDepartmentIds = grant.AllowedDepartmentIds.Append(dept).ToHashSet() };
        return (actor, grant with { IncludeSelf = false });
    }

    internal async Task<(ReferencedFile File, string Digest, List<SourceRow> Rows, RowError[] Errors)> ReadAsync(
        PositionImportReadCommand command, CancellationToken ct)
    {
        var owner = command.Owner;
        var fileId = command.FileId;
        var version = command.Version;
        var scope = command.Scope;
        var confirmedBatch = command.ConfirmedBatchId;
        if (version != PositionCsv.Version)
            throw ApiException.Conflict("CSV_VERSION", "岗位模板规则已更新，请重新预览");
        if (!files.Enabled) throw ApiException.Conflict("FILE_STORAGE_DISABLED", "文件服务未启用");
        var (content, file) = await files.OpenSourceAsync(new OpenFileSourceQuery(
            owner, fileId, Purpose, confirmedBatch.HasValue ? Source(confirmedBatch.Value) : null), ct);
        await using var stream = content;
        var digest = Convert.ToHexString(await SHA256.HashDataAsync(stream, ct));
        stream.Position = 0;
        var (rows, errors) = await PositionCsv.ValidateAsync(positions, stream, scope, ct);
        return (file, digest, rows, errors);
    }

    public async Task<ImportPreview> PreviewAsync(PreviewPositionImportCommand command, CancellationToken ct)
    {
        var owner = command.Owner;
        var input = command.Input;
        var trace = command.TraceId;
        var (actor, scope) = await AccessAsync(new TransferAccessQuery(owner, Export: false), ct);
        var (file, digest, rows, errors) = await ReadAsync(
            new PositionImportReadCommand(owner, input.FileId, input.Version, scope), ct);
        var batch = new TransferBatch
        {
            Id = Guid.CreateVersion7(),
            OwnerId = owner,
            FileId = file.Id,
            FileName = file.OriginalFileName,
            Digest = digest,
            Version = input.Version,
            ExpiresAtUtc = Now.AddMinutes(30),
            Total = rows.Select(r => r.Line).Union(errors.Select(e => e.Line)).Count(),
            ScopeJson = JsonSerializer.Serialize(scope.ToSnapshot()),
            ErrorsJson = JsonSerializer.Serialize(errors)
        };
        var now = Now;
        await db.Set<TransferBatch>().Where(b => b.JobId == null && b.ExpiresAtUtc <= now &&
                !db.Jobs.Any(j => j.JobType == Report && j.DeduplicationKey == b.Id.ToString()))
            .ExecuteDeleteAsync(ct);
        db.Add(batch);
        audit.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                owner,
                actor.DisplayName,
                "positions.preview",
                "TransferBatch",
                batch.Id.ToString(),
                "Success",
                trace,
                new Dictionary<string, object?>
                {
                    ["fileId"] = file.Id,
                    ["batchId"] = batch.Id
                }
            )
        );
        await db.SaveChangesAsync(ct);
        return View(batch);
    }

    private static ImportPreview View(TransferBatch batch)
    {
        var errors = JsonSerializer.Deserialize<RowError[]>(batch.ErrorsJson)!;
        var invalid = errors.Select(e => e.Line).Distinct().Count();
        return new(batch.Id, batch.FileId, batch.FileName, batch.Version, batch.Digest, batch.ExpiresAtUtc,
            batch.Total - invalid, invalid, errors, batch.JobId, batch.CompletedAtUtc.HasValue ? batch.Total : 0);
    }

    private async Task<TransferBatch> BatchAsync(PositionBatchQuery query, CancellationToken ct) =>
        await db.Set<TransferBatch>().SingleOrDefaultAsync(b => b.OwnerId == query.Owner && b.Id == query.BatchId, ct)
        ?? throw ApiException.NotFound("PREVIEW_NOT_FOUND", "预览不存在或无权访问");

    private static ApiException ScopeChanged() =>
        ApiException.Forbidden("TRANSFER_SCOPE_CHANGED", "授权范围已缩小，请重新预览或生成结果");

    internal static void RequireCoverage(TransferScopeCoverageQuery query)
    {
        if (!query.Scope.Covers(query.Snapshot, query.DepartmentId))
            throw ScopeChanged();
    }

    public async Task<ImportPreview> GetAsync(PositionBatchQuery query, CancellationToken ct)
    {
        var (actor, scope) = await AccessAsync(new TransferAccessQuery(query.Owner, Export: false), ct);
        var batch = await BatchAsync(query, ct);
        RequireCoverage(new TransferScopeCoverageQuery(
            scope, JsonSerializer.Deserialize<ExportScopeSnapshot>(batch.ScopeJson)!, actor.DepartmentId));
        return View(batch);
    }

    public async Task<Guid> ReportAsync(PositionImportReportCommand command, CancellationToken ct)
    {
        var owner = command.Owner;
        var id = command.BatchId;
        var preview = await GetAsync(new PositionBatchQuery(owner, id), ct);
        if (preview.Invalid == 0 || preview.ExpiresAtUtc <= Now)
            throw ApiException.Conflict("REPORT_UNAVAILABLE", "没有错误或预览已过期");
        return await queue.EnqueueAsync<Jobs.PositionsTransferJobs>(
            owner, Report, id, id.ToString(), (j, jid, token) => j.RunErrorReportAsync(jid, token), ct,
            correlationId: command.TraceId);
    }

    public async Task<Guid> ConfirmAsync(ConfirmPositionImportCommand command, CancellationToken ct)
    {
        var owner = command.Owner;
        var id = command.BatchId;
        var input = command.Input;
        var trace = command.TraceId;
        Guid jobId;
        EnterpriseAdmin.Api.Modules.Jobs.Entities.BackgroundJob? stagedJob = null;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            var batch = await db.Set<TransferBatch>()
                .FromSqlInterpolated($"SELECT * FROM transfer_batches WHERE \"Id\" = {id} AND \"OwnerId\" = {owner} FOR UPDATE")
                .SingleOrDefaultAsync(ct) ?? throw ApiException.NotFound("PREVIEW_NOT_FOUND", "预览不存在或无权访问");
            var (actor, scope) = await AccessAsync(new TransferAccessQuery(owner, Export: false), ct);
            if (batch.FileId != input.FileId || batch.Version != input.Version || batch.Digest != input.Digest)
                throw ApiException.Conflict("CONFIRM_CONFLICT", "同一预览号的文件或版本不一致，请重新预览");
            if (batch.JobId is Guid existing) return existing;
            if (batch.ExpiresAtUtc <= Now || View(batch).Invalid > 0)
                throw ApiException.Conflict("PREVIEW_INVALID", "预览已过期或有错误，请重新预览");
            RequireCoverage(new TransferScopeCoverageQuery(
                scope, JsonSerializer.Deserialize<ExportScopeSnapshot>(batch.ScopeJson)!, actor.DepartmentId));
            var (file, digest, _, errors) = await ReadAsync(
                new PositionImportReadCommand(owner, batch.FileId, batch.Version, scope), ct);
            if (batch.Digest != digest || errors.Length > 0)
                throw ApiException.Conflict("PREVIEW_CHANGED", errors.Length == 0 ? "文件已变更，请重新预览"
                    : $"第 {errors[0].Line} 行 {errors[0].Suggestion}，请重新预览");
            await files.ClaimSourceAsync(new ClaimFileSourceCommand(owner, file.Id, Source(id)), ct);
            stagedJob = queue.Stage(new StageJobCommand<Guid>(owner, PositionsImport, id, id.ToString(), trace));
            jobId = stagedJob.Id;
            batch.JobId = jobId;
            audit.Stage(
                new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                    owner,
                    actor.DisplayName,
                    "positions.confirm",
                    "TransferBatch",
                    id.ToString(),
                    "Success",
                    trace,
                    new Dictionary<string, object?>
                    {
                        ["jobId"] = jobId,
                        ["jobType"] = PositionsImport,
                        ["batchId"] = id,
                        ["fileId"] = batch.FileId
                    }
                )
            );
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }

        stagedJob.HangfireJobId = queue.DispatchToHangfire<Jobs.PositionsTransferJobs>(
            jobId, (j, jid, token) => j.RunImportAsync(jid, token), queue: "heavy");
        await db.SaveChangesAsync(ct);
        return jobId;
    }

    public async Task<Guid> ExportAsync(ExportPositionsCommand command, CancellationToken ct)
    {
        var owner = command.Owner;
        var input = command.Input;
        var (_, scope) = await AccessAsync(new TransferAccessQuery(owner, Export: true), ct);
        if (!files.Enabled) throw ApiException.Conflict("FILE_STORAGE_DISABLED", "文件服务未启用");
        if (input.Mode is not ("page" or "selected" or "all") ||
            (input.Mode == "all" ? input.Ids is not null : input.Ids is not { Length: > 0 }))
            throw ApiException.BadRequest("EXPORT_SELECTION", "请选择当前页、已勾选或全部筛选结果");
        if (input.Ids?.Length > limits.Value.MaxRows)
            throw ApiException.BadRequest("EXPORT_LIMIT", "超过导出上限，请缩小范围");

        DateTime? normalizedFrom = input.CreatedFromUtc.HasValue ? NormalizeToUtc(input.CreatedFromUtc.Value) : null;
        DateTime? normalizedTo = input.CreatedToUtc.HasValue ? NormalizeToUtc(input.CreatedToUtc.Value) : null;
        if (normalizedFrom.HasValue && normalizedTo.HasValue && normalizedFrom.Value > normalizedTo.Value)
            throw ApiException.BadRequest("INVALID_DATE_RANGE", "开始时间不能晚于结束时间");

        string frozenTimezone;
        if (!string.IsNullOrWhiteSpace(input.Timezone))
        {
            if (!SystemSettingValidator.TryNormalizeIanaTimezone(input.Timezone, out frozenTimezone))
                throw ApiException.BadRequest("INVALID_TIMEZONE", "无效的 IANA 时区标识");
        }
        else
        {
            frozenTimezone = settings is not null
                ? await settings.TryGetValueAsync(SystemSettingValidator.DefaultTimezone, ct) ?? "Asia/Shanghai"
                : "Asia/Shanghai";
        }

        string frozenLocale;
        if (!string.IsNullOrWhiteSpace(input.Locale))
        {
            var trimmedLocale = input.Locale.Trim();
            if (!SystemSettingValidator.SupportedLocales.Contains(trimmedLocale))
                throw ApiException.BadRequest("INVALID_LOCALE", "仅支持 zh-CN 或 en-US 语言标识");
            frozenLocale = trimmedLocale;
        }
        else
        {
            frozenLocale = settings is not null
                ? await settings.TryGetValueAsync(SystemSettingValidator.DefaultLocale, ct) ?? "zh-CN"
                : "zh-CN";
        }

        var frozenFilter = input with
        {
            Category = string.IsNullOrWhiteSpace(input.Category) ? null : input.Category.Trim(),
            CreatedFromUtc = normalizedFrom,
            CreatedToUtc = normalizedTo,
            Timezone = frozenTimezone,
            Locale = frozenLocale
        };

        return await queue.EnqueueAsync<Jobs.PositionsTransferJobs>(
            owner,
            PositionsExport,
            new ExportPayload(frozenFilter, scope.ToSnapshot()),
            null,
            (j, jid, token) => j.RunExportAsync(jid, token),
            ct,
            correlationId: command.TraceId,
            queue: "heavy");
    }

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    internal async Task<string> AuthorizeImportRetryAsync(AuthorizePositionImportRetryQuery query, CancellationToken ct)
    {
        var ownerId = query.OwnerId;
        var batchId = query.BatchId;
        var (actor, scope) = await AccessAsync(new TransferAccessQuery(ownerId, Export: false), ct);
        var batch = await BatchAsync(new PositionBatchQuery(ownerId, batchId), ct);
        if (batch.CompletedAtUtc.HasValue)
            throw ApiException.Conflict("IMPORT_ALREADY_COMPLETED", "该导入批次已完成落库，无需重试");
        RequireCoverage(new TransferScopeCoverageQuery(
            scope, JsonSerializer.Deserialize<ExportScopeSnapshot>(batch.ScopeJson)!, actor.DepartmentId));
        return actor.DisplayName;
    }

    internal async Task<IReadOnlyDictionary<Guid, JobResultDecision>> EvaluateDownloadsAsync(
        PositionJobResultAccessQuery query, CancellationToken ct)
    {
        var ownerId = query.OwnerId;
        var jobType = query.JobType;
        var results = query.Results;
        var export = jobType == PositionsExport;
        var (actor, scope) = await AccessAsync(new TransferAccessQuery(ownerId, export), ct);
        JobResultDecision Decide(ExportScopeSnapshot snapshot) => new(actor.DisplayName,
            scope.Covers(snapshot, actor.DepartmentId) ? null : ScopeChanged());

        if (export)
            return results.ToDictionary(r => r.Id, r => Decide(JsonSerializer.Deserialize<ExportPayload>(r.PayloadJson!)!.Scope));

        var batches = results.ToDictionary(r => r.Id, r => JsonSerializer.Deserialize<Guid>(r.PayloadJson!));
        var ids = batches.Values.Distinct().ToArray();
        var snapshots = await db.Set<TransferBatch>().Where(b => b.OwnerId == ownerId && ids.Contains(b.Id))
            .Select(b => new { b.Id, b.ScopeJson }).ToDictionaryAsync(b => b.Id, b => b.ScopeJson, ct);
        return batches.ToDictionary(b => b.Key, b => snapshots.TryGetValue(b.Value, out var json)
            ? Decide(JsonSerializer.Deserialize<ExportScopeSnapshot>(json)!)
            : new JobResultDecision(actor.DisplayName, ApiException.NotFound("PREVIEW_NOT_FOUND", "预览不存在或无权访问")));
    }
}
