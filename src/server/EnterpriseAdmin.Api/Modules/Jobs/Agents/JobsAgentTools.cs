using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.Jobs.Agents;

public sealed class JobsAgentTools(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    RecurringTaskService? recurringTaskService = null)
{
    private const string MonitoringReadPermission = "monitoring.read";

    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<string> ListRecentJobsAsync(
        IAgentUserContext user,
        string? status,
        string? jobType,
        int limit,
        CancellationToken ct)
    {
        var hasOpsRead = await HasLivePermissionAsync(user.UserId, MonitoringReadPermission, ct);
        var clampedLimit = Math.Clamp(limit, 1, 20);

        var query = db.Jobs.AsNoTracking().AsQueryable();
        if (!hasOpsRead)
        {
            query = query.Where(j => j.OwnerId == user.UserId);
        }

        if (!string.IsNullOrWhiteSpace(status)
            && Enum.TryParse<BackgroundJobStatus>(status.Trim(), ignoreCase: true, out var parsedStatus))
        {
            query = query.Where(j => j.Status == parsedStatus);
        }

        if (!string.IsNullOrWhiteSpace(jobType))
        {
            var jt = jobType.Trim();
            query = query.Where(j => j.JobType == jt);
        }

        var rows = await query
            .OrderByDescending(j => j.CreatedAtUtc)
            .ThenByDescending(j => j.Id)
            .Take(clampedLimit)
            .Select(j => new
            {
                j.Id,
                j.JobType,
                Status = j.Status.ToString(),
                j.Progress,
                j.RetryGeneration,
                j.CorrelationId,
                j.ErrorMessage,
                j.CreatedAtUtc,
                j.UpdatedAtUtc
            })
            .ToListAsync(ct);

        var sanitized = rows.Select(r => new
        {
            r.Id,
            r.JobType,
            r.Status,
            r.Progress,
            r.RetryGeneration,
            r.CorrelationId,
            ErrorSummary = SafeErrorSummary.SanitizeNullable(r.ErrorMessage, SafeErrorSummary.GenericJobExecutionFailure),
            r.CreatedAtUtc,
            r.UpdatedAtUtc
        });

        return JsonSerializer.Serialize(new
        {
            Scope = hasOpsRead ? "system_summary" : "self_only",
            Count = rows.Count,
            Items = sanitized
        }, CompactJson);
    }

    public async Task<string> ListRecurringTasksAsync(IAgentUserContext user, CancellationToken ct)
    {
        var canRead = await HasLivePermissionAsync(user.UserId, MonitoringReadPermission, ct)
            || await HasLivePermissionAsync(user.UserId, JobsModule.RecurringManage, ct);
        if (!canRead)
        {
            return $"Access denied: missing required permission '{MonitoringReadPermission} or {JobsModule.RecurringManage}'.";
        }

        var tasks = await db.RecurringTasks.AsNoTracking()
            .OrderBy(t => t.TaskKey)
            .Take(50)
            .Select(t => new
            {
                t.Id,
                t.TaskKey,
                t.Name,
                t.TemplateKey,
                t.CronExpression,
                t.Timezone,
                t.IsEnabled,
                t.LastTriggeredAtUtc,
                t.UpdatedAtUtc
            })
            .ToListAsync(ct);

        return JsonSerializer.Serialize(new
        {
            Count = tasks.Count,
            Items = tasks
        }, CompactJson);
    }

    public async Task<string> TriggerRecurringTaskAsync(
        IAgentUserContext user,
        string taskId,
        CancellationToken ct)
    {
        if (!await HasLivePermissionAsync(user.UserId, JobsModule.RecurringManage, ct))
        {
            return $"Access denied: missing required permission '{JobsModule.RecurringManage}'.";
        }

        if (recurringTaskService is null)
        {
            return "Tool unavailable: recurring task service is not registered.";
        }

        if (!Guid.TryParse(taskId?.Trim(), out var parsedId))
        {
            return "Invalid argument: taskId must be a valid GUID.";
        }

        try
        {
            await recurringTaskService.TriggerAsync(
                new RecurringTaskActionCommand(parsedId, user.UserId, user.TraceId), ct);
            return JsonSerializer.Serialize(new { triggered = true, taskId = parsedId }, CompactJson);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }

    private async Task<bool> HasLivePermissionAsync(Guid userId, string permissionCode, CancellationToken ct)
    {
        var userContext = await authScope.GetCurrentUserContextAsync(userId, ct);
        return userContext.PermissionCodes.Contains(permissionCode, StringComparer.Ordinal);
    }
}

public sealed class JobsAgentToolProvider(JobsAgentTools tools) : IAgentToolCatalogProvider
{
    private const string MonitoringReadPermission = "monitoring.read";

