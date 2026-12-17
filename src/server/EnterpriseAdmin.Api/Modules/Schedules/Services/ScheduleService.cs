using System.Globalization;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.Schedules.Domain;
using EnterpriseAdmin.Api.Modules.Schedules.Dtos;
using EnterpriseAdmin.Api.Modules.Schedules.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EnterpriseAdmin.Api.Modules.Schedules.Services;

public sealed class ScheduleService(
    AppDbContext db,
    IAuthorizationScopeService auth,
    JobQueue queue,
    IAuditWriter audit,
    TimeProvider clock,
    IServiceProvider serviceProvider,
    IEnumerable<SchedulableJobSpec> jobSpecs,
    IFileStorage? fileStorage = null,
    IModuleStateProvider? moduleStates = null)
{
    private readonly Dictionary<string, SchedulableJobSpec> _specs =
        jobSpecs.ToDictionary(s => s.JobType, StringComparer.Ordinal);

    public async Task<IReadOnlyList<SchedulableJobCatalogItemDto>> GetCatalogAsync(Guid userId, CancellationToken ct)
    {
        await auth.RequirePermissionWithContextAsync(userId, SchedulesModule.Read, ct);
        return _specs.Values
            .OrderBy(s => s.ModuleKey, StringComparer.Ordinal)
            .ThenBy(s => s.JobType, StringComparer.Ordinal)
            .Select(s => new SchedulableJobCatalogItemDto(
                s.JobType,
                s.DisplayName,
                s.ModuleKey,
                s.CurrentPayloadVersion,
                s.SupportedPayloadVersions,
                s.ExecutionIdentity.ToString(),
                s.DefaultMisfirePolicy.ToString(),
                s.SupportsOverlap,
                s.AllowManualCreate,
                s.Description))
            .ToArray();
    }

    public async Task<PagedResult<JobScheduleDto>> ListAsync(
        Guid userId,
        int? page,
        int? pageSize,
        string? status,
        string? jobType,
        bool? needsHandover,
        string? keyword,
        CancellationToken ct)
    {
        await auth.RequirePermissionWithContextAsync(userId, SchedulesModule.Read, ct);
        var (p, ps) = PaginationHelper.Normalize(page, pageSize);

        var query = db.Set<JobSchedule>().AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(status) && Enum.TryParse<ScheduleStatus>(status.Trim(), ignoreCase: true, out var parsedStatus))
        {
            query = query.Where(s => s.Status == parsedStatus);
        }
        if (!string.IsNullOrWhiteSpace(jobType))
        {
            var jt = jobType.Trim();
            query = query.Where(s => s.JobType == jt);
        }
        if (needsHandover.HasValue)
        {
            query = query.Where(s => s.NeedsHandover == needsHandover.Value);
        }
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var pattern = SearchPattern.ContainsLiteral(keyword.Trim());
            query = query.Where(s => EF.Functions.ILike(s.Name, pattern, "!") || EF.Functions.ILike(s.JobType, pattern, "!"));
        }

        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(s => s.CreatedAtUtc)
            .ThenByDescending(s => s.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .ToListAsync(ct);

        var items = await MapSchedulesAsync(rows, ct);
        return new PagedResult<JobScheduleDto>(items, p, ps, total);
    }

    public async Task<JobScheduleDto> GetByIdAsync(Guid userId, Guid id, CancellationToken ct)
    {
        await auth.RequirePermissionWithContextAsync(userId, SchedulesModule.Read, ct);
        var entity = await db.Set<JobSchedule>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw ApiException.NotFound("SCHEDULE_NOT_FOUND", "计划不存在");
        return (await MapSchedulesAsync([entity], ct))[0];
    }

    public async Task<SchedulePreviewDto> PreviewAsync(Guid userId, SchedulePreviewRequest request, CancellationToken ct)
    {
        await auth.RequireAnyPermissionWithContextAsync(userId, [SchedulesModule.Read, SchedulesModule.Manage], ct);
        var tz = CronScheduleCalculator.ResolveTimeZone(request.Timezone);
        var kind = ParseScheduleKind(request.ScheduleKind);
        var anchor = request.FromUtc.HasValue
            ? NormalizeToUtc(request.FromUtc.Value)
            : clock.GetUtcNow().UtcDateTime;
        var count = Math.Clamp(request.Count ?? 5, 1, 20);

        if (kind == ScheduleKind.Cron)
        {
            var cron = CronScheduleCalculator.Parse(request.CronExpression ?? string.Empty);
            var raw = CronScheduleCalculator.GetNextOccurrences(cron, tz, anchor, count, includeSkippedDstGaps: true);
            var occurrences = raw
                .Where(o => o.Kind == CronOccurrenceKind.Fire)
                .Select(o => new SchedulePreviewOccurrenceDto(
                    o.SlotUtc,
                    o.LocalWallTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    o.Kind.ToString(),
                    o.Note))
                .ToList();
            var skipped = raw
                .Where(o => o.Kind == CronOccurrenceKind.SkippedDstGap)
                .Select(o => new SchedulePreviewOccurrenceDto(
                    o.SlotUtc,
                    o.LocalWallTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    o.Kind.ToString(),
                    o.Note))
                .ToList();
            var dstNotes = raw
                .Where(o => !string.IsNullOrWhiteSpace(o.Note))
                .Select(o => o.Note!)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            return new SchedulePreviewDto(tz.Id, cron.DescriptionZh, cron.DescriptionEn, occurrences, skipped, dstNotes);
        }

        if (!request.OneShotAtUtc.HasValue)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "一次性计划必须指定执行时间",
                new Dictionary<string, string[]> { ["oneShotAtUtc"] = ["一次性计划必须指定执行时间"] });
        }

        var oneShotUtc = NormalizeToUtc(request.OneShotAtUtc.Value);
        var localWall = TimeZoneInfo.ConvertTimeFromUtc(oneShotUtc, tz);
        var notes = new List<string>();
        string? note = null;
        if (oneShotUtc <= anchor)
        {
            note = "所选时间早于或等于基准时间";
            notes.Add(note);
        }
        else if (tz.IsAmbiguousTime(localWall))
        {
            note = $"该时刻处于夏令时回拨重叠时段，按 UTC {oneShotUtc:yyyy-MM-dd HH:mm:ss}Z 仅执行一次";
            notes.Add(note);
        }

        var oneShotOccurrence = new SchedulePreviewOccurrenceDto(
            oneShotUtc,
            localWall.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            nameof(CronOccurrenceKind.Fire),
            note);

        return new SchedulePreviewDto(
            tz.Id,
            $"一次性执行（{localWall:yyyy-MM-dd HH:mm:ss} {tz.Id}）",
            $"One-shot ({localWall:yyyy-MM-dd HH:mm:ss} {tz.Id})",
            [oneShotOccurrence],
            [],
            notes);
    }

    public async Task<JobScheduleDto> CreateAsync(Guid userId, CreateScheduleRequest request, string traceId, CancellationToken ct)
    {
        var (actor, _) = await auth.RequirePermissionWithContextAsync(userId, SchedulesModule.Manage, ct);
        var name = request.Name.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "计划名称不能为空",
                new Dictionary<string, string[]> { ["name"] = ["计划名称不能为空"] });
        }

        var jobType = request.JobType.Trim();
        if (!_specs.TryGetValue(jobType, out var spec) || !spec.AllowManualCreate)
        {
            throw ApiException.BadRequest("INVALID_JOB_TYPE", $"任务类型 {jobType} 未注册或不支持手动创建定时计划",
                new Dictionary<string, string[]> { ["jobType"] = ["仅支持已注册且允许手动调度的受控任务处理器"] });
        }

        if (serviceProvider.GetKeyedService<IJobHandler>(jobType) is null)
        {
            throw ApiException.Conflict("HANDLER_NOT_FOUND", $"任务处理器未装入：{jobType}");
        }

        await EnsureModuleEnabledAsync(spec.ModuleKey, ct);

        var payloadVersion = request.PayloadVersion ?? spec.CurrentPayloadVersion;
        if (!spec.SupportedPayloadVersions.Contains(payloadVersion))
        {
            throw ApiException.BadRequest("PAYLOAD_VERSION_UNSUPPORTED", $"不支持的任务参数版本：{jobType} v{payloadVersion}",
                new Dictionary<string, string[]> { ["payloadVersion"] = [$"不支持的参数版本 v{payloadVersion}"] });
        }

        var normalizedPayload = ValidatePayloadJson(spec, request.PayloadJson);
        var tz = CronScheduleCalculator.ResolveTimeZone(request.Timezone);
        var kind = ParseScheduleKind(request.ScheduleKind);
        var overlap = ParseOverlapPolicy(request.OverlapPolicy, spec);
        var misfire = ParseMisfirePolicy(request.MisfirePolicy, spec.DefaultMisfirePolicy);
        var now = clock.GetUtcNow().UtcDateTime;

        string? normalizedCron = null;
        DateTime? oneShotAtUtc = null;
        DateTime? nextRunAtUtc;

        if (kind == ScheduleKind.Cron)
        {
            var cron = CronScheduleCalculator.Parse(request.CronExpression ?? string.Empty);
            normalizedCron = cron.Raw;
            nextRunAtUtc = ScheduleProcessor.ComputeNextCronSlotUtc(cron, tz, now)
                ?? throw ApiException.BadRequest("INVALID_CRON_EXPRESSION", "该 Cron 表达式在未来 4 年内没有可触发时刻",
                    new Dictionary<string, string[]> { ["cronExpression"] = ["该 Cron 表达式在未来 4 年内没有可触发时刻"] });
        }
        else
        {
            if (!request.OneShotAtUtc.HasValue)
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "一次性计划必须指定执行时间",
                    new Dictionary<string, string[]> { ["oneShotAtUtc"] = ["一次性计划必须指定执行时间"] });
            }
            oneShotAtUtc = NormalizeToUtc(request.OneShotAtUtc.Value);
            if (oneShotAtUtc.Value <= now)
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "一次性计划执行时间必须晚于当前时间",
                    new Dictionary<string, string[]> { ["oneShotAtUtc"] = ["一次性计划执行时间必须晚于当前时间"] });
            }
            nextRunAtUtc = oneShotAtUtc;
        }

        DateTime? expiresAtUtc = request.ExpiresAtUtc.HasValue ? NormalizeToUtc(request.ExpiresAtUtc.Value) : null;
        if (expiresAtUtc.HasValue && (expiresAtUtc.Value <= now || (oneShotAtUtc.HasValue && expiresAtUtc.Value < oneShotAtUtc.Value)))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "有效期截止时间必须晚于当前时间且不早于计划执行时间",
                new Dictionary<string, string[]> { ["expiresAtUtc"] = ["有效期截止时间无效"] });
        }

        var ownerId = request.OwnerId ?? actor.UserId;
        var owner = await db.Users.AsNoTracking()
            .Where(u => u.Id == ownerId)
            .Select(u => new { u.Id, u.IsActive })
            .FirstOrDefaultAsync(ct);
        if (owner is null || (spec.ExecutionIdentity == ScheduleExecutionIdentity.Owner && !owner.IsActive))
        {
            throw ApiException.BadRequest("INVALID_OWNER", "指定的计划负责人不存在或已停用",
                new Dictionary<string, string[]> { ["ownerId"] = ["负责人不存在或已停用"] });
        }

        var schedule = new JobSchedule
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            JobType = jobType,
            PayloadVersion = payloadVersion,
            PayloadJson = normalizedPayload,
            ScheduleKind = kind,
            CronExpression = normalizedCron,
            OneShotAtUtc = oneShotAtUtc,
            Timezone = tz.Id,
            OwnerId = ownerId,
            ExecutionIdentity = spec.ExecutionIdentity,
            OverlapPolicy = overlap,
            MisfirePolicy = misfire,
            Status = ScheduleStatus.Active,
            NeedsHandover = false,
            NextRunAtUtc = nextRunAtUtc,
            SourceModuleKey = spec.ModuleKey,
            ExpiresAtUtc = expiresAtUtc,
            RowVersion = Guid.NewGuid(),
            CreatedById = actor.UserId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        db.Set<JobSchedule>().Add(schedule);
        audit.Stage(actor.UserId, actor.DisplayName, "schedules.create", "JobSchedule", schedule.Id.ToString(), "Success", traceId,
            new Dictionary<string, object?> { ["scheduleId"] = schedule.Id, ["jobType"] = schedule.JobType });
        await db.SaveChangesAsync(ct);

        return (await MapSchedulesAsync([schedule], ct))[0];
    }

    public async Task<JobScheduleDto> UpdateAsync(Guid userId, Guid id, UpdateScheduleRequest request, string traceId, CancellationToken ct)
    {
        var (actor, _) = await auth.RequirePermissionWithContextAsync(userId, SchedulesModule.Manage, ct);
        var schedule = await db.Set<JobSchedule>().FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw ApiException.NotFound("SCHEDULE_NOT_FOUND", "计划不存在");

        schedule.CheckVersion(request.RowVersion);
        if (schedule.Status is ScheduleStatus.Completed or ScheduleStatus.Expired)
        {
            throw ApiException.Conflict("SCHEDULE_STATE_INVALID", "已完成或已过期的计划不可编辑");
        }

        if (!_specs.TryGetValue(schedule.JobType, out var spec))
        {
            throw ApiException.Conflict("HANDLER_NOT_FOUND", $"任务处理器未注册：{schedule.JobType}");
        }

        await EnsureModuleEnabledAsync(schedule.SourceModuleKey, ct);

        if (request.Name is not null)
        {
            var trimmed = request.Name.Trim();
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "计划名称不能为空",
                    new Dictionary<string, string[]> { ["name"] = ["计划名称不能为空"] });
            }
            schedule.Name = trimmed;
        }

        if (request.PayloadVersion.HasValue)
        {
            if (!spec.SupportedPayloadVersions.Contains(request.PayloadVersion.Value))
            {
                throw ApiException.BadRequest("PAYLOAD_VERSION_UNSUPPORTED", $"不支持的任务参数版本：{schedule.JobType} v{request.PayloadVersion.Value}",
                    new Dictionary<string, string[]> { ["payloadVersion"] = [$"不支持的参数版本 v{request.PayloadVersion.Value}"] });
            }
            schedule.PayloadVersion = request.PayloadVersion.Value;
        }

        if (request.PayloadJson is not null)
        {
            schedule.PayloadJson = ValidatePayloadJson(spec, request.PayloadJson);
        }

        var tz = CronScheduleCalculator.ResolveTimeZone(request.Timezone ?? schedule.Timezone);
        schedule.Timezone = tz.Id;

        var kind = request.ScheduleKind is not null ? ParseScheduleKind(request.ScheduleKind) : schedule.ScheduleKind;
        schedule.ScheduleKind = kind;

        if (request.OverlapPolicy is not null)
        {
            schedule.OverlapPolicy = ParseOverlapPolicy(request.OverlapPolicy, spec);
        }
        if (request.MisfirePolicy is not null)
        {
            schedule.MisfirePolicy = ParseMisfirePolicy(request.MisfirePolicy, schedule.MisfirePolicy);
        }

        var now = clock.GetUtcNow().UtcDateTime;
        if (kind == ScheduleKind.Cron)
        {
            var rawCron = request.CronExpression ?? schedule.CronExpression ?? string.Empty;
            var cron = CronScheduleCalculator.Parse(rawCron);
            schedule.CronExpression = cron.Raw;
            schedule.OneShotAtUtc = null;
            schedule.NextRunAtUtc = schedule.Status == ScheduleStatus.Active
                ? ScheduleProcessor.ComputeNextCronSlotUtc(cron, tz, now)
                    ?? throw ApiException.BadRequest("INVALID_CRON_EXPRESSION", "该 Cron 表达式在未来 4 年内没有可触发时刻")
                : null;
        }
        else
        {
            var targetUtc = request.OneShotAtUtc.HasValue
                ? NormalizeToUtc(request.OneShotAtUtc.Value)
                : schedule.OneShotAtUtc;
            if (!targetUtc.HasValue)
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "一次性计划必须指定执行时间",
                    new Dictionary<string, string[]> { ["oneShotAtUtc"] = ["一次性计划必须指定执行时间"] });
            }
            if (targetUtc.Value <= now)
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "一次性计划执行时间必须晚于当前时间",
                    new Dictionary<string, string[]> { ["oneShotAtUtc"] = ["一次性计划执行时间必须晚于当前时间"] });
            }
            schedule.CronExpression = null;
            schedule.OneShotAtUtc = targetUtc.Value;
            schedule.NextRunAtUtc = schedule.Status == ScheduleStatus.Active ? targetUtc.Value : null;
        }

        if (request.ExpiresAtUtc.HasValue)
        {
            var expires = NormalizeToUtc(request.ExpiresAtUtc.Value);
            if (expires <= now || (schedule.OneShotAtUtc.HasValue && expires < schedule.OneShotAtUtc.Value))
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "有效期截止时间必须晚于当前时间且不早于计划执行时间",
                    new Dictionary<string, string[]> { ["expiresAtUtc"] = ["有效期截止时间无效"] });
            }
            schedule.ExpiresAtUtc = expires;
        }
        else if (kind == ScheduleKind.Cron)
        {
            schedule.ExpiresAtUtc = null;
        }

        audit.Stage(actor.UserId, actor.DisplayName, "schedules.update", "JobSchedule", schedule.Id.ToString(), "Success", traceId,
            new Dictionary<string, object?> { ["scheduleId"] = schedule.Id, ["jobType"] = schedule.JobType });
        await db.SaveChangesAsync(ct);

        return (await MapSchedulesAsync([schedule], ct))[0];
    }

    public async Task<JobScheduleDto> PauseAsync(Guid userId, Guid id, PauseScheduleRequest request, string traceId, CancellationToken ct)
    {
        var (actor, _) = await auth.RequirePermissionWithContextAsync(userId, SchedulesModule.Manage, ct);
        var schedule = await db.Set<JobSchedule>().FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw ApiException.NotFound("SCHEDULE_NOT_FOUND", "计划不存在");

        schedule.CheckVersion(request.RowVersion);
        if (schedule.Status is ScheduleStatus.Completed or ScheduleStatus.Expired)
        {
            throw ApiException.Conflict("SCHEDULE_STATE_INVALID", "已完成或已过期的计划不可暂停");
        }

        if (schedule.Status != ScheduleStatus.Paused)
        {
            var reason = string.IsNullOrWhiteSpace(request.Reason) ? "MANUAL" : request.Reason.Trim();
            schedule.Status = ScheduleStatus.Paused;
            schedule.PauseReason = reason.Length > 128 ? reason[..128] : reason;
            schedule.NextRunAtUtc = null;
            audit.Stage(actor.UserId, actor.DisplayName, "schedules.pause", "JobSchedule", schedule.Id.ToString(), "Success", traceId,
                new Dictionary<string, object?> { ["scheduleId"] = schedule.Id, ["jobType"] = schedule.JobType, ["reason"] = schedule.PauseReason });
            await db.SaveChangesAsync(ct);
        }

        return (await MapSchedulesAsync([schedule], ct))[0];
    }

    public async Task<JobScheduleDto> ResumeAsync(Guid userId, Guid id, ResumeScheduleRequest request, string traceId, CancellationToken ct)
    {
        var (actor, _) = await auth.RequirePermissionWithContextAsync(userId, SchedulesModule.Manage, ct);
        var schedule = await db.Set<JobSchedule>().FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw ApiException.NotFound("SCHEDULE_NOT_FOUND", "计划不存在");

        schedule.CheckVersion(request.RowVersion);
        if (schedule.Status != ScheduleStatus.Paused)
        {
            throw ApiException.Conflict("SCHEDULE_STATE_INVALID", "仅已暂停的计划可以恢复");
        }
        if (schedule.NeedsHandover)
        {
            throw ApiException.Conflict("SCHEDULE_NEEDS_HANDOVER", "该计划原负责人已停用，请先移交新负责人后再恢复");
        }

        await EnsureModuleEnabledAsync(schedule.SourceModuleKey, ct);
        if (ModuleCatalog.GetOwnerModuleKeyForJobType(schedule.JobType) is { } jobOwnerModule && jobOwnerModule != schedule.SourceModuleKey)
        {
            await EnsureModuleEnabledAsync(jobOwnerModule, ct);
        }

        if (schedule.ExecutionIdentity == ScheduleExecutionIdentity.Owner)
        {
            var ownerActive = await db.Users.AsNoTracking().AnyAsync(u => u.Id == schedule.OwnerId && u.IsActive, ct);
            if (!ownerActive)
            {
                schedule.NeedsHandover = true;
                schedule.PauseReason = "OWNER_DEACTIVATED";
                await db.SaveChangesAsync(ct);
                throw ApiException.Conflict("SCHEDULE_OWNER_INACTIVE", "当前负责人已停用，请先移交新负责人后再恢复");
            }
        }

        if (!_specs.TryGetValue(schedule.JobType, out var spec) || serviceProvider.GetKeyedService<IJobHandler>(schedule.JobType) is null)
        {
            throw ApiException.Conflict("HANDLER_NOT_FOUND", $"任务处理器未注册：{schedule.JobType}");
        }
        if (!spec.SupportedPayloadVersions.Contains(schedule.PayloadVersion))
        {
            throw ApiException.Conflict("PAYLOAD_VERSION_UNSUPPORTED", $"不支持的任务参数版本：{schedule.JobType} v{schedule.PayloadVersion}");
        }

        var now = clock.GetUtcNow().UtcDateTime;
        DateTime nextRunAtUtc;
        if (schedule.ScheduleKind == ScheduleKind.Cron)
        {
            var tz = CronScheduleCalculator.ResolveTimeZone(schedule.Timezone);
            var cron = CronScheduleCalculator.Parse(schedule.CronExpression!);
            nextRunAtUtc = ScheduleProcessor.ComputeNextCronSlotUtc(cron, tz, now)
                ?? throw ApiException.Conflict("INVALID_CRON_EXPRESSION", "无法计算该 Cron 的下一次触发时间");
        }
        else
        {
            if (!schedule.OneShotAtUtc.HasValue || schedule.OneShotAtUtc.Value <= now)
            {
                throw ApiException.Conflict("SCHEDULE_ONESHOT_IN_PAST", "一次性计划的执行时间已过，请先编辑新的未来执行时间后再恢复");
            }
            nextRunAtUtc = schedule.OneShotAtUtc.Value;
        }

        schedule.Status = ScheduleStatus.Active;
        schedule.PauseReason = null;
        schedule.NextRunAtUtc = nextRunAtUtc;
        audit.Stage(actor.UserId, actor.DisplayName, "schedules.resume", "JobSchedule", schedule.Id.ToString(), "Success", traceId,
            new Dictionary<string, object?> { ["scheduleId"] = schedule.Id, ["jobType"] = schedule.JobType });
        await db.SaveChangesAsync(ct);

        return (await MapSchedulesAsync([schedule], ct))[0];
    }

    public async Task<JobScheduleDto> HandoverAsync(Guid userId, Guid id, HandoverScheduleRequest request, string traceId, CancellationToken ct)
    {
        var (actor, _) = await auth.RequirePermissionWithContextAsync(userId, SchedulesModule.Manage, ct);
        var schedule = await db.Set<JobSchedule>().FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw ApiException.NotFound("SCHEDULE_NOT_FOUND", "计划不存在");

        schedule.CheckVersion(request.RowVersion);
        if (schedule.ExecutionIdentity != ScheduleExecutionIdentity.Owner)
        {
            throw ApiException.Conflict("SCHEDULE_HANDOVER_NOT_APPLICABLE", "系统维护身份的计划无需移交负责人");
        }

        var newOwnerActive = await db.Users.AsNoTracking()
            .AnyAsync(u => u.Id == request.NewOwnerId && u.IsActive, ct);
        if (!newOwnerActive)
        {
            throw ApiException.BadRequest("INVALID_OWNER", "新负责人不存在或已停用",
                new Dictionary<string, string[]> { ["newOwnerId"] = ["新负责人不存在或已停用"] });
        }

        var previousOwnerId = schedule.OwnerId;
        schedule.OwnerId = request.NewOwnerId;
        schedule.NeedsHandover = false;
        // Handover NEVER auto-resumes a paused schedule; operators explicitly resume after verifying ownership.
        if (string.Equals(schedule.PauseReason, "OWNER_DEACTIVATED", StringComparison.Ordinal))
        {
            schedule.PauseReason = null;
        }

        audit.Stage(actor.UserId, actor.DisplayName, "schedules.handover", "JobSchedule", schedule.Id.ToString(), "Success", traceId,
            new Dictionary<string, object?>
            {
                ["scheduleId"] = schedule.Id,
                ["jobType"] = schedule.JobType,
                ["previousOwnerId"] = previousOwnerId,
                ["newOwnerId"] = request.NewOwnerId,
                ["reason"] = request.Reason?.Trim()
            });
        await db.SaveChangesAsync(ct);

        return (await MapSchedulesAsync([schedule], ct))[0];
    }

    public async Task<ScheduleRunDto> ManualRunAsync(
        Guid userId,
        Guid id,
        ManualRunScheduleRequest? request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await auth.RequirePermissionWithContextAsync(userId, SchedulesModule.Run, ct);
        var schedule = await db.Set<JobSchedule>().FirstOrDefaultAsync(s => s.Id == id, ct)
            ?? throw ApiException.NotFound("SCHEDULE_NOT_FOUND", "计划不存在");

        if (schedule.Status is ScheduleStatus.Completed or ScheduleStatus.Expired)
        {
            throw ApiException.Conflict("SCHEDULE_STATE_INVALID", "已完成或已过期的计划不能手动触发");
        }

        await EnsureModuleEnabledAsync(schedule.SourceModuleKey, ct);
        if (ModuleCatalog.GetOwnerModuleKeyForJobType(schedule.JobType) is { } jobOwnerModule && jobOwnerModule != schedule.SourceModuleKey)
        {
            await EnsureModuleEnabledAsync(jobOwnerModule, ct);
        }

        if (!_specs.TryGetValue(schedule.JobType, out var spec) || serviceProvider.GetKeyedService<IJobHandler>(schedule.JobType) is null)
        {
            throw ApiException.Conflict("HANDLER_NOT_FOUND", $"任务处理器未注册：{schedule.JobType}");
        }
        if (!spec.SupportedPayloadVersions.Contains(schedule.PayloadVersion))
        {
            throw ApiException.Conflict("PAYLOAD_VERSION_UNSUPPORTED", $"不支持的任务参数版本：{schedule.JobType} v{schedule.PayloadVersion}");
        }
        if (schedule.ExecutionIdentity == ScheduleExecutionIdentity.Owner)
        {
            var ownerActive = await db.Users.AsNoTracking().AnyAsync(u => u.Id == schedule.OwnerId && u.IsActive, ct);
            if (!ownerActive)
            {
                throw ApiException.Conflict("SCHEDULE_OWNER_INACTIVE", "当前负责人已停用，请先移交新负责人后再触发");
            }
        }

        var requestKey = string.IsNullOrWhiteSpace(request?.RequestKey) ? null : request.RequestKey.Trim();
        if (requestKey is not null)
        {
            var existing = await db.Set<ScheduleRun>().AsNoTracking()
                .FirstOrDefaultAsync(r => r.ScheduleId == id && r.RequestKey == requestKey, ct);
            if (existing is not null)
            {
                return (await MapRunsAsync(schedule, [existing], userId, ct))[0];
            }
        }

        if (schedule.OverlapPolicy == ScheduleOverlapPolicy.Skip)
        {
            var hasActiveRun = await db.Set<ScheduleRun>().AsNoTracking()
                .AnyAsync(r => r.ScheduleId == id
                    && (r.Status == ScheduleRunStatus.Pending || r.Status == ScheduleRunStatus.Running), ct);
            if (hasActiveRun)
            {
                throw ApiException.Conflict("SCHEDULE_OVERLAP_ACTIVE", "该计划已有正在排队或运行中的实例，已按重叠策略拒绝重复触发");
            }
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var runId = Guid.CreateVersion7();
        var correlationId = string.IsNullOrWhiteSpace(traceId) ? $"sched-manual:{schedule.Id:N}:{runId:N}" : traceId;

        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;
        try
        {
            var job = queue.StageRawEnqueue(
                ownerId: schedule.OwnerId,
                jobType: schedule.JobType,
                payloadJson: schedule.PayloadJson,
                dedupKey: null,
                correlationId: correlationId,
                payloadVersion: schedule.PayloadVersion,
                scheduleRunId: runId);

            var run = new ScheduleRun
            {
                Id = runId,
                ScheduleId = schedule.Id,
                TriggerType = ScheduleRunTriggerType.Manual,
                ScheduledAtUtc = null,
                RequestKey = requestKey,
                Status = ScheduleRunStatus.Pending,
                JobId = job.Id,
                PayloadVersion = schedule.PayloadVersion,
                Attempts = 0,
                TriggeredById = actor.UserId,
                CorrelationId = correlationId,
                CreatedAtUtc = now,
                UpdatedAtUtc = now
            };
            db.Set<ScheduleRun>().Add(run);

            // Manual run MUST NOT alter NextRunAtUtc.
            schedule.LastRunAtUtc = now;
            schedule.LastRunStatus = nameof(ScheduleRunStatus.Pending);

            audit.Stage(actor.UserId, actor.DisplayName, "schedules.manual_run", "JobSchedule", schedule.Id.ToString(), "Success", traceId,
                new Dictionary<string, object?>
                {
                    ["scheduleId"] = schedule.Id,
                    ["scheduleRunId"] = run.Id,
                    ["jobId"] = job.Id,
                    ["jobType"] = schedule.JobType,
                    ["triggerType"] = nameof(ScheduleRunTriggerType.Manual),
                    ["requestKey"] = requestKey
                });

            await db.SaveChangesAsync(ct);
            if (tx is not null) await tx.CommitAsync(ct);

            queue.NotifyCommitted(schedule.JobType);
            return (await MapRunsAsync(schedule, [run], userId, ct))[0];
        }
        catch (DbUpdateException ex) when (requestKey is not null
            && ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            if (tx is not null) await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var existing = await db.Set<ScheduleRun>().AsNoTracking()
                .FirstOrDefaultAsync(r => r.ScheduleId == id && r.RequestKey == requestKey, ct);
            if (existing is not null)
            {
                return (await MapRunsAsync(schedule, [existing], userId, ct))[0];
            }
            throw;
        }
    }

    public async Task<PagedResult<ScheduleRunDto>> ListRunsAsync(Guid userId, Guid scheduleId, int? page, int? pageSize, CancellationToken ct)
    {
        await auth.RequirePermissionWithContextAsync(userId, SchedulesModule.Read, ct);
        var schedule = await db.Set<JobSchedule>().AsNoTracking().FirstOrDefaultAsync(s => s.Id == scheduleId, ct)
            ?? throw ApiException.NotFound("SCHEDULE_NOT_FOUND", "计划不存在");

        var (p, ps) = PaginationHelper.Normalize(page, pageSize);
        var query = db.Set<ScheduleRun>().AsNoTracking().Where(r => r.ScheduleId == scheduleId);
        var total = await query.CountAsync(ct);
        var rows = await query
            .OrderByDescending(r => r.CreatedAtUtc)
            .ThenByDescending(r => r.Id)
            .Skip((p - 1) * ps)
            .Take(ps)
            .ToListAsync(ct);

        var items = await MapRunsAsync(schedule, rows, userId, ct);
        return new PagedResult<ScheduleRunDto>(items, p, ps, total);
    }

    public async Task<ScheduleRunDto> RetryRunAsync(Guid userId, Guid scheduleId, Guid runId, string traceId, CancellationToken ct)
    {
        var (actor, _) = await auth.RequirePermissionWithContextAsync(userId, SchedulesModule.Run, ct);
        var schedule = await db.Set<JobSchedule>().FirstOrDefaultAsync(s => s.Id == scheduleId, ct)
            ?? throw ApiException.NotFound("SCHEDULE_NOT_FOUND", "计划不存在");

        var targetRun = await db.Set<ScheduleRun>().AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == runId && r.ScheduleId == scheduleId, ct)
            ?? throw ApiException.NotFound("SCHEDULE_RUN_NOT_FOUND", "执行记录不存在");

        if (targetRun.Status != ScheduleRunStatus.Failed)
        {
            throw ApiException.Conflict("RUN_NOT_FAILED", "仅失败状态的执行记录可以发起重试");
        }

        await EnsureModuleEnabledAsync(schedule.SourceModuleKey, ct);
        if (ModuleCatalog.GetOwnerModuleKeyForJobType(schedule.JobType) is { } jobOwnerModule && jobOwnerModule != schedule.SourceModuleKey)
        {
            await EnsureModuleEnabledAsync(jobOwnerModule, ct);
        }

        if (!_specs.TryGetValue(schedule.JobType, out var spec) || serviceProvider.GetKeyedService<IJobHandler>(schedule.JobType) is null)
        {
            throw ApiException.Conflict("HANDLER_NOT_FOUND", $"任务处理器未注册：{schedule.JobType}");
        }
        if (!spec.SupportedPayloadVersions.Contains(schedule.PayloadVersion))
        {
            throw ApiException.Conflict("PAYLOAD_VERSION_UNSUPPORTED", $"不支持的任务参数版本：{schedule.JobType} v{schedule.PayloadVersion}");
        }
        if (schedule.ExecutionIdentity == ScheduleExecutionIdentity.Owner)
        {
            var ownerActive = await db.Users.AsNoTracking().AnyAsync(u => u.Id == schedule.OwnerId && u.IsActive, ct);
            if (!ownerActive)
            {
                throw ApiException.Conflict("SCHEDULE_OWNER_INACTIVE", "当前负责人已停用，请先移交新负责人后再重试");
            }
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var newRunId = Guid.CreateVersion7();
        var correlationId = string.IsNullOrWhiteSpace(traceId) ? $"sched-retry:{schedule.Id:N}:{newRunId:N}" : traceId;

        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(ct)
            : null;

        var job = queue.StageRawEnqueue(
            ownerId: schedule.OwnerId,
            jobType: schedule.JobType,
            payloadJson: schedule.PayloadJson,
            dedupKey: null,
            correlationId: correlationId,
            payloadVersion: schedule.PayloadVersion,
            scheduleRunId: newRunId);

        var retryRun = new ScheduleRun
        {
            Id = newRunId,
            ScheduleId = schedule.Id,
            TriggerType = ScheduleRunTriggerType.Retry,
            ScheduledAtUtc = null,
            RetryOfRunId = targetRun.Id,
            Status = ScheduleRunStatus.Pending,
            JobId = job.Id,
            PayloadVersion = schedule.PayloadVersion,
            Attempts = 0,
            TriggeredById = actor.UserId,
            CorrelationId = correlationId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };
        db.Set<ScheduleRun>().Add(retryRun);

        schedule.LastRunAtUtc = now;
        schedule.LastRunStatus = nameof(ScheduleRunStatus.Pending);

        audit.Stage(actor.UserId, actor.DisplayName, "schedules.retry_run", "JobSchedule", schedule.Id.ToString(), "Success", traceId,
            new Dictionary<string, object?>
            {
                ["scheduleId"] = schedule.Id,
                ["scheduleRunId"] = retryRun.Id,
                ["retryOfRunId"] = targetRun.Id,
                ["jobId"] = job.Id,
                ["jobType"] = schedule.JobType,
                ["triggerType"] = nameof(ScheduleRunTriggerType.Retry)
            });

        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);

        queue.NotifyCommitted(schedule.JobType);
        return (await MapRunsAsync(schedule, [retryRun], userId, ct))[0];
    }

    private async Task<List<JobScheduleDto>> MapSchedulesAsync(List<JobSchedule> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var ownerIds = rows.Select(r => r.OwnerId).Distinct().ToArray();
        var owners = await db.Users.AsNoTracking()
            .Where(u => ownerIds.Contains(u.Id))
            .Select(u => new { u.Id, u.DisplayName, u.IsActive })
            .ToDictionaryAsync(u => u.Id, ct);

        return rows.Select(s =>
        {
            owners.TryGetValue(s.OwnerId, out var owner);
            return new JobScheduleDto(
                s.Id,
                s.Name,
                s.JobType,
                s.PayloadVersion,
                string.IsNullOrWhiteSpace(s.PayloadJson) ? "{}" : s.PayloadJson,
                s.ScheduleKind.ToString(),
                s.CronExpression,
                s.OneShotAtUtc,
                s.Timezone,
                s.OwnerId,
                owner?.DisplayName,
                owner?.IsActive ?? false,
                s.ExecutionIdentity.ToString(),
                s.OverlapPolicy.ToString(),
                s.MisfirePolicy.ToString(),
                s.Status.ToString(),
                s.PauseReason,
                s.NeedsHandover,
                s.NextRunAtUtc,
                s.LastRunAtUtc,
                s.LastRunStatus,
                s.SourceModuleKey,
                s.SourceResourceType,
                s.SourceResourceId,
                s.ExpiresAtUtc,
                s.RowVersion.ToString(),
                s.CreatedAtUtc,
                s.UpdatedAtUtc);
        }).ToList();
    }

    private async Task<List<ScheduleRunDto>> MapRunsAsync(
        JobSchedule schedule,
        List<ScheduleRun> runs,
        Guid viewerUserId,
        CancellationToken ct)
    {
        if (runs.Count == 0) return [];

        var triggerUserIds = runs.Where(r => r.TriggeredById.HasValue).Select(r => r.TriggeredById!.Value).Distinct().ToArray();
        var userNames = triggerUserIds.Length == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking()
                .Where(u => triggerUserIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        var moduleEnabled = moduleStates is null || await moduleStates.IsEnabledAsync(schedule.SourceModuleKey, ct);
        if (moduleEnabled && moduleStates is not null
            && ModuleCatalog.GetOwnerModuleKeyForJobType(schedule.JobType) is { } ownerMod
            && ownerMod != schedule.SourceModuleKey)
        {
            moduleEnabled = await moduleStates.IsEnabledAsync(ownerMod, ct);
        }

        var handler = serviceProvider.GetKeyedService<IJobHandler>(schedule.JobType);
        var hasSupportedSpec = _specs.TryGetValue(schedule.JobType, out var spec);

        // Strictly separate schedules.read from job result download authorization:
        // Only the job's owner with active module + valid IJobResultAccess permission receives canDownloadResult = true.
        var downloadableJobIds = new HashSet<Guid>();
        if (moduleEnabled && fileStorage is not null && handler is IJobResultAccess access)
        {
            var succeededJobIds = runs
                .Where(r => r.Status == ScheduleRunStatus.Succeeded && r.JobId.HasValue)
                .Select(r => r.JobId!.Value)
                .Distinct()
                .ToArray();

            if (succeededJobIds.Length > 0)
            {
                var now = clock.GetUtcNow().UtcDateTime;
                var ownedResults = await db.Jobs.AsNoTracking()
                    .Where(j => succeededJobIds.Contains(j.Id)
                        && j.OwnerId == viewerUserId
                        && j.Status == BackgroundJobStatus.Succeeded
                        && j.ResultFileId.HasValue
                        && db.Files.Any(f => f.Id == j.ResultFileId
                            && f.OwnerId == viewerUserId
                            && f.Status == "Active"
                            && (f.ExpiresAtUtc == null || f.ExpiresAtUtc > now)))
                    .Select(j => new JobResultRequest(j.Id, j.PayloadJson))
                    .ToArrayAsync(ct);

                if (ownedResults.Length > 0)
                {
                    try
                    {
                        var decisions = await access.EvaluateDownloadsAsync(viewerUserId, schedule.JobType, ownedResults, ct);
                        foreach (var item in ownedResults)
                        {
                            if (decisions.TryGetValue(item.Id, out var decision) && decision.Denial is null)
                            {
                                downloadableJobIds.Add(item.Id);
                            }
                        }
                    }
                    catch (ApiException ex) when (ex.StatusCode == StatusCodes.Status403Forbidden)
                    {
                        // Permission denial suppresses download capability without blocking schedule run history visibility.
                    }
                }
            }
        }

        return runs.Select(r =>
        {
            var canRetry = moduleEnabled
                && handler is not null
                && hasSupportedSpec
                && spec!.SupportedPayloadVersions.Contains(schedule.PayloadVersion)
                && r.Status == ScheduleRunStatus.Failed;
            var canDownload = r.JobId.HasValue && downloadableJobIds.Contains(r.JobId.Value);

            return new ScheduleRunDto(
                r.Id,
                r.ScheduleId,
                r.TriggerType.ToString(),
                r.ScheduledAtUtc,
                r.RequestKey,
                r.RetryOfRunId,
                r.Status.ToString(),
                r.SkipReason,
                r.JobId,
                r.PayloadVersion,
                r.Attempts,
                r.StartedAtUtc,
                r.FinishedAtUtc,
                r.ErrorMessage,
                r.TriggeredById,
                r.TriggeredById.HasValue && userNames.TryGetValue(r.TriggeredById.Value, out var name) ? name : null,
                r.CorrelationId,
                r.CreatedAtUtc,
                r.UpdatedAtUtc,
                canRetry,
                canDownload);
        }).ToList();
    }

    private async Task EnsureModuleEnabledAsync(string moduleKey, CancellationToken ct)
    {
        if (moduleStates is not null && !await moduleStates.IsEnabledAsync(moduleKey, ct))
        {
            throw ApiException.Conflict("MODULE_DISABLED", $"目标任务所属模块 {moduleKey} 当前未处于启用状态，无法执行此操作");
        }
    }

    private static ScheduleKind ParseScheduleKind(string raw)
    {
        if (Enum.TryParse<ScheduleKind>(raw?.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
        {
            return parsed;
        }
        throw ApiException.BadRequest("VALIDATION_ERROR", "计划类型仅支持 Cron 或 OneShot",
            new Dictionary<string, string[]> { ["scheduleKind"] = ["计划类型仅支持 Cron 或 OneShot"] });
    }

    private static ScheduleOverlapPolicy ParseOverlapPolicy(string? raw, SchedulableJobSpec spec)
    {
        var policy = ScheduleOverlapPolicy.Skip;
        if (!string.IsNullOrWhiteSpace(raw))
        {
            if (!Enum.TryParse(raw.Trim(), ignoreCase: true, out policy) || !Enum.IsDefined(policy))
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "重叠策略仅支持 Skip 或 Allow",
                    new Dictionary<string, string[]> { ["overlapPolicy"] = ["重叠策略仅支持 Skip 或 Allow"] });
            }
        }
        if (policy == ScheduleOverlapPolicy.Allow && !spec.SupportsOverlap)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", $"任务类型 {spec.JobType} 不支持重叠执行",
                new Dictionary<string, string[]> { ["overlapPolicy"] = ["该任务类型不支持重叠执行"] });
        }
        return policy;
    }

    private static ScheduleMisfirePolicy ParseMisfirePolicy(string? raw, ScheduleMisfirePolicy fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        if (Enum.TryParse<ScheduleMisfirePolicy>(raw.Trim(), ignoreCase: true, out var parsed) && Enum.IsDefined(parsed))
        {
            return parsed;
        }
        throw ApiException.BadRequest("VALIDATION_ERROR", "错过触发策略仅支持 Skip、CoalesceOnce 或 Expire",
            new Dictionary<string, string[]> { ["misfirePolicy"] = ["错过触发策略无效"] });
    }

    private static string ValidatePayloadJson(SchedulableJobSpec spec, string? rawPayload)
    {
        var candidate = string.IsNullOrWhiteSpace(rawPayload) ? "{}" : rawPayload.Trim();
        try
        {
            using var doc = JsonDocument.Parse(candidate);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw ApiException.BadRequest("INVALID_PAYLOAD", "任务参数必须是合法的 JSON 对象",
                    new Dictionary<string, string[]> { ["payloadJson"] = ["任务参数必须是 JSON 对象"] });
            }
        }
        catch (JsonException)
        {
            throw ApiException.BadRequest("INVALID_PAYLOAD", "任务参数不是合法的 JSON 格式",
                new Dictionary<string, string[]> { ["payloadJson"] = ["请输入合法的 JSON 对象"] });
        }

        if (spec.ValidatePayload is not null)
        {
            var result = spec.ValidatePayload(candidate);
            if (!result.IsValid)
            {
                throw ApiException.BadRequest("INVALID_PAYLOAD", result.ErrorMessage!,
                    new Dictionary<string, string[]> { ["payloadJson"] = [result.ErrorMessage!] });
            }
            return string.IsNullOrWhiteSpace(result.NormalizedJson) ? candidate : result.NormalizedJson;
        }

        return candidate;
    }

    private static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
