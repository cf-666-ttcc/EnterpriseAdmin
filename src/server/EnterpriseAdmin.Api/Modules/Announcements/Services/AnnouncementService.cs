using System.Security.Cryptography;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Announcements.Dtos;
using EnterpriseAdmin.Api.Modules.Announcements.Entities;
using EnterpriseAdmin.Api.Modules.Announcements.Jobs;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Announcements.Services;

public sealed class AnnouncementService(
    AppDbContext db,
    IAuthorizationScopeService auth,
    JobQueue queue,
    IAuditWriter audit,
    TimeProvider time,
    IFileReferences references,
    IInbox inbox,
    AnnouncementQueries queries,
    IScheduleRegistrar? scheduleRegistrar = null,
    IModuleStateProvider? moduleStates = null)
{
    private const int MinScheduleLeadSeconds = 10;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    private void Stage(
        UserAuthContext actor,
        Announcement item,
        string action,
        string trace,
        int? count = null,
        Dictionary<string, object?>? extra = null)
    {
        var meta = new Dictionary<string, object?>
        {
            ["announcementVersion"] = item.Version,
            ["recipientCount"] = count,
            ["jobId"] = item.JobId,
            ["scheduleId"] = item.ScheduleId,
            ["scheduleRunId"] = item.ScheduleRunId
        };
        if (extra is not null)
        {
            foreach (var (k, v) in extra)
            {
                meta[k] = v;
            }
        }
        audit.Stage(actor.UserId, actor.DisplayName, action, "Announcement", item.Id.ToString(), "Success", trace, meta);
    }

    private static FileResource Resource(Guid id) => new(AnnouncementsModule.Purpose, "Announcement", id);

    private async Task BindAsync(Announcement item, Guid[] files, CancellationToken ct)
    {
        if (files.Length > 10) throw ApiException.BadRequest("ATTACHMENT_INVALID", "最多绑定十份本人上传的有效公告附件");
        if (files.Length > 0 && moduleStates is not null && !await moduleStates.IsEnabledAsync("files", ct))
        {
            throw ApiException.Forbidden("MODULE_DISABLED", "文件中心模块已停用，请移除附件后保存纯文本公告");
        }
        await references.ReplaceAttachmentsAsync(item.AuthorId, Resource(item.Id), files, ct);
        item.Files = files;
    }

    public Task<AnnouncementDto> SaveAsync(Guid owner, Guid? id, Draft draft, string trace, CancellationToken ct) =>
        PostgresRetry.ExecuteSerializableAsync(db, async token =>
        {
            var (actor, scope) = await auth.RequirePermissionWithContextAsync(owner, AnnouncementsModule.Manage, token);
            Announcement item;
            if (id is Guid existing)
            {
                item = await queries.FindAsync(owner, scope, existing, token);
                if (item.AuthorId != owner || item.Version != draft.Version || item.PublishedAtUtc != null)
                    throw ApiException.Conflict("DRAFT_CHANGED", "只能编辑本人未发布且版本一致的草稿");
                if (AnnouncementQueries.IsScheduled(item))
                    throw ApiException.Conflict("ANNOUNCEMENT_SCHEDULED", "公告已预约发布，请先取消预约后再编辑草稿");
            }
            else
            {
                if (!scope.CanAccess(owner, owner, actor.DepartmentId ?? Guid.Empty))
                    throw ApiException.Forbidden();
                item = new Announcement { Id = Guid.CreateVersion7(), AuthorId = owner, DepartmentId = actor.DepartmentId, CreatedAtUtc = Now };
                db.Add(item);
            }
            item.Version = Guid.CreateVersion7();
            item.Title = draft.Title.Trim();
            item.Body = draft.Body.Trim();
            item.Summary = draft.Summary?.Trim();
            item.AudienceJson = JsonSerializer.Serialize(draft.Audience);
            item.RequireAcknowledgement = draft.RequireAcknowledgement;
            // Revising a previously failed/expired/cancelled draft cleanly resets it back to Draft.
            item.ScheduledAtUtc = null;
            item.ScheduleTimezone = null;
            item.ScheduleId = null;
            item.ScheduleRunId = null;
            item.ScheduledById = null;
            item.ScheduledCancelledAtUtc = null;
            item.PublishExpiresAtUtc = null;
            item.PublishFailedReason = null;
            item.PublishFailedAtUtc = null;
            await BindAsync(item, draft.Files, token);
            Stage(actor, item, AnnouncementsModule.Manage, trace);
            await db.SaveChangesAsync(token);
            return AnnouncementQueries.View(item);
        }, ct);

    [AllowUnscopedQuery("Reject the entire selection if any active member falls outside the publisher's department scope.")]
    private async Task<(AudiencePreview Preview, List<Recipient> Members)> ResolveAsync(
        Guid owner, Announcement item, EffectiveDataScope scope, CancellationToken ct)
    {
        if (item.PublishedAtUtc.HasValue) throw ApiException.Conflict("PUBLISHED", "该版本已发布");
        var rule = JsonSerializer.Deserialize<Audience>(item.AudienceJson)!;
        if (rule.All && !scope.IsCompanyWide) throw ApiException.Forbidden("AUDIENCE_SCOPE", "无权全员发布");
        if (!rule.All && rule.Departments.Length + rule.Roles.Length + rule.Users.Length == 0)
            throw ApiException.BadRequest("EMPTY_AUDIENCE", "请明确选择受众");
        if (rule.Departments.Any(d => !scope.IsCompanyWide && !scope.AllowedDepartmentIds.Contains(d)) ||
            await db.Departments.CountAsync(d => d.IsActive && rule.Departments.Contains(d.Id), ct) != rule.Departments.Distinct().Count() ||
            await db.Roles.CountAsync(r => rule.Roles.Contains(r.Id), ct) != rule.Roles.Distinct().Count())
            throw ApiException.BadRequest("INVALID_AUDIENCE", "受众条件无效或越界");
        var people = await db.Users.AsNoTracking().Where(u => u.IsActive && (rule.All ||
                rule.Users.Contains(u.Id) || (u.DepartmentId.HasValue && rule.Departments.Contains(u.DepartmentId.Value)) ||
                db.UserRoles.Any(r => r.UserId == u.Id && rule.Roles.Contains(r.RoleId))))
            .OrderBy(u => u.Id).Select(u => new Recipient
            {
                AnnouncementId = item.Id, Version = item.Version, UserId = u.Id, Name = u.DisplayName, DepartmentId = u.DepartmentId
            }).ToListAsync(ct);
        if (people.Count == 0 || rule.Users.Except(people.Select(u => u.UserId)).Any())
            throw ApiException.BadRequest("NO_RECIPIENTS", "没有有效收件人或指定用户不可用");
        if (people.Any(u => !scope.CanAccess(owner, u.UserId, u.DepartmentId ?? Guid.Empty)))
            throw ApiException.Forbidden("AUDIENCE_SCOPE", "所选受众超出发布范围，请调整条件");
        var digest = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            owner, item.Version, Users = people.Select(u => u.UserId)
        })));
        var ruleSummary = BuildAudienceRuleSummary(rule);
        var preview = new AudiencePreview(
            item.Version,
            digest,
            people.Count,
            people.Take(8).Select(u => u.Name).ToArray(),
            item.Title,
            item.Body,
            ruleSummary,
            EmptyFilterWarning: false);
        return (preview, people);
    }

    private static string BuildAudienceRuleSummary(Audience rule)
    {
        var (all, departments, roles, targetUsers) = rule;
        if (all)
        {
            return "受众规则：全体在职用户（部门、角色与指定用户条件未单独限定，预约发布将在到达计划时间时按届时在职人员动态计算并固化收件人）。";
        }

        var parts = new List<string>();
        var emptyParts = new List<string>();
        if (departments.Length > 0) parts.Add($"部门（{departments.Distinct().Count()} 个）");
        else emptyParts.Add("部门");

        if (roles.Length > 0) parts.Add($"角色（{roles.Distinct().Count()} 个）");
        else emptyParts.Add("角色");

        if (targetUsers.Length > 0) parts.Add($"指定用户（{targetUsers.Distinct().Count()} 人）");
        else emptyParts.Add("指定用户");

        var emptyNote = emptyParts.Count > 0
            ? $"；未选择的维度（{string.Join("、", emptyParts)}）留空时不参与匹配"
            : string.Empty;

        return $"受众规则：{string.Join(" ∪ ", parts)}（多维度取并集且按用户去重{emptyNote}；预约发布将在到点时动态重算并固化最终收件人）。";
    }

    public async Task<AudiencePreview> PreviewAsync(Guid owner, Guid id, CancellationToken ct)
    {
        var scope = await auth.RequirePermissionAndScopeAsync(owner, AnnouncementsModule.Publish, ct);
        return (await ResolveAsync(owner, await queries.FindAsync(owner, scope, id, ct), scope, ct)).Preview;
    }

    public async Task<Guid> PublishAsync(Guid owner, Guid id, PublishInput input, string trace, CancellationToken ct)
    {
        // Immediate publish MUST work independently of the optional schedules module.
        var jobId = await PostgresRetry.ExecuteSerializableAsync(db, async token =>
        {
            var (actor, scope) = await auth.RequirePermissionWithContextAsync(owner, AnnouncementsModule.Publish, token);
            var item = await queries.FindAsync(owner, scope, id, token);
            if (AnnouncementQueries.IsScheduled(item))
                throw ApiException.Conflict("ANNOUNCEMENT_SCHEDULED", "公告已预约发布，请先取消预约后再立即发布");
            var (preview, people) = await ResolveAsync(owner, item, scope, token);
            if (input.Version != item.Version || input.Digest != preview.Digest)
                throw ApiException.Conflict("AUDIENCE_CHANGED", $"草稿或受众已变化，当前 {preview.Count} 人，请重新预览");
            await BindAsync(item, item.Files, token);
            item.PublishedAtUtc = Now;
            item.PublisherId = owner;
            item.ScheduledAtUtc = null;
            item.ScheduleTimezone = null;
            item.ScheduleId = null;
            item.ScheduleRunId = null;
            item.ScheduledCancelledAtUtc = null;
            item.PublishExpiresAtUtc = null;
            item.PublishFailedReason = null;
            item.PublishFailedAtUtc = null;
            db.AddRange(people);
            var job = queue.StageEnqueue(owner, AnnouncementsModule.Delivery, id, item.Version.ToString(), trace);
            item.JobId = job.Id;
            Stage(actor, item, AnnouncementsModule.Publish, trace, people.Count);
            await db.SaveChangesAsync(token);
            return job.Id;
        }, ct);

        queue.NotifyCommitted(AnnouncementsModule.Delivery);
        return jobId;
    }

    public async Task<AnnouncementSummary> ScheduleAsync(
        Guid owner,
        Guid id,
        ScheduleAnnouncementInput input,
        string trace,
        CancellationToken ct)
    {
        if (scheduleRegistrar is null || !await scheduleRegistrar.IsAvailableAsync(ct))
        {
            throw ApiException.Conflict("SCHEDULER_DISABLED", "定时调度模块当前已停用，无法预约发布；您仍可使用立即发布功能");
        }

        if (!SystemSettingValidator.TryNormalizeIanaTimezone(input.Timezone, out var normalizedTz))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "无效的 IANA 时区标识",
                new Dictionary<string, string[]> { ["timezone"] = ["无效的 IANA 时区标识"] });
        }

        var now = Now;
        var scheduledAtUtc = NormalizeToUtc(input.ScheduledAtUtc);
        if (scheduledAtUtc < now.AddSeconds(MinScheduleLeadSeconds))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", $"预约发布时间必须至少晚于当前时间 {MinScheduleLeadSeconds} 秒",
                new Dictionary<string, string[]> { ["scheduledAtUtc"] = [$"预约发布时间必须至少晚于当前时间 {MinScheduleLeadSeconds} 秒"] });
        }

        DateTime? expiresAtUtc = input.ExpiresAtUtc.HasValue ? NormalizeToUtc(input.ExpiresAtUtc.Value) : null;
        if (expiresAtUtc.HasValue && expiresAtUtc.Value <= scheduledAtUtc)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "最晚有效期必须晚于预约发布时间",
                new Dictionary<string, string[]> { ["expiresAtUtc"] = ["最晚有效期必须晚于预约发布时间"] });
        }

        return await PostgresRetry.ExecuteSerializableAsync(db, async token =>
        {
            var (actor, scope) = await auth.RequirePermissionWithContextAsync(owner, AnnouncementsModule.Publish, token);
            var item = await queries.FindAsync(owner, scope, id, token);
            if (item.PublishedAtUtc.HasValue)
            {
                throw ApiException.Conflict("ANNOUNCEMENT_ALREADY_PUBLISHED", "该公告已完成发布，无法再预约");
            }
            if (AnnouncementQueries.IsScheduled(item))
            {
                throw ApiException.Conflict("ANNOUNCEMENT_ALREADY_SCHEDULED", "该公告已处于预约发布状态");
            }
            if (item.Version != input.Version)
            {
                throw ApiException.Conflict("DRAFT_CHANGED", "公告版本已变化，请刷新预览后重新预约");
            }

            // Validate publisher scope and audience rules now (without freezing recipients until execution time).
            _ = await ResolveAsync(owner, item, scope, token);
            await BindAsync(item, item.Files, token);

            var scheduledVersion = Guid.CreateVersion7();
            item.Version = scheduledVersion;

            var payloadJson = JsonSerializer.Serialize(new ScheduledAnnouncementPayload(item.Id, scheduledVersion));
            var scheduleId = await scheduleRegistrar.StageOneShotScheduleAsync(
                db,
                new OneShotScheduleRequest(
                    Name: item.Title,
                    JobType: AnnouncementsModule.ScheduledPublish,
                    PayloadVersion: 1,
                    PayloadJson: payloadJson,
                    RunAtUtc: scheduledAtUtc,
                    Timezone: normalizedTz,
                    OwnerId: owner,
                    SourceModuleKey: AnnouncementsModule.ModuleKey,
                    SourceResourceType: AnnouncementsModule.ScheduledResourceType,
                    SourceResourceId: item.Id.ToString(),
                    ExpiresAtUtc: expiresAtUtc,
                    CreatedById: owner),
                token);

            item.ScheduledAtUtc = scheduledAtUtc;
            item.ScheduleTimezone = normalizedTz;
            item.ScheduleId = scheduleId;
            item.ScheduleRunId = null;
            item.ScheduledById = owner;
            item.ScheduledCancelledAtUtc = null;
            item.PublishExpiresAtUtc = expiresAtUtc;
            item.PublishFailedReason = null;
            item.PublishFailedAtUtc = null;

            Stage(actor, item, "announcements.schedule", trace, extra: new Dictionary<string, object?>
            {
                ["scheduleId"] = scheduleId,
                ["scheduledAtUtc"] = scheduledAtUtc,
                ["timezone"] = normalizedTz
            });

            await db.SaveChangesAsync(token);
            return AnnouncementQueries.Summary(item, canEdit: false);
        }, ct);
    }

    public async Task<AnnouncementSummary> CancelScheduleAsync(
        Guid owner,
        Guid id,
        Guid versionId,
        string trace,
        CancellationToken ct)
    {
        var actor = await auth.RequireAnyPermissionWithContextAsync(owner, [AnnouncementsModule.Publish, AnnouncementsModule.Withdraw], ct);
        var publishScope = ScopeEvaluator.EvaluateForOperation(AnnouncementsModule.Publish, actor.DepartmentId, actor.Grants, actor.AllDepartments);
        var withdrawScope = ScopeEvaluator.EvaluateForOperation(AnnouncementsModule.Withdraw, actor.DepartmentId, actor.Grants, actor.AllDepartments);

        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        var item = db.Database.IsRelational()
            ? await db.Set<Announcement>()
                .FromSqlInterpolated($"SELECT * FROM announcements WHERE \"Id\" = {id} FOR UPDATE")
                .SingleOrDefaultAsync(ct)
            : await db.Set<Announcement>().SingleOrDefaultAsync(a => a.Id == id, ct);

        if (item is null)
        {
            throw ApiException.NotFound("ANNOUNCEMENT_NOT_FOUND", "公告不存在或无权访问");
        }

        var canAccess = (publishScope.HasPermission && publishScope.CanAccess(owner, item.AuthorId, item.DepartmentId ?? Guid.Empty))
            || (withdrawScope.HasPermission && withdrawScope.CanAccess(owner, item.AuthorId, item.DepartmentId ?? Guid.Empty));
        if (!canAccess)
        {
            throw ApiException.Forbidden();
        }

        if (item.PublishedAtUtc.HasValue)
        {
            throw ApiException.Conflict("ANNOUNCEMENT_ALREADY_PUBLISHED", "该公告已到达计划时刻并开始或完成发布，无法取消预约");
        }

        if (!AnnouncementQueries.IsScheduled(item) || item.Version != versionId)
        {
            throw ApiException.Conflict("SCHEDULE_CANCEL_INVALID", "公告预约状态或版本已变化，请刷新后重试");
        }

        var oldScheduleId = item.ScheduleId;
        if (scheduleRegistrar is not null)
        {
            await scheduleRegistrar.CancelBySourceAsync(
                db,
                AnnouncementsModule.ScheduledResourceType,
                item.Id.ToString(),
                "ANNOUNCEMENT_CANCELLED",
                ct);
        }

        item.Version = Guid.CreateVersion7();
        item.ScheduledCancelledAtUtc = Now;
        item.ScheduleId = null;
        item.ScheduledAtUtc = null;
        item.ScheduleTimezone = null;
        item.PublishExpiresAtUtc = null;
        item.PublishFailedReason = null;
        item.PublishFailedAtUtc = null;

        Stage(actor, item, "announcements.cancel_schedule", trace, extra: new Dictionary<string, object?>
        {
            ["scheduleId"] = oldScheduleId
        });

        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);

        var manageScope = ScopeEvaluator.EvaluateForOperation(AnnouncementsModule.Manage, actor.DepartmentId, actor.Grants, actor.AllDepartments);
        var canEdit = manageScope.HasPermission
            && item.AuthorId == owner
            && manageScope.CanAccess(owner, item.AuthorId, item.DepartmentId ?? Guid.Empty);
        return AnnouncementQueries.Summary(item, canEdit);
    }

    internal async Task ExecuteScheduledPublishAsync(BackgroundJob job, CancellationToken ct)
    {
        ScheduledAnnouncementPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<ScheduledAnnouncementPayload>(job.PayloadJson ?? string.Empty);
        }
        catch (JsonException)
        {
            payload = null;
        }

        if (payload is null || payload.AnnouncementId == Guid.Empty)
        {
            throw new PermanentJobException("预约公告任务参数格式无效");
        }

        Guid? deliveryJobId = null;
        string? terminalFailureReason = null;

        await using (var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null)
        {
            var item = db.Database.IsRelational()
                ? await db.Set<Announcement>()
                    .FromSqlInterpolated($"SELECT * FROM announcements WHERE \"Id\" = {payload.AnnouncementId} FOR UPDATE")
                    .SingleOrDefaultAsync(ct)
                : await db.Set<Announcement>().SingleOrDefaultAsync(a => a.Id == payload.AnnouncementId, ct);

            // Idempotent no-op if announcement was deleted, cancelled, withdrawn, already published, or superseded.
            if (item is null
                || item.PublishedAtUtc.HasValue
                || item.WithdrawnAtUtc.HasValue
                || item.ScheduledCancelledAtUtc.HasValue
                || !item.ScheduleId.HasValue
                || item.Version != payload.ScheduledVersion)
            {
                if (tx is not null) await tx.CommitAsync(ct);
                return;
            }

            var now = Now;
            var publisherId = item.ScheduledById ?? job.OwnerId;
            var traceId = job.CorrelationId ?? $"sched-pub:{job.Id:N}";
            var scheduleId = item.ScheduleId;

            async Task RecordTerminalFailureAsync(string reason, string reasonCode)
            {
                var isExpired = reasonCode == "EXPIRED";
                terminalFailureReason = reason;
                item.PublishFailedReason = reason.Length > 500 ? reason[..500] : reason;
                item.PublishFailedAtUtc = isExpired && item.PublishExpiresAtUtc.HasValue && now < item.PublishExpiresAtUtc.Value
                    ? item.PublishExpiresAtUtc.Value
                    : now;
                item.ScheduleId = null;
                item.ScheduleRunId = job.ScheduleRunId;
                item.Version = Guid.CreateVersion7();

                var message = isExpired
                    ? new NotificationMessage("announcement.expired", new() { ["title"] = item.Title })
                    : new NotificationMessage("announcement.publishFailed", new() { ["title"] = item.Title, ["reasonCode"] = reasonCode });
                inbox.Stage(
                    publisherId,
                    message,
                    "/system/announcements",
                    $"announcement-sched-fail:{item.Id:N}:{job.Id:N}",
                    now);

                var publisherName = await db.Users.AsNoTracking()
                    .Where(u => u.Id == publisherId)
                    .Select(u => u.DisplayName)
                    .FirstOrDefaultAsync(ct) ?? "System";

                audit.Stage(
                    publisherId,
                    publisherName,
                    isExpired ? "announcements.scheduled_publish_expired" : "announcements.scheduled_publish_failed",
                    "Announcement",
                    item.Id.ToString(),
                    "Failure",
                    traceId,
                    new Dictionary<string, object?>
                    {
                        ["announcementVersion"] = item.Version,
                        ["scheduleId"] = scheduleId,
                        ["scheduleRunId"] = job.ScheduleRunId,
                        ["jobId"] = job.Id,
                        ["reason"] = item.PublishFailedReason
                    });

                await db.SaveChangesAsync(ct);
                if (tx is not null) await tx.CommitAsync(ct);
            }

            // 1. Expiration check
            if (item.PublishExpiresAtUtc.HasValue && now >= item.PublishExpiresAtUtc.Value)
            {
                await RecordTerminalFailureAsync("预约发布已超过最晚有效期，未再自动发布", "EXPIRED");
            }
            else
            {
                // 2. Re-verify publisher active + permission + scope at execution time
                var publisherActive = await db.Users.AsNoTracking()
                    .AnyAsync(u => u.Id == publisherId && u.IsActive, ct);
                if (!publisherActive)
                {
                    await RecordTerminalFailureAsync("原预约发布人账号已停用或不存在，无法自动发布", "PUBLISHER_INACTIVE");
                }
                else
                {
                    var actor = await auth.GetCurrentUserContextAsync(publisherId, ct);
                    var scope = ScopeEvaluator.EvaluateForOperation(
                        AnnouncementsModule.Publish,
                        actor.DepartmentId,
                        actor.Grants,
                        actor.AllDepartments);

                    if (!scope.HasPermission || !scope.CanAccess(publisherId, item.AuthorId, item.DepartmentId ?? Guid.Empty))
                    {
                        await RecordTerminalFailureAsync("原预约发布人已失去公告发布权限或管辖范围，无法自动发布", "PUBLISHER_FORBIDDEN");
                    }
                    else
                    {
                        // 3. Dynamically recompute and freeze recipients at execution time
                        List<Recipient>? people = null;
                        ApiException? resolveError = null;
                        try
                        {
                            var (_, members) = await ResolveAsync(publisherId, item, scope, ct);
                            if (item.Files.Length > 0)
                            {
                                await BindAsync(item, item.Files, ct);
                            }
                            people = members;
                        }
                        catch (ApiException ex)
                        {
                            resolveError = ex;
                        }

                        if (resolveError is not null || people is null || people.Count == 0)
                        {
                            var reasonCode = resolveError?.Code switch
                            {
                                null or "NO_RECIPIENTS" => "NO_RECIPIENTS",
                                "AUDIENCE_SCOPE" or "EMPTY_AUDIENCE" or "INVALID_AUDIENCE" => "INVALID_AUDIENCE",
                                "MODULE_DISABLED" or "FILE_STORAGE_DISABLED" or "ATTACHMENT_IN_USE" or "ATTACHMENT_INVALID" => "ATTACHMENT_INVALID",
                                _ => throw resolveError
                            };
                            await RecordTerminalFailureAsync(resolveError?.Title ?? "到达预约时间时没有有效收件人", reasonCode);
                        }
                        else
                        {
                            // 4. Freeze recipients, mark published, and enqueue S2 delivery in the same transaction
                            item.PublishedAtUtc = now;
                            item.PublisherId = publisherId;
                            item.ScheduleRunId = job.ScheduleRunId;
                            item.PublishFailedReason = null;
                            item.PublishFailedAtUtc = null;
                            db.AddRange(people);

                            var deliveryJob = queue.StageEnqueue(
                                publisherId,
                                AnnouncementsModule.Delivery,
                                item.Id,
                                item.Version.ToString(),
                                traceId);
                            item.JobId = deliveryJob.Id;
                            deliveryJobId = deliveryJob.Id;

                            Stage(actor, item, "announcements.scheduled_publish", traceId, people.Count, new Dictionary<string, object?>
                            {
                                ["scheduleId"] = scheduleId,
                                ["scheduleRunId"] = job.ScheduleRunId,
                                ["jobId"] = deliveryJob.Id
                            });

                            await db.SaveChangesAsync(ct);
                            if (tx is not null) await tx.CommitAsync(ct);
                        }
                    }
                }
            }
        }

        if (deliveryJobId.HasValue)
        {
            queue.NotifyCommitted(AnnouncementsModule.Delivery);
            return;
        }

        if (terminalFailureReason is not null)
        {
            // Throw PermanentJobException AFTER committing the announcement's failure state
            // so JobProcessor & ScheduleRun mark this attempt as terminal Failed without infinite retries.
            throw new PermanentJobException(terminalFailureReason);
        }
    }

    public async Task WithdrawAsync(Guid owner, Guid id, Guid version, string trace, CancellationToken ct)
    {
        var (actor, scope) = await auth.RequirePermissionWithContextAsync(owner, AnnouncementsModule.Withdraw, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var item = await db.Set<Announcement>().FromSqlInterpolated($"SELECT * FROM announcements WHERE \"Id\" = {id} FOR UPDATE")
            .SingleOrDefaultAsync(ct) ?? throw ApiException.NotFound();
        if (!scope.CanAccess(owner, item.AuthorId, item.DepartmentId ?? Guid.Empty)) throw ApiException.Forbidden();
        if (item.Version != version || item.PublishedAtUtc == null || item.WithdrawnAtUtc != null)
            throw ApiException.Conflict("WITHDRAW_INVALID", "公告状态或版本已变化");
        item.WithdrawnAtUtc = Now;
        await BindAsync(item, [], ct);
        var delivered = db.Set<Recipient>().Where(r => r.AnnouncementId == id).Select(r => r.NotificationId);
        await inbox.WithdrawAsync(delivered, new NotificationMessage("announcement.withdrawn", []), ct);
        Stage(actor, item, AnnouncementsModule.Withdraw, trace);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private IQueryable<Recipient> Visible(Guid user, Guid id) =>
        db.Set<Recipient>().Where(r => r.AnnouncementId == id && r.UserId == user && r.DeliveredAtUtc != null &&
            r.Announcement.WithdrawnAtUtc == null && r.Announcement.PublishedAtUtc != null && r.Announcement.Version == r.Version);

    public async Task<PersonalAnnouncement> OpenAsync(Guid user, Guid id, CancellationToken ct)
    {
        var row = await Visible(user, id).Include(r => r.Announcement).SingleOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("ANNOUNCEMENT_UNAVAILABLE", "公告已撤回或无权访问");
        var item = row.Announcement;
        var now = Now;
        await inbox.MarkReadAsync(user, row.NotificationId!.Value, now, ct);
        var filesEnabled = moduleStates is null || await moduleStates.IsEnabledAsync("files", ct);
        var files = item.Files.Length == 0 || !filesEnabled
            ? new List<Attachment>()
            : (await references.ListAsync(Resource(id), ct)).Select(f => new Attachment(f.Id, f.OriginalFileName)).ToList();
        return new(id, row.Version, item.Title, item.Body, item.RequireAcknowledgement, row.AcknowledgedAtUtc, files);
    }

    public async Task<DateTime> AcknowledgeAsync(Guid user, Guid id, Guid version, string trace, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var receipt = Visible(user, id).Where(r => r.Version == version && r.Announcement.RequireAcknowledgement);
        var now = Now;
        var first = await receipt.Where(r => r.AcknowledgedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.AcknowledgedAtUtc, now), ct);
        var acknowledged = await receipt.Select(r => r.AcknowledgedAtUtc).SingleOrDefaultAsync(ct)
            ?? throw ApiException.NotFound("ACK_UNAVAILABLE", "公告已撤回或无需确认");
        if (first == 1)
        {
            var actor = await auth.GetCurrentUserContextAsync(user, ct);
            audit.Stage(user, actor.DisplayName, "announcements.acknowledge", "Announcement", id.ToString(), "Success",
                trace, new Dictionary<string, object?> { ["announcementVersion"] = version });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return acknowledged;
    }

    public async Task<(Stream Stream, ReferencedFile File)> AttachmentAsync(Guid user, Guid id, Guid fileId, CancellationToken ct)
    {
        if (moduleStates is not null && !await moduleStates.IsEnabledAsync("files", ct))
        {
            throw ApiException.Forbidden("MODULE_DISABLED", "文件中心模块已停用，暂不可下载附件");
        }
        return await references.OpenAttachmentAsync(Resource(id), fileId, Visible(user, id).Select(r => r.AnnouncementId), ct);
    }

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
