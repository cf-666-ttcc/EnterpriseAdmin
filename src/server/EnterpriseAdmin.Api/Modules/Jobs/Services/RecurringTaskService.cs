using System.Text.Json;
using System.Text.RegularExpressions;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Identity;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Controllers;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

internal sealed class MaintenanceCleanupRecurringHandler(MaintenanceJobs maintenance) : IRecurringTaskHandler
{
    public RecurringTaskTemplateDescriptor Descriptor { get; } = new(
        TemplateKey: MaintenanceJobs.FileCleanupRecurringId,
        DisplayName: "过期私有文件清理",
        Description: "定时扫描已过期且无活跃引用链接的文件并清理物理存储。",
        DefaultCron: "*/10 * * * *",
        DefaultPayloadJson: "{}",
        OwnerModuleKey: JobsModule.ModuleKey,
        IsBuiltInDefault: true,
        DefaultTaskKey: MaintenanceJobs.FileCleanupRecurringId,
        DefaultTaskName: "过期私有文件自动清理");

    public Task ExecuteAsync(RecurringTaskExecutionContext context, CancellationToken ct) =>
        maintenance.CleanupExpiredFilesJobAsync(ct);
}

internal sealed class MaintenanceRetentionRecurringHandler(MaintenanceJobs maintenance) : IRecurringTaskHandler
{
    public RecurringTaskTemplateDescriptor Descriptor { get; } = new(
        TemplateKey: MaintenanceJobs.DataRetentionRecurringId,
        DisplayName: "历史任务与已读通知归档",
        Description: "按保留天数配置清理已完成的过期任务记录与已读站内通知。",
        DefaultCron: "0 2 * * *",
        DefaultPayloadJson: "{}",
        OwnerModuleKey: JobsModule.ModuleKey,
        IsBuiltInDefault: true,
        DefaultTaskKey: MaintenanceJobs.DataRetentionRecurringId,
        DefaultTaskName: "历史任务与已读通知归档");

    public Task ExecuteAsync(RecurringTaskExecutionContext context, CancellationToken ct) =>
        maintenance.ApplyRetentionJobAsync(ct);
}