    internal static readonly IReadOnlyList<ModuleAgentToolSpec> DeclaredSpecs =
    [
        new("list_recent_jobs", "jobs", null, false, "查询近期后台任务状态与脱敏失败摘要（具备 monitoring.read 查看系统汇总，否则仅查本人任务）。"),
        new("list_recurring_tasks", "jobs", JobsModule.RecurringManage, false, "查询定时任务配置、Cron 表达式、启用状态与最近触发时间。"),
        new("trigger_recurring_task", "jobs", JobsModule.RecurringManage, true, "手动立即触发一条已启用的定时任务（写操作，受 HITL 人工审批与审计保护）。")
    ];

    private static readonly IReadOnlyList<AgentToolCatalogItem> CatalogItems = DeclaredSpecs
        .Select(s => new AgentToolCatalogItem(s.Name, s.Description ?? s.Name, s.RequiredPermission, s.IsWriteOperation, s.Category, JobsModule.ModuleKey))
        .ToList();

    public string OwnerModuleKey => JobsModule.ModuleKey;

    public IReadOnlyList<AgentToolCatalogItem> DescribeTools() => CatalogItems;

    public IReadOnlyList<AgentToolDescriptor> CreateTools(
        IAgentUserContext userContext,
        IReadOnlySet<string>? allowedToolNames,
        bool requireApprovalForWriteTools)
    {
        bool IsAllowed(string name) => allowedToolNames is null || allowedToolNames.Contains(name);
        var list = new List<AgentToolDescriptor>();

        if (IsAllowed("list_recent_jobs"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Optional job status: Pending, Running, Succeeded, or Failed.")] string? status = null,
                        [Description("Optional job type filter.")] string? jobType = null,
                        [Description("Max jobs to return (1 to 20, default 10).")] int limit = 10,
                        CancellationToken ct = default) =>
                        tools.ListRecentJobsAsync(userContext, status, jobType, limit <= 0 ? 10 : limit, ct),
                    name: "list_recent_jobs",
                    description: "Lists recent background jobs with sanitized error summaries (system summary if monitoring.read, otherwise caller's own jobs)."),
                new AgentToolMetadata("list_recent_jobs", DeclaredSpecs[0].Description!, null, false, "jobs")));
        }

        if ((userContext.HasPermission(MonitoringReadPermission) || userContext.HasPermission(JobsModule.RecurringManage))
            && IsAllowed("list_recurring_tasks"))
        {
            list.Add(new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (CancellationToken ct) => tools.ListRecurringTasksAsync(userContext, ct),
                    name: "list_recurring_tasks",
                    description: "Lists configured recurring tasks, cron schedules, enabled flags, and last trigger timestamps."),
                new AgentToolMetadata("list_recurring_tasks", DeclaredSpecs[1].Description!, JobsModule.RecurringManage, false, "jobs")));
        }

        if (userContext.HasPermission(JobsModule.RecurringManage) && IsAllowed("trigger_recurring_task"))
        {
            var triggerTaskFn = AIFunctionFactory.Create(
                (
                    [Description("The GUID of the enabled recurring task to trigger immediately.")] string taskId,
                    CancellationToken ct) =>
                    tools.TriggerRecurringTaskAsync(userContext, taskId, ct),
                name: "trigger_recurring_task",
                description: "Immediately triggers an enabled recurring task. Requires jobs.recurring.manage permission.");

            list.Add(new AgentToolDescriptor(
                EnterpriseAgentFactory.WrapWriteTool(triggerTaskFn, requireApprovalForWriteTools),
                new AgentToolMetadata("trigger_recurring_task", DeclaredSpecs[2].Description!, JobsModule.RecurringManage, requireApprovalForWriteTools, "jobs")));
        }

        return list;
    }
}