public sealed partial class RecurringTaskExecutor(
    AppDbContext db,
    IEnumerable<IRecurringTaskHandler> handlers,
    TimeProvider clock,
    ILogger<RecurringTaskExecutor> logger,
    IModuleStateProvider? moduleStates = null)
{
    public async Task ExecuteAsync(Guid taskId, CancellationToken ct)
    {
        var task = await db.RecurringTasks.FirstOrDefaultAsync(x => x.Id == taskId, ct);
        if (task is null || !task.IsEnabled)
        {
            return;
        }

        var handler = handlers.FirstOrDefault(h =>
            string.Equals(h.Descriptor.TemplateKey, task.TemplateKey, StringComparison.Ordinal));
        if (handler is null)
        {
            LogMissingHandler(logger, task.TaskKey, task.TemplateKey);
            return;
        }

        if (moduleStates is not null && !await moduleStates.IsEnabledAsync(handler.Descriptor.OwnerModuleKey, ct))
        {
            LogDisabledModule(logger, task.TaskKey, handler.Descriptor.OwnerModuleKey);
            return;
        }

        task.LastTriggeredAtUtc = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);

        await handler.ExecuteAsync(
            new RecurringTaskExecutionContext(task.Id, task.TaskKey, task.CreatedById, task.PayloadJson),
            ct);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recurring task {TaskKey} skipped because template {TemplateKey} is not registered.")]
    private static partial void LogMissingHandler(ILogger logger, string taskKey, string templateKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Recurring task {TaskKey} skipped because owner module {ModuleKey} is disabled.")]
    private static partial void LogDisabledModule(ILogger logger, string taskKey, string moduleKey);
}

public sealed partial class RecurringTaskService(
    AppDbContext db,
    IRecurringJobManager recurringJobs,
    IEnumerable<IRecurringTaskHandler> handlers,
    IAuditWriter audit,
    TimeProvider clock,
    IUserDirectoryReader userDirectory,
    IModuleStateProvider? moduleStates = null)
{
    private static readonly Regex TaskKeyRegex = GeneratedTaskKeyRegex();

    [GeneratedRegex("^[a-z0-9][a-z0-9._-]{1,62}$", RegexOptions.CultureInvariant)]
    private static partial Regex GeneratedTaskKeyRegex();

    public async Task<IReadOnlyList<RecurringTaskTemplateDto>> GetTemplatesAsync(CancellationToken ct)
    {
        var list = new List<RecurringTaskTemplateDto>();
        foreach (var descriptor in handlers.Select(h => h.Descriptor).OrderBy(d => d.DisplayName, StringComparer.Ordinal))
        {
            var moduleEnabled = moduleStates is null || await moduleStates.IsEnabledAsync(descriptor.OwnerModuleKey, ct);
            list.Add(new RecurringTaskTemplateDto(
                descriptor.TemplateKey,
                descriptor.DisplayName,
                descriptor.Description,
                descriptor.DefaultCron,
                descriptor.DefaultPayloadJson,
                descriptor.OwnerModuleKey,
                moduleEnabled));
        }
        return list;
    }

    public async Task<PagedResult<RecurringTaskDto>> ListAsync(
        RecurringTaskListQuery filters,
        CancellationToken ct)
    {
        var (p, ps) = PaginationHelper.Normalize(filters.Page, filters.PageSize);
        IQueryable<RecurringTask> query = db.RecurringTasks.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(filters.Keyword))
        {
            var trimmed = filters.Keyword.Trim();
            query = query.Where(x => x.Name.Contains(trimmed) || x.TaskKey.Contains(trimmed));
        }

        if (!string.IsNullOrWhiteSpace(filters.TemplateKey))
        {
            var tk = filters.TemplateKey.Trim();
            query = query.Where(x => x.TemplateKey == tk);
        }

        if (filters.IsEnabled.HasValue)
        {
            query = query.Where(x => x.IsEnabled == filters.IsEnabled.Value);
        }

        var ordered = query.OrderByDescending(x => x.IsBuiltIn).ThenBy(x => x.TaskKey);
        var window = await PaginationHelper.WindowAsync(ordered, p, ps, cursor: null, ct);
        var rows = await window.Query.ToListAsync(ct);

        var descriptorMap = handlers.Select(h => h.Descriptor)
            .ToDictionary(d => d.TemplateKey, StringComparer.Ordinal);
        var moduleEnabledMap = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var mod in descriptorMap.Values.Select(d => d.OwnerModuleKey).Distinct(StringComparer.Ordinal))
        {
            moduleEnabledMap[mod] = moduleStates is null || await moduleStates.IsEnabledAsync(mod, ct);
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var items = rows
            .Select(item => ToDto(item, descriptorMap, moduleEnabledMap, nowUtc))
            .ToList();

        return window.Result(items, x => (x.CreatedAtUtc, x.Id));
    }

    public async Task<RecurringTaskDto> CreateAsync(
        CreateRecurringTaskCommand command,
        CancellationToken ct)
    {
        var request = command.Request;
        var actorId = command.ActorId;
        var traceId = command.TraceId;
        var taskKey = ValidateTaskKey(request.TaskKey);
        var descriptor = await RequireAvailableTemplateAsync(request.TemplateKey, ct);
        var cron = ValidateCron(request.CronExpression);
        var timezone = ValidateTimezone(request.Timezone);
        var payloadJson = ValidatePayloadJson(request.PayloadJson);
        var name = ValidateRequiredText(request.Name, "name", "任务名称", 120);
        var description = TrimOptional(request.Description, 500);

        if (await db.RecurringTasks.AnyAsync(x => x.TaskKey == taskKey, ct))
        {
            throw ApiException.Conflict("RECURRING_TASK_KEY_CONFLICT", $"任务标识 '{taskKey}' 已存在");
        }

        var actorName = await ResolveActorNameAsync(actorId, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var entity = new RecurringTask
        {
            Id = Guid.CreateVersion7(),
            TaskKey = taskKey,
            Name = name,
            Description = description,
            TemplateKey = descriptor.TemplateKey,
            CronExpression = cron,
            Timezone = timezone,
            PayloadJson = payloadJson,
            IsEnabled = request.IsEnabled,
            IsBuiltIn = false,
            CreatedById = actorId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        db.RecurringTasks.Add(entity);
        audit.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actorId,
                actorName,
                "jobs.recurring.create",
                "RecurringTask",
                entity.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["taskKey"] = entity.TaskKey,
                    ["templateKey"] = entity.TemplateKey
                }
            )
        );

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw ApiException.Conflict("RECURRING_TASK_KEY_CONFLICT", $"任务标识 '{taskKey}' 已存在");
        }

        SyncHangfire(recurringJobs, entity);
        return await BuildSingleDtoAsync(entity, ct);
    }

    public async Task<RecurringTaskDto> UpdateAsync(
        UpdateRecurringTaskCommand command,
        CancellationToken ct)
    {
        var id = command.TaskId;
        var request = command.Request;
        var actorId = command.ActorId;
        var traceId = command.TraceId;
        var entity = await db.RecurringTasks.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("RECURRING_TASK_NOT_FOUND", "定时任务配置不存在");

        var descriptor = await RequireAvailableTemplateAsync(entity.TemplateKey, ct);
        var cron = ValidateCron(request.CronExpression);
        var timezone = ValidateTimezone(request.Timezone);
        var payloadJson = ValidatePayloadJson(request.PayloadJson);
        var name = ValidateRequiredText(request.Name, "name", "任务名称", 120);
        var description = TrimOptional(request.Description, 500);
        var actorName = await ResolveActorNameAsync(actorId, ct);

        entity.Name = name;
        entity.Description = description;
        entity.CronExpression = cron;
        entity.Timezone = timezone;
        entity.PayloadJson = payloadJson;
        entity.IsEnabled = request.IsEnabled;
        entity.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;

        audit.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actorId,
                actorName,
                "jobs.recurring.update",
                "RecurringTask",
                entity.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["taskKey"] = entity.TaskKey,
                    ["templateKey"] = descriptor.TemplateKey
                }
            )
        );

        await db.SaveChangesAsync(ct);
        SyncHangfire(recurringJobs, entity);
        return await BuildSingleDtoAsync(entity, ct);
    }

    public async Task<RecurringTaskDto> ToggleAsync(
        ToggleRecurringTaskCommand command,
        CancellationToken ct)
    {
        var id = command.TaskId;
        var isEnabled = command.IsEnabled;
        var actorId = command.ActorId;
        var traceId = command.TraceId;
        var entity = await db.RecurringTasks.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("RECURRING_TASK_NOT_FOUND", "定时任务配置不存在");

        if (isEnabled)
        {
            await RequireAvailableTemplateAsync(entity.TemplateKey, ct);
        }

        var actorName = await ResolveActorNameAsync(actorId, ct);
        entity.IsEnabled = isEnabled;
        entity.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;

        audit.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actorId,
                actorName,
                "jobs.recurring.toggle",
                "RecurringTask",
                entity.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["taskKey"] = entity.TaskKey,
                    ["templateKey"] = entity.TemplateKey
                }
            )
        );

        await db.SaveChangesAsync(ct);
        SyncHangfire(recurringJobs, entity);
        return await BuildSingleDtoAsync(entity, ct);
    }

    public async Task TriggerAsync(RecurringTaskActionCommand command, CancellationToken ct)
    {
        var id = command.TaskId;
        var actorId = command.ActorId;
        var traceId = command.TraceId;
        var entity = await db.RecurringTasks.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("RECURRING_TASK_NOT_FOUND", "定时任务配置不存在");

        if (!entity.IsEnabled)
        {
            throw ApiException.Conflict("RECURRING_TASK_DISABLED", "定时任务已停用，请先启用后再触发执行");
        }

        await RequireAvailableTemplateAsync(entity.TemplateKey, ct);

        var actorName = await ResolveActorNameAsync(actorId, ct);
        entity.LastTriggeredAtUtc = clock.GetUtcNow().UtcDateTime;
        entity.UpdatedAtUtc = entity.LastTriggeredAtUtc.Value;

        audit.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actorId,
                actorName,
                "jobs.recurring.trigger",
                "RecurringTask",
                entity.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["taskKey"] = entity.TaskKey,
                    ["templateKey"] = entity.TemplateKey
                }
            )
        );

        await db.SaveChangesAsync(ct);
        SyncHangfire(recurringJobs, entity);
        recurringJobs.Trigger(entity.TaskKey);
    }

    public async Task DeleteAsync(RecurringTaskActionCommand command, CancellationToken ct)
    {
        var id = command.TaskId;
        var actorId = command.ActorId;
        var traceId = command.TraceId;
        var entity = await db.RecurringTasks.FirstOrDefaultAsync(x => x.Id == id, ct)
            ?? throw ApiException.NotFound("RECURRING_TASK_NOT_FOUND", "定时任务配置不存在");

        if (entity.IsBuiltIn)
        {
            throw ApiException.Conflict("BUILTIN_TASK_PROTECTED", "系统内置维护任务不允许删除，仅支持调整计划或停用");
        }

        var actorName = await ResolveActorNameAsync(actorId, ct);
        db.RecurringTasks.Remove(entity);
        audit.Stage(
            new global::EnterpriseAdmin.Api.Modules.Audit.Contracts.AuditEventCommand(
                actorId,
                actorName,
                "jobs.recurring.delete",
                "RecurringTask",
                entity.Id.ToString(),
                "Success",
                traceId,
                new Dictionary<string, object?>
                {
                    ["taskKey"] = entity.TaskKey,
                    ["templateKey"] = entity.TemplateKey
                }
            )
        );

        await db.SaveChangesAsync(ct);
        recurringJobs.RemoveIfExists(entity.TaskKey);
    }

    private Task<string> ResolveActorNameAsync(Guid actorId, CancellationToken ct) =>
        userDirectory.GetDisplayNameAsync(actorId, ct);

    internal static void SyncHangfire(IRecurringJobManager manager, RecurringTask task)
    {
        if (!task.IsEnabled)
        {
            manager.RemoveIfExists(task.TaskKey);
            return;
        }

        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(task.Timezone);
        manager.AddOrUpdate<RecurringTaskExecutor>(
            task.TaskKey,
            executor => executor.ExecuteAsync(task.Id, CancellationToken.None),
            task.CronExpression,
            new RecurringJobOptions { TimeZone = timeZone });
    }

    private async Task<RecurringTaskTemplateDescriptor> RequireAvailableTemplateAsync(string? templateKey, CancellationToken ct)
    {
        var key = templateKey?.Trim() ?? string.Empty;
        var handler = handlers.FirstOrDefault(h =>
            string.Equals(h.Descriptor.TemplateKey, key, StringComparison.Ordinal));
        if (handler is null)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", $"未知或未加载的任务模板：{key}",
                new Dictionary<string, string[]> { ["templateKey"] = [$"任务模板 '{key}' 不存在或所属模块未装入"] });
        }

        if (moduleStates is not null && !await moduleStates.IsEnabledAsync(handler.Descriptor.OwnerModuleKey, ct))
        {
            throw ApiException.Conflict("MODULE_DISABLED", $"任务模板所属模块 {handler.Descriptor.OwnerModuleKey} 已停用");
        }

        return handler.Descriptor;
    }

    private async Task<RecurringTaskDto> BuildSingleDtoAsync(RecurringTask entity, CancellationToken ct)
    {
        var descriptorMap = handlers.Select(h => h.Descriptor)
            .ToDictionary(d => d.TemplateKey, StringComparer.Ordinal);
        var moduleEnabledMap = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (descriptorMap.TryGetValue(entity.TemplateKey, out var descriptor))
        {
            moduleEnabledMap[descriptor.OwnerModuleKey] = moduleStates is null
                || await moduleStates.IsEnabledAsync(descriptor.OwnerModuleKey, ct);
        }

        return ToDto(entity, descriptorMap, moduleEnabledMap, clock.GetUtcNow().UtcDateTime);
    }

    private static RecurringTaskDto ToDto(
        RecurringTask entity,
        Dictionary<string, RecurringTaskTemplateDescriptor> descriptors,
        Dictionary<string, bool> moduleStates,
        DateTime nowUtc)
    {
        descriptors.TryGetValue(entity.TemplateKey, out var descriptor);
        var templateAvailable = descriptor is not null
            && (!moduleStates.TryGetValue(descriptor.OwnerModuleKey, out var enabled) || enabled);
        DateTime? nextUtc = entity.IsEnabled && templateAvailable
            ? CronHelper.TryGetNextOccurrenceUtc(entity.CronExpression, entity.Timezone, nowUtc)
            : null;

        return new RecurringTaskDto(
            entity.Id,
            entity.TaskKey,
            entity.Name,
            entity.Description,
            entity.TemplateKey,
            descriptor?.DisplayName ?? entity.TemplateKey,
            descriptor?.OwnerModuleKey ?? "unknown",
            templateAvailable,
            entity.CronExpression,
            entity.Timezone,
            entity.PayloadJson,
            entity.IsEnabled,
            entity.IsBuiltIn,
            entity.LastTriggeredAtUtc,
            nextUtc,
            entity.CreatedAtUtc,
            entity.UpdatedAtUtc);
    }

    private static string ValidateTaskKey(string? raw)
    {
        var value = raw?.Trim() ?? string.Empty;
        if (!TaskKeyRegex.IsMatch(value))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "任务标识仅支持小写字母、数字、点、下划线和中划线（2-63 位）",
                new Dictionary<string, string[]> { ["taskKey"] = ["任务标识仅支持小写字母、数字、点、下划线和中划线（2-63 位）"] });
        }
        return value;
    }

    private static string ValidateCron(string? raw)
    {
        var value = Regex.Replace(raw?.Trim() ?? string.Empty, @"\s+", " ");
        if (!CronHelper.TryValidate(value, out var error))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", error!,
                new Dictionary<string, string[]> { ["cronExpression"] = [error!] });
        }
        return value;
    }

    private static string ValidateTimezone(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || !SystemSettingValidator.TryNormalizeIanaTimezone(raw, out var normalized))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "无效的 IANA 时区标识",
                new Dictionary<string, string[]> { ["timezone"] = ["无效的 IANA 时区标识"] });
        }
        return normalized;
    }

    private static string? ValidatePayloadJson(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "参数 JSON 必须为 JSON 对象（例如 {}）",
                    new Dictionary<string, string[]> { ["payloadJson"] = ["参数 JSON 必须为 JSON 对象"] });
            }
            return trimmed;
        }
        catch (JsonException)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "参数不是有效的 JSON 格式",
                new Dictionary<string, string[]> { ["payloadJson"] = ["参数不是有效的 JSON 格式"] });
        }
    }

    private static string ValidateRequiredText(string? raw, string field, string label, int maxLength)
    {
        var value = raw?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(value) || value.Length > maxLength)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", $"{label}不能为空且长度不能超过 {maxLength} 个字符",
                new Dictionary<string, string[]> { [field] = [$"{label}不能为空且长度不能超过 {maxLength} 个字符"] });
        }
        return value;
    }

    private static string? TrimOptional(string? raw, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        if (trimmed.Length > maxLength)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", $"备注说明不能超过 {maxLength} 个字符",
                new Dictionary<string, string[]> { ["description"] = [$"备注说明不能超过 {maxLength} 个字符"] });
        }
        return trimmed;
    }
}
