using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Agents.Workflows;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Specialized.Magentic;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;
using Npgsql;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

/// <summary>
/// Manages configurable multi-agent orchestration workflows (Sequential, Concurrent, Handoff, GroupChat),
/// PostgreSQL-persisted checkpoints, human-in-the-loop pause/resume approvals, and Mermaid graph previews.
/// </summary>
public sealed partial class AgentWorkflowService(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    AgentProviderService providerService,
    AgentUsageService usageService,
    AgentDefinitionService definitionService,
    AgentBackgroundRunManager backgroundRunManager,
    IServiceScopeFactory scopeFactory,
    IOptionsMonitor<AgentProviderOptions> optionsMonitor,
    TimeProvider clock,
    IModuleStateProvider? moduleStates = null,
    IModuleAgentPolicyProvider? moduleAgentPolicies = null,
    IInbox? notifications = null)
{
    public const string BuiltInWarRoomSlug = "ops-incident-war-room";
    public const string BuiltInTriageHandoffSlug = "cross-domain-triage-handoff";
    public const string BuiltInMagenticSlug = "ops-magentic-autonomous-investigation";
    public const string BuiltInWriterCriticSlug = "ops-postmortem-writer-critic";

    private static readonly JsonSerializerOptions StorageJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{1,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugPattern();

    [GeneratedRegex("^[a-zA-Z0-9][a-zA-Z0-9_-]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex NodeIdPattern();

    // ──────────────────────────────────────────────────────────────
    // Built-In Seeding & Workflow Definition CRUD
    // ──────────────────────────────────────────────────────────────

    public async Task EnsureBuiltInSeededAsync(CancellationToken ct)
    {
        await definitionService.EnsureBuiltInDefinitionsSeededAsync(ct);

        var existingSlugs = await db.AgentWorkflows.AsNoTracking()
            .Select(w => w.Slug)
            .ToListAsync(ct);
        var existingSet = new HashSet<string>(existingSlugs, StringComparer.OrdinalIgnoreCase);

        var utcNow = clock.GetUtcNow().UtcDateTime;
        var added = false;

        foreach (var seed in BuildBuiltInSeeds(utcNow))
        {
            if (existingSet.Add(seed.Slug))
            {
                db.AgentWorkflows.Add(seed);
                added = true;
            }
        }

        if (added)
        {
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    public async Task<IReadOnlyList<AgentWorkflowSummaryDto>> ListWorkflowsAsync(
        Guid userId,
        bool includeDisabled,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        await EnsureBuiltInSeededAsync(ct);

        var canManage = actor.PermissionCodes.Contains(AgentsModule.Manage);
        var query = db.AgentWorkflows.AsNoTracking();
        if (!includeDisabled || !canManage)
        {
            query = query.Where(w => w.IsEnabled);
        }

        var rows = await query
            .OrderBy(w => w.SortOrder)
            .ThenBy(w => w.DisplayName)
            .ToListAsync(ct);

        var runCounts = await db.AgentWorkflowRuns.AsNoTracking()
            .GroupBy(r => r.WorkflowId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var result = new List<AgentWorkflowSummaryDto>();
        foreach (var row in rows)
        {
            if (!canManage
                && !string.IsNullOrWhiteSpace(row.RequiredPermission)
                && !actor.PermissionCodes.Contains(row.RequiredPermission))
            {
                continue;
            }

            var graph = ParseGraph(row.DefinitionJson);
            result.Add(new AgentWorkflowSummaryDto(
                Id: row.Id,
                Slug: row.Slug,
                DisplayName: row.DisplayName,
                Description: row.Description,
                Pattern: row.Pattern,
                NodeCount: graph.Nodes.Count,
                HasApprovalGate: graph.Nodes.Any(n => n.RequireApprovalBefore)
                    || (string.Equals(row.Pattern, MultiAgentWorkflowPatterns.Magentic, StringComparison.Ordinal) && graph.RequirePlanSignoff),
                RequiredPermission: row.RequiredPermission,
                IsBuiltIn: row.IsBuiltIn,
                IsEnabled: row.IsEnabled,
                SortOrder: row.SortOrder,
                RunCount: runCounts.GetValueOrDefault(row.Id),
                CreatedAtUtc: row.CreatedAtUtc,
                UpdatedAtUtc: row.UpdatedAtUtc,
                RowVersion: row.RowVersion.ToString("D"),
                PublishAsAgent: row.PublishAsAgent));
        }

        return result;
    }

    public async Task<AgentWorkflowDetailDto> GetWorkflowAsync(Guid userId, Guid id, CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        await EnsureBuiltInSeededAsync(ct);

        var row = await db.AgentWorkflows.AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_WORKFLOW_NOT_FOUND", "多智能体工作流不存在");

        var canManage = actor.PermissionCodes.Contains(AgentsModule.Manage);
        if (!canManage && (!row.IsEnabled || (!string.IsNullOrWhiteSpace(row.RequiredPermission) && !actor.PermissionCodes.Contains(row.RequiredPermission))))
        {
            throw ApiException.NotFound("AGENT_WORKFLOW_NOT_FOUND", "多智能体工作流不存在或无权访问");
        }

        return MapDetail(row);
    }

    public async Task<AgentWorkflowDetailDto> CreateWorkflowAsync(
        Guid userId,
        CreateAgentWorkflowRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureBuiltInSeededAsync(ct);

        var slug = request.Slug.Trim().ToLowerInvariant();
        if (!SlugPattern().IsMatch(slug))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "工作流 Slug 须为 2-64 位小写字母、数字、- 或 _");
        }

        var displayName = request.DisplayName.Trim();
        var description = request.Description.Trim();
        var pattern = ValidatePattern(request.Pattern);
        var graph = await ValidateAndNormalizeGraphAsync(pattern, request.Graph, ct);

        if (await db.AgentWorkflows.AsNoTracking().AnyAsync(w => w.Slug == slug, ct))
        {
            throw ApiException.Conflict("AGENT_WORKFLOW_SLUG_EXISTS", $"已存在相同 Slug '{slug}' 的工作流");
        }

        if (await db.AgentWorkflows.AsNoTracking().AnyAsync(w => w.DisplayName == displayName, ct))
        {
            throw ApiException.Conflict("AGENT_WORKFLOW_NAME_EXISTS", $"已存在同名工作流 '{displayName}'");
        }

        var utcNow = clock.GetUtcNow().UtcDateTime;
        var entity = new AgentWorkflowDefinitionRecord
        {
            Id = Guid.CreateVersion7(),
            Slug = slug,
            DisplayName = displayName,
            Description = description,
            Pattern = pattern,
            DefinitionJson = JsonSerializer.Serialize(graph, StorageJsonOptions),
            RequiredPermission = string.IsNullOrWhiteSpace(request.RequiredPermission) ? null : request.RequiredPermission.Trim(),
            PublishAsAgent = request.PublishAsAgent,
            IsBuiltIn = false,
            IsEnabled = request.IsEnabled,
            SortOrder = request.SortOrder,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            RowVersion = Guid.NewGuid()
        };

        db.AgentWorkflows.Add(entity);

        await db.SaveChangesAsync(ct);
        return MapDetail(entity);
    }

    public async Task<AgentWorkflowDetailDto> UpdateWorkflowAsync(
        Guid userId,
        Guid id,
        UpdateAgentWorkflowRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureBuiltInSeededAsync(ct);

        var entity = await db.AgentWorkflows.FirstOrDefaultAsync(w => w.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_WORKFLOW_NOT_FOUND", "多智能体工作流不存在");

        entity.CheckVersion(request.RowVersion);

        var displayName = request.DisplayName.Trim();
        var description = request.Description.Trim();
        var pattern = ValidatePattern(request.Pattern);
        var graph = await ValidateAndNormalizeGraphAsync(pattern, request.Graph, ct);

        if (await db.AgentWorkflows.AsNoTracking().AnyAsync(w => w.Id != id && w.DisplayName == displayName, ct))
        {
            throw ApiException.Conflict("AGENT_WORKFLOW_NAME_EXISTS", $"已存在同名工作流 '{displayName}'");
        }

        entity.DisplayName = displayName;
        entity.Description = description;
        entity.Pattern = pattern;
        entity.DefinitionJson = JsonSerializer.Serialize(graph, StorageJsonOptions);
        entity.RequiredPermission = string.IsNullOrWhiteSpace(request.RequiredPermission) ? null : request.RequiredPermission.Trim();
        entity.PublishAsAgent = request.PublishAsAgent;
        entity.IsEnabled = request.IsEnabled;
        entity.SortOrder = request.SortOrder;
        entity.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;

        await db.SaveChangesAsync(ct);
        return MapDetail(entity);
    }

    public async Task<AgentWorkflowDetailDto> CloneWorkflowAsync(
        Guid userId,
        Guid sourceId,
        CloneAgentWorkflowRequest? request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureBuiltInSeededAsync(ct);

        var source = await db.AgentWorkflows.AsNoTracking().FirstOrDefaultAsync(w => w.Id == sourceId, ct)
            ?? throw ApiException.NotFound("AGENT_WORKFLOW_NOT_FOUND", "源工作流不存在");

        var baseSlug = string.IsNullOrWhiteSpace(request?.Slug) ? $"{source.Slug}-copy" : request.Slug.Trim().ToLowerInvariant();
        var slug = baseSlug;
        var suffix = 2;
        while (await db.AgentWorkflows.AsNoTracking().AnyAsync(w => w.Slug == slug, ct))
        {
            slug = $"{baseSlug}-{suffix++}";
        }

        var baseName = string.IsNullOrWhiteSpace(request?.DisplayName) ? $"{source.DisplayName}（副本）" : request.DisplayName.Trim();
        var displayName = baseName;
        suffix = 2;
        while (await db.AgentWorkflows.AsNoTracking().AnyAsync(w => w.DisplayName == displayName, ct))
        {
            displayName = $"{baseName} {suffix++}";
        }

        var utcNow = clock.GetUtcNow().UtcDateTime;
        var clone = new AgentWorkflowDefinitionRecord
        {
            Id = Guid.CreateVersion7(),
            Slug = slug,
            DisplayName = displayName,
            Description = source.Description,
            Pattern = source.Pattern,
            DefinitionJson = source.DefinitionJson,
            RequiredPermission = source.RequiredPermission,
            PublishAsAgent = false,
            IsBuiltIn = false,
            IsEnabled = true,
            SortOrder = source.SortOrder + 1,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            RowVersion = Guid.NewGuid()
        };

        db.AgentWorkflows.Add(clone);

        await db.SaveChangesAsync(ct);
        return MapDetail(clone);
    }

    public async Task DeleteWorkflowAsync(Guid userId, Guid id, string traceId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        var entity = await db.AgentWorkflows.FirstOrDefaultAsync(w => w.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_WORKFLOW_NOT_FOUND", "多智能体工作流不存在");

        if (entity.IsBuiltIn)
        {
            throw ApiException.BadRequest("AGENT_WORKFLOW_BUILTIN_PROTECTED", "内置工作流模板不可删除，可停用或克隆为自定义工作流");
        }

        db.AgentWorkflows.Remove(entity);

        await db.SaveChangesAsync(ct);
    }

    // ──────────────────────────────────────────────────────────────
    // Workflow Execution, Checkpoint Pause/Resume & HITL Approval
    // ──────────────────────────────────────────────────────────────

    public async Task<IReadOnlyList<AgentWorkflowRunSummaryDto>> ListRunsAsync(
        Guid userId,
        Guid? workflowId,
        int limit,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        var canManage = actor.PermissionCodes.Contains(AgentsModule.Manage);

        var query = db.AgentWorkflowRuns.AsNoTracking();
        if (!canManage)
        {
            query = query.Where(r => r.UserId == userId);
        }

        if (workflowId.HasValue)
        {
            query = query.Where(r => r.WorkflowId == workflowId.Value);
        }

        var rows = await query
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(Math.Clamp(limit, 1, 100))
            .ToListAsync(ct);

        return rows.Select(MapRunSummary).ToList();
    }

    public async Task<AgentWorkflowRunDetailDto> GetRunDetailAsync(Guid userId, Guid runId, CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        var run = await db.AgentWorkflowRuns.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == runId, ct)
            ?? throw ApiException.NotFound("AGENT_WORKFLOW_RUN_NOT_FOUND", "工作流运行实例不存在");

        if (run.UserId != userId && !actor.PermissionCodes.Contains(AgentsModule.Manage))
        {
            throw ApiException.NotFound("AGENT_WORKFLOW_RUN_NOT_FOUND", "工作流运行实例不存在或无权访问");
        }

        var workflow = await db.AgentWorkflows.AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == run.WorkflowId, ct);
        var graph = workflow is not null ? ParseGraph(workflow.DefinitionJson) : new AgentWorkflowGraphDto([], []);

        var checkpoints = await db.AgentWorkflowCheckpoints.AsNoTracking()
            .Where(c => c.WorkflowRunId == runId)
            .OrderBy(c => c.StepIndex)
            .ThenBy(c => c.CreatedAtUtc)
            .Select(c => new AgentWorkflowCheckpointDto(c.Id, c.CheckpointId, c.ParentCheckpointId, c.StepIndex, c.ExecutorId, c.CreatedAtUtc))
            .ToListAsync(ct);

        return MapRunDetail(run, graph, checkpoints);
    }

    public async Task<AgentWorkflowRunDetailDto> StartRunAsync(
        Guid userId,
        Guid workflowId,
        StartAgentWorkflowRunRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        await EnsureBuiltInSeededAsync(ct);

        if (!optionsMonitor.CurrentValue.Enabled)
        {
            throw ApiException.BadRequest("AGENT_FEATURE_DISABLED", "智能助手功能未启用");
        }

        var workflowDef = await db.AgentWorkflows.AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == workflowId, ct)
            ?? throw ApiException.NotFound("AGENT_WORKFLOW_NOT_FOUND", "多智能体工作流不存在");

        if (!workflowDef.IsEnabled)
        {
            throw ApiException.BadRequest("AGENT_WORKFLOW_DISABLED", "该工作流已停用");
        }

        if (!string.IsNullOrWhiteSpace(workflowDef.RequiredPermission)
            && !actor.PermissionCodes.Contains(workflowDef.RequiredPermission))
        {
            throw ApiException.Forbidden("FORBIDDEN", "当前账号无权运行此工作流");
        }

        await usageService.EnsureWithinBudgetAsync(userId, ct);

        var binding = await providerService.ResolveBindingForNewSessionAsync(request.ProviderId, request.Model, ct);
        var graph = ParseGraph(workflowDef.DefinitionJson);
        if (graph.Nodes.Count == 0)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "工作流至少需要配置一个智能体节点");
        }

        var utcNow = clock.GetUtcNow().UtcDateTime;
        var initialStages = graph.Nodes.Select(n => new AgentWorkflowStageStateDto(
            NodeId: n.NodeId,
            AgentSlug: n.AgentSlug,
            DisplayName: n.DisplayName,
            Status: "Pending",
            DurationMs: null,
            OutputPreview: null,
            FullOutput: null,
            StartedAtUtc: null,
            CompletedAtUtc: null)).ToList();

        var runRecord = new AgentWorkflowRunRecord
        {
            Id = Guid.CreateVersion7(),
            WorkflowId = workflowDef.Id,
            WorkflowSlug = workflowDef.Slug,
            WorkflowNameSnapshot = workflowDef.DisplayName,
            PatternSnapshot = workflowDef.Pattern,
            UserId = userId,
            UserDisplayName = actor.DisplayName,
            Prompt = request.Prompt.Trim(),
            Status = AgentBackgroundRunStatuses.Queued,
            ProviderId = binding.ProviderId,
            ProviderNameSnapshot = binding.ProviderNameSnapshot,
            ModelSnapshot = binding.ModelSnapshot,
            MermaidGraph = BuildFallbackMermaid(workflowDef.Pattern, graph),
            StagesJson = JsonSerializer.Serialize(initialStages, StorageJsonOptions),
            TraceId = traceId,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            RowVersion = Guid.NewGuid()
        };

        db.AgentWorkflowRuns.Add(runRecord);
        await db.SaveChangesAsync(ct);

        var bgRun = await backgroundRunManager.CreateAndLaunchExternalRunAsync(
            runKind: AgentBackgroundRunKinds.WorkflowRun,
            sessionId: null,
            workflowRunId: runRecord.Id,
            userId: userId,
            userDisplayName: actor.DisplayName,
            agentName: workflowDef.Slug,
            traceId: traceId,
            runner: (emitter, runCt) => ExecuteWorkflowRunAsync(
                runRecord.Id,
                userId,
                traceId,
                resumeCheckpointId: null,
                approvalDecision: null,
                emitter,
                runCt),
            ct: ct);

        runRecord.BackgroundRunId = bgRun.Id;
        await db.SaveChangesAsync(ct);

        return MapRunDetail(runRecord, graph, []);
    }

    public async Task<AgentWorkflowRunDetailDto> SubmitApprovalAsync(
        Guid userId,
        Guid workflowRunId,
        SubmitWorkflowApprovalRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        var runRecord = await db.AgentWorkflowRuns.FirstOrDefaultAsync(r => r.Id == workflowRunId, ct)
            ?? throw ApiException.NotFound("AGENT_WORKFLOW_RUN_NOT_FOUND", "工作流运行实例不存在");

        if (runRecord.UserId != userId && !actor.PermissionCodes.Contains(AgentsModule.Manage))
        {
            throw ApiException.NotFound("AGENT_WORKFLOW_RUN_NOT_FOUND", "工作流运行实例不存在或无权审批");
        }

        if (!string.IsNullOrWhiteSpace(request.RowVersion))
        {
            runRecord.CheckVersion(request.RowVersion);
        }

        if (!string.Equals(runRecord.Status, AgentBackgroundRunStatuses.WaitingApproval, StringComparison.Ordinal))
        {
            throw ApiException.Conflict("AGENT_WORKFLOW_NOT_WAITING_APPROVAL", "当前工作流未处于等待人工审批状态");
        }

        var pending = ParsePendingApproval(runRecord.PendingApprovalJson);
        if (pending is null || !string.Equals(pending.RequestId, request.RequestId.Trim(), StringComparison.Ordinal))
        {
            throw ApiException.NotFound("AGENT_APPROVAL_NOT_FOUND", "待审批请求不存在或已被处理，请刷新页面");
        }

        var checkpointId = pending.CheckpointId;
        if (string.IsNullOrWhiteSpace(checkpointId))
        {
            checkpointId = runRecord.LatestCheckpointId ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(checkpointId))
        {
            throw ApiException.Conflict("AGENT_CHECKPOINT_NOT_FOUND", "未找到可恢复的 Checkpoint 快照");
        }

        await usageService.EnsureWithinBudgetAsync(userId, ct);

        runRecord.Status = AgentBackgroundRunStatuses.Running;
        runRecord.PendingApprovalJson = null;
        runRecord.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;

        await db.SaveChangesAsync(ct);

        var decision = new PendingApprovalDecision(pending.RequestId, request.Approved, request.Reason);
        var bgRun = await backgroundRunManager.CreateAndLaunchExternalRunAsync(
            runKind: AgentBackgroundRunKinds.WorkflowRun,
            sessionId: null,
            workflowRunId: runRecord.Id,
            userId: runRecord.UserId,
            userDisplayName: runRecord.UserDisplayName,
            agentName: runRecord.WorkflowSlug,
            traceId: traceId,
            runner: (emitter, runCt) => ExecuteWorkflowRunAsync(
                runRecord.Id,
                runRecord.UserId,
                traceId,
                resumeCheckpointId: checkpointId,
                approvalDecision: decision,
                emitter,
                runCt),
            ct: ct);

        runRecord.BackgroundRunId = bgRun.Id;
        await db.SaveChangesAsync(ct);

        return await GetRunDetailAsync(userId, workflowRunId, ct);
    }

    public async Task<AgentWorkflowRunDetailDto> ResumeFromCheckpointAsync(
        Guid userId,
        Guid workflowRunId,
        string checkpointId,
        ResumeWorkflowCheckpointRequest? request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        var runRecord = await db.AgentWorkflowRuns.FirstOrDefaultAsync(r => r.Id == workflowRunId, ct)
            ?? throw ApiException.NotFound("AGENT_WORKFLOW_RUN_NOT_FOUND", "工作流运行实例不存在");

        if (runRecord.UserId != userId && !actor.PermissionCodes.Contains(AgentsModule.Manage))
        {
            throw ApiException.NotFound("AGENT_WORKFLOW_RUN_NOT_FOUND", "工作流运行实例不存在或无权操作");
        }

        if (!string.IsNullOrWhiteSpace(request?.RowVersion))
        {
            runRecord.CheckVersion(request.RowVersion);
        }

        if (string.Equals(runRecord.Status, AgentBackgroundRunStatuses.Running, StringComparison.Ordinal)
            || string.Equals(runRecord.Status, AgentBackgroundRunStatuses.Queued, StringComparison.Ordinal))
        {
            throw ApiException.Conflict("AGENT_RUN_ALREADY_ACTIVE", "该工作流当前正在运行中，请等待完成或先取消");
        }

        var exists = await db.AgentWorkflowCheckpoints.AsNoTracking()
            .AnyAsync(c => c.WorkflowRunId == workflowRunId && c.CheckpointId == checkpointId, ct);
        if (!exists)
        {
            throw ApiException.NotFound("AGENT_CHECKPOINT_NOT_FOUND", "指定的 Checkpoint 快照不存在");
        }

        await usageService.EnsureWithinBudgetAsync(userId, ct);

        runRecord.Status = AgentBackgroundRunStatuses.Running;
        runRecord.PendingApprovalJson = null;
        runRecord.ErrorCode = null;
        runRecord.ErrorMessage = null;
        runRecord.CompletedAtUtc = null;
        runRecord.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;

        await db.SaveChangesAsync(ct);

        var bgRun = await backgroundRunManager.CreateAndLaunchExternalRunAsync(
            runKind: AgentBackgroundRunKinds.WorkflowRun,
            sessionId: null,
            workflowRunId: runRecord.Id,
            userId: runRecord.UserId,
            userDisplayName: runRecord.UserDisplayName,
            agentName: runRecord.WorkflowSlug,
            traceId: traceId,
            runner: (emitter, runCt) => ExecuteWorkflowRunAsync(
                runRecord.Id,
                runRecord.UserId,
                traceId,
                resumeCheckpointId: checkpointId,
                approvalDecision: null,
                emitter,
                runCt),
            ct: ct);

        runRecord.BackgroundRunId = bgRun.Id;
        await db.SaveChangesAsync(ct);

        return await GetRunDetailAsync(userId, workflowRunId, ct);
    }

    // ──────────────────────────────────────────────────────────────
    // Core Detached Execution + Checkpoint Rehydration Loop
    // ──────────────────────────────────────────────────────────────

    private async Task<string> ExecuteWorkflowRunAsync(
        Guid workflowRunId,
        Guid userId,
        string traceId,
        string? resumeCheckpointId,
        PendingApprovalDecision? approvalDecision,
        AgentBackgroundRunManager.AgentBackgroundRunEmitter emitter,
        CancellationToken ct)
    {
        var totalSw = Stopwatch.StartNew();

        using var scope = scopeFactory.CreateScope();
        var scopedDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var scopedAuth = scope.ServiceProvider.GetRequiredService<IAuthorizationScopeService>();
        var scopedProviders = scope.ServiceProvider.GetRequiredService<AgentProviderService>();
        var scopedRuntime = scope.ServiceProvider.GetRequiredService<AgentRuntimeService>();
        var scopedSettings = scope.ServiceProvider.GetRequiredService<ISystemSettingsReader>();
        var scopedGuardrails = scope.ServiceProvider.GetService<AgentGuardrailService>();
        if (scopedGuardrails is not null)
        {
            await scopedGuardrails.EnsureBuiltInRulesSeededAsync(ct);
        }

        var runRecord = await scopedDb.AgentWorkflowRuns
            .FirstOrDefaultAsync(r => r.Id == workflowRunId, ct)
            ?? throw ApiException.NotFound("AGENT_WORKFLOW_RUN_NOT_FOUND", "工作流运行实例不存在");

        var workflowDef = await scopedDb.AgentWorkflows.AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == runRecord.WorkflowId, ct)
            ?? throw ApiException.NotFound("AGENT_WORKFLOW_NOT_FOUND", "关联工作流定义已删除");

        var graph = ParseGraph(workflowDef.DefinitionJson);
        var stages = ParseStages(runRecord.StagesJson, graph).ToDictionary(s => s.NodeId, StringComparer.Ordinal);
        var stageTexts = new Dictionary<string, StringBuilder>(StringComparer.Ordinal);
        foreach (var kv in stages)
        {
            stageTexts[kv.Key] = new StringBuilder(kv.Value.FullOutput ?? string.Empty);
        }

        var stageTimers = new Dictionary<string, Stopwatch>(StringComparer.Ordinal);
        string? latestCheckpointId = runRecord.LatestCheckpointId;

        var liveAuth = await scopedAuth.GetCurrentUserContextAsync(userId, ct);
        var userContext = new EnterpriseAgentUserContext(liveAuth, traceId);

        var providerResolution = await ResolveClientForWorkflowRunAsync(scopedProviders, runRecord, ct);
        var opts = optionsMonitor.CurrentValue;

        var requireApproval = opts.RequireApprovalForWriteTools;
        if (bool.TryParse(await scopedSettings.TryGetValueAsync(AgentsModule.SettingRequireApprovalForWriteTools, ct), out var parsedApproval))
        {
            requireApproval = parsedApproval;
        }

        var outputRedaction = opts.OutputRedactionEnabled;
        if (bool.TryParse(await scopedSettings.TryGetValueAsync(AgentsModule.SettingOutputRedactionEnabled, ct), out var parsedRedaction))
        {
            outputRedaction = parsedRedaction;
        }

        var maxToolRounds = opts.MaxToolRounds;
        if (int.TryParse(await scopedSettings.TryGetValueAsync(AgentsModule.SettingMaxToolRounds, ct), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedRounds))
        {
            maxToolRounds = parsedRounds;
        }

        var moduleStatuses = moduleStates is not null ? await moduleStates.GetAllStatusesAsync(ct) : null;
        var policiesByModule = moduleAgentPolicies is not null ? await moduleAgentPolicies.GetAllPoliciesAsync(ct) : null;

        // Build deterministic AIAgent instances (fixed AgentId == NodeId) for Checkpoint rehydration parity,
        // resolving per-node heterogeneous Provider/Model/ReasoningEffort overrides cleanly.
        var builtNodes = new List<(WorkflowNodeSpec Spec, AIAgent Agent)>(graph.Nodes.Count);
        var agentDefaultsBySlug = await scopedDb.AgentDefinitions.AsNoTracking()
            .ToDictionaryAsync(a => a.Slug, a => (a.DefaultProviderId, a.DefaultModel, a.DefaultReasoningEffort), StringComparer.OrdinalIgnoreCase, ct);

        for (var i = 0; i < graph.Nodes.Count; i++)
        {
            var node = graph.Nodes[i];
            var nodeClientRes = providerResolution;

            // 3-tier heterogeneous model priority: Node Explicit -> Node Agent Default -> Workflow Run / Global Default
            Guid? effectiveNodeProviderId = node.ProviderId;
            string? effectiveNodeModel = node.Model;
            if (!effectiveNodeProviderId.HasValue
                && string.IsNullOrWhiteSpace(effectiveNodeModel)
                && agentDefaultsBySlug.TryGetValue(node.AgentSlug, out var agentDef)
                && (agentDef.DefaultProviderId.HasValue || !string.IsNullOrWhiteSpace(agentDef.DefaultModel)))
            {
                effectiveNodeProviderId = agentDef.DefaultProviderId;
                effectiveNodeModel = agentDef.DefaultModel;
            }

            if (effectiveNodeProviderId.HasValue || !string.IsNullOrWhiteSpace(effectiveNodeModel))
            {
                var nodeBinding = await scopedProviders.ResolveBindingForNewSessionAsync(effectiveNodeProviderId, effectiveNodeModel, ct);
                var nodeFakeSession = new AgentSessionRecord
                {
                    Id = Guid.NewGuid(),
                    ProviderId = nodeBinding.ProviderId,
                    ProviderSource = nodeBinding.ProviderSource,
                    ProviderNameSnapshot = nodeBinding.ProviderNameSnapshot,
                    ModelSnapshot = nodeBinding.ModelSnapshot
                };
                nodeClientRes = await scopedProviders.ResolveClientForPinnedSessionAsync(nodeFakeSession, ct);
            }

            var isMagenticManager = i == 0 && string.Equals(workflowDef.Pattern, MultiAgentWorkflowPatterns.Magentic, StringComparison.Ordinal);
            var isWriterCriticReviewer = i == 1 && string.Equals(workflowDef.Pattern, MultiAgentWorkflowPatterns.WriterCritic, StringComparison.Ordinal);
            var nodeGuardrails = scopedGuardrails is not null
                ? await scopedGuardrails.BuildEvaluatorForAgentAsync(
                    node.AgentSlug,
                    userId,
                    liveAuth.DisplayName,
                    sessionId: null,
                    traceId,
                    ct)
                : null;

            var agent = await scopedRuntime.BuildWorkflowParticipantAgentAsync(
                nodeId: node.NodeId,
                agentSlug: node.AgentSlug,
                instructionOverride: node.InstructionOverride,
                chatClient: nodeClientRes.Resolution.ChatClient!,
                authContext: liveAuth,
                userContext: userContext,
                defaultTemperature: nodeClientRes.Temperature,
                defaultMaxOutputTokens: nodeClientRes.MaxOutputTokens,
                defaultMaxToolRounds: maxToolRounds,
                requireApprovalForWriteTools: requireApproval,
                outputRedactionEnabled: outputRedaction,
                moduleStatuses: moduleStatuses,
                policiesByModule: policiesByModule,
                ct: ct,
                reasoningEffortOverride: AgentRuntimeService.ParseReasoningEffort(node.ReasoningEffort),
                disableTools: isMagenticManager,
                readOnlyToolsOnly: false,
                guardrails: nodeGuardrails,
                responseFormat: isWriterCriticReviewer ? MultiAgentWorkflowFactory.CreateCriticResponseFormat() : null);

            builtNodes.Add((
                new WorkflowNodeSpec(
                    node.NodeId,
                    node.AgentSlug,
                    node.DisplayName,
                    node.InstructionOverride,
                    node.RequireApprovalBefore,
                    node.ApprovalPrompt,
                    node.ProviderId,
                    node.Model,
                    node.ReasoningEffort),
                agent));
        }

        var userLocale = await AgentRuntimeService.ResolveUserLocaleAsync(scopedDb, userId, ct);
        var workflow = MultiAgentWorkflowFactory.BuildWorkflow(
            workflowName: workflowDef.Slug,
            pattern: workflowDef.Pattern,
            nodes: builtNodes,
            edges: graph.Edges.Select(e => new WorkflowEdgeSpec(e.FromNodeId, e.ToNodeId, e.ConditionLabel)).ToList(),
            maxIterations: graph.MaxIterations,
            requirePlanSignoff: graph.RequirePlanSignoff,
            maxStalls: graph.MaxStalls,
            responseLocale: userLocale);

        var mermaid = workflow.ToMermaidString();
        runRecord.MermaidGraph = mermaid;
        runRecord.Status = AgentBackgroundRunStatuses.Running;
        runRecord.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
        await scopedDb.SaveChangesAsync(ct);

        await emitter.PublishAsync("workflow_started", new
        {
            workflowRunId,
            workflowSlug = workflowDef.Slug,
            pattern = workflowDef.Pattern,
            resumedFromCheckpointId = resumeCheckpointId,
            mermaidGraph = mermaid
        }, ct);

        var checkpointStore = new PostgresWorkflowCheckpointStore(
            scopeFactory,
            clock,
            async (cpRecord, token) =>
            {
                latestCheckpointId = cpRecord.CheckpointId;
                await emitter.PublishAsync("checkpoint_saved", new
                {
                    workflowRunId,
                    checkpointId = cpRecord.CheckpointId,
                    parentCheckpointId = cpRecord.ParentCheckpointId,
                    stepIndex = cpRecord.StepIndex,
                    executorId = cpRecord.ExecutorId,
                    createdAtUtc = cpRecord.CreatedAtUtc
                }, token);
            });

        var checkpointManager = CheckpointManager.CreateJson(
            checkpointStore,
            MultiAgentWorkflowFactory.CreateCheckpointJsonOptions());

        var sessionKey = workflowRunId.ToString("D");
        StreamingRun streamingRun;
        if (!string.IsNullOrWhiteSpace(resumeCheckpointId))
        {
            streamingRun = await InProcessExecution.ResumeStreamingAsync(
                workflow,
                new CheckpointInfo(sessionKey, resumeCheckpointId),
                checkpointManager,
                ct);
        }
        else
        {
            streamingRun = await InProcessExecution.RunStreamingAsync(
                workflow,
                new List<ChatMessage> { new(ChatRole.User, runRecord.Prompt) },
                checkpointManager,
                sessionId: sessionKey,
                cancellationToken: ct);
            await streamingRun.TrySendMessageAsync(new TurnToken(emitEvents: true));
        }

        string? currentNodeId = null;
        string? finalOutput = null;
        long totalInputTokens = runRecord.TotalInputTokens ?? 0;
        long totalOutputTokens = runRecord.TotalOutputTokens ?? 0;
        AgentWorkflowPendingApprovalDto? newPendingApproval = null;
        var appliedDecision = false;

        var existingLedgers = ParseLedgers(runRecord.LedgersJson);
        var toolNameByCallId = new Dictionary<string, string>(StringComparer.Ordinal);
        string? taskLedgerMarkdown = existingLedgers?.TaskLedgerMarkdown;
        var planRevisionCount = existingLedgers?.PlanRevisionCount ?? 0;
        var progressEntries = existingLedgers?.ProgressEntries?.ToList() ?? [];
        var criticReviews = existingLedgers?.CriticReviews?.ToList() ?? [];

        string? SerializeCurrentLedgers()
        {
            if (string.IsNullOrWhiteSpace(taskLedgerMarkdown) && progressEntries.Count == 0 && criticReviews.Count == 0)
            {
                return null;
            }

            return JsonSerializer.Serialize(
                new AgentWorkflowLedgersDto(
                    TaskLedgerMarkdown: taskLedgerMarkdown,
                    PlanRevisionCount: planRevisionCount,
                    ProgressEntries: progressEntries,
                    CriticReviews: criticReviews),
                StorageJsonOptions);
        }

        try
        {
            await using (streamingRun)
            {
                await foreach (var evt in streamingRun.WatchStreamAsync(blockOnPendingRequest: false, cancellationToken: ct))
                {
                    switch (evt)
                    {
                        case RequestInfoEvent reqEvt:
                        {
                            // If resuming with an explicit human decision matching this pending request, respond immediately!
                            if (approvalDecision is not null
                                && !appliedDecision
                                && string.Equals(reqEvt.Request.RequestId, approvalDecision.RequestId, StringComparison.Ordinal))
                            {
                                appliedDecision = true;
                                if (reqEvt.Request.TryGetDataAs(out WorkflowStageApprovalRequest? _))
                                {
                                    await streamingRun.SendResponseAsync(
                                        reqEvt.Request.CreateResponse(new WorkflowStageApprovalResponse(
                                            approvalDecision.Approved,
                                            approvalDecision.Reason)));
                                }
                                else if (reqEvt.Request.TryGetDataAs(out MagenticPlanReviewRequest? planReviewReq))
                                {
                                    var reviewResp = approvalDecision.Approved
                                        ? planReviewReq.Approve()
                                        : planReviewReq.Revise(
                                            string.IsNullOrWhiteSpace(approvalDecision.Reason)
                                                ? "请精简计划步骤，优先调用只读诊断与审计工具核实实时证据。"
                                                : approvalDecision.Reason.Trim());
                                    await streamingRun.SendResponseAsync(reqEvt.Request.CreateResponse(reviewResp));
                                }
                                else if (reqEvt.Request.TryGetDataAs(out ToolApprovalRequestContent? toolReq))
                                {
                                    await streamingRun.SendResponseAsync(
                                        reqEvt.Request.CreateResponse(toolReq.CreateResponse(
                                            approvalDecision.Approved,
                                            approvalDecision.Reason)));
                                }

                                await emitter.PublishAsync("approval_resolved", new
                                {
                                    workflowRunId,
                                    requestId = approvalDecision.RequestId,
                                    approved = approvalDecision.Approved,
                                    reason = approvalDecision.Reason
                                }, ct);
                                break;
                            }

                            // Otherwise pause execution cleanly at this HITL gate; WatchStreamAsync(blockOnPendingRequest: false)
                            // will commit the superstep checkpoint and finish the stream so the workflow waits in DB!
                            newPendingApproval = BuildPendingApproval(
                                reqEvt,
                                latestCheckpointId ?? string.Empty,
                                clock.GetUtcNow().UtcDateTime,
                                graph,
                                currentNodeId,
                                stages);
                            if (stages.TryGetValue(newPendingApproval.TargetNodeId, out var waitingStage))
                            {
                                stages[newPendingApproval.TargetNodeId] = waitingStage with { Status = "WaitingApproval" };
                            }

                            break;
                        }

                        case AgentResponseUpdateEvent updateEvt:
                        {
                            var nodeId = ResolveMatchingNodeId(updateEvt.ExecutorId, graph);
                            if (nodeId is not null && !string.Equals(nodeId, currentNodeId, StringComparison.Ordinal))
                            {
                                if (currentNodeId is not null)
                                {
                                    await CompleteStageAsync(currentNodeId, stages, stageTexts, stageTimers, emitter, ct);
                                }

                                currentNodeId = nodeId;
                                var utcNow = clock.GetUtcNow().UtcDateTime;
                                stageTimers[nodeId] = Stopwatch.StartNew();
                                if (stages.TryGetValue(nodeId, out var st))
                                {
                                    stages[nodeId] = st with
                                    {
                                        Status = "Running",
                                        StartedAtUtc = st.StartedAtUtc ?? utcNow
                                    };
                                }

                                await emitter.PublishAsync("workflow_stage_started", new
                                {
                                    workflowRunId,
                                    nodeId,
                                    displayName = stages.TryGetValue(nodeId, out var s) ? s.DisplayName : nodeId,
                                    executorId = updateEvt.ExecutorId
                                }, ct);
                            }

                            if (!string.IsNullOrEmpty(updateEvt.Update.Text))
                            {
                                if (nodeId is not null)
                                {
                                    stageTexts[nodeId].Append(updateEvt.Update.Text);
                                }

                                await emitter.PublishAsync("text_delta", new
                                {
                                    nodeId = nodeId ?? updateEvt.ExecutorId,
                                    executorId = updateEvt.ExecutorId,
                                    delta = updateEvt.Update.Text
                                }, ct);
                            }

                            foreach (var call in updateEvt.Update.Contents.OfType<FunctionCallContent>())
                            {
                                toolNameByCallId[call.CallId] = call.Name;
                                await emitter.PublishAsync("tool_started", new
                                {
                                    callId = call.CallId,
                                    name = call.Name,
                                    nodeId = nodeId ?? updateEvt.ExecutorId,
                                    argumentsPreview = Truncate(JsonSerializer.Serialize(call.Arguments, StorageJsonOptions), 300)
                                }, ct);
                            }

                            foreach (var res in updateEvt.Update.Contents.OfType<FunctionResultContent>())
                            {
                                var resolvedToolName = toolNameByCallId.TryGetValue(res.CallId, out var mappedName)
                                    ? mappedName
                                    : res.CallId;
                                await emitter.PublishAsync("tool_completed", new
                                {
                                    callId = res.CallId,
                                    name = resolvedToolName,
                                    status = res.Exception is null ? "completed" : "failed",
                                    durationMs = (long?)null,
                                    summary = Truncate(res.Result?.ToString() ?? res.Exception?.Message ?? string.Empty, 300)
                                }, ct);
                            }

                            foreach (var usage in updateEvt.Update.Contents.OfType<UsageContent>())
                            {
                                totalInputTokens += usage.Details.InputTokenCount ?? 0L;
                                totalOutputTokens += usage.Details.OutputTokenCount ?? 0L;
                            }

                            break;
                        }

                        case MagenticPlanCreatedEvent planCreated:
                        {
                            taskLedgerMarkdown = planCreated.FullTaskLedger.Text;
                            await emitter.PublishAsync("workflow_ledger_updated", new
                            {
                                workflowRunId,
                                kind = "magentic_plan_created",
                                taskLedgerMarkdown,
                                planRevisionCount
                            }, ct);
                            break;
                        }

                        case MagenticReplannedEvent replanned:
                        {
                            planRevisionCount++;
                            taskLedgerMarkdown = replanned.FullTaskLedger.Text;
                            await emitter.PublishAsync("workflow_ledger_updated", new
                            {
                                workflowRunId,
                                kind = "magentic_replanned",
                                taskLedgerMarkdown,
                                planRevisionCount
                            }, ct);
                            break;
                        }

                        case MagenticProgressLedgerUpdatedEvent progressUpdated:
                        {
                            var pl = progressUpdated.ProgressLedger;
                            var entry = new AgentMagenticProgressEntryDto(
                                Round: progressEntries.Count + 1,
                                IsRequestSatisfied: pl.IsRequestSatisfied,
                                IsInLoop: pl.IsInLoop,
                                IsProgressBeingMade: pl.IsProgressBeingMade,
                                NextSpeaker: pl.NextSpeaker ?? string.Empty,
                                InstructionOrQuestion: pl.InstructionOrQuestion ?? string.Empty,
                                RecordedAtUtc: clock.GetUtcNow().UtcDateTime);
                            progressEntries.Add(entry);

                            await emitter.PublishAsync("workflow_ledger_updated", new
                            {
                                workflowRunId,
                                kind = "magentic_progress",
                                progressEntry = entry
                            }, ct);
                            break;
                        }

                        case WriterCriticReviewEvent reviewEvt:
                        {
                            var reviewDto = new AgentWriterCriticReviewDto(
                                Iteration: reviewEvt.Review.Iteration,
                                Approved: reviewEvt.Review.Approved,
                                Score: reviewEvt.Review.Score,
                                Feedback: reviewEvt.Review.Feedback,
                                RecordedAtUtc: clock.GetUtcNow().UtcDateTime);
                            criticReviews.Add(reviewDto);

                            await emitter.PublishAsync("workflow_ledger_updated", new
                            {
                                workflowRunId,
                                kind = "writer_critic_review",
                                criticReview = reviewDto
                            }, ct);
                            break;
                        }

                        case WorkflowWarningEvent warningEvt:
                        {
                            var warningMsg = warningEvt.Data?.ToString();
                            if (!string.IsNullOrWhiteSpace(warningMsg))
                            {
                                await emitter.PublishAsync("workflow_warning", new
                                {
                                    workflowRunId,
                                    message = Truncate(warningMsg, 500)
                                }, ct);
                            }

                            break;
                        }

                        case SuperStepCompletedEvent superStepEvt:
                        {
                            if (superStepEvt.CompletionInfo?.Checkpoint is { } cp)
                            {
                                latestCheckpointId = cp.CheckpointId;
                            }

                            break;
                        }

                        case WorkflowOutputEvent outputEvt:
                        {
                            var messages = outputEvt.As<List<ChatMessage>>();
                            var lastAssistant = messages?.LastOrDefault(m => m.Role == ChatRole.Assistant && !string.IsNullOrWhiteSpace(m.Text));
                            if (lastAssistant is not null)
                            {
                                finalOutput = lastAssistant.Text;
                            }
                            else if (outputEvt.Data is string text && !string.IsNullOrWhiteSpace(text))
                            {
                                finalOutput = text;
                            }

                            break;
                        }

                        case ExecutorFailedEvent failedEvt:
                            throw new InvalidOperationException(
                                $"工作流节点 '{failedEvt.ExecutorId}' 执行失败：{failedEvt.Data?.Message ?? "未知错误"}");

                        case WorkflowErrorEvent errorEvt:
                            throw new InvalidOperationException(
                                $"工作流 '{workflowDef.Slug}' 执行失败：{errorEvt.Exception?.Message ?? "未知错误"}",
                                errorEvt.Exception);
                    }
                }
            }

            if (currentNodeId is not null)
            {
                await CompleteStageAsync(currentNodeId, stages, stageTexts, stageTimers, emitter, ct);
            }

            totalSw.Stop();
            var finishedAt = clock.GetUtcNow().UtcDateTime;

            if (newPendingApproval is not null)
            {
                // Attach latest committed checkpoint ID after SuperStepCompletedEvent
                newPendingApproval = newPendingApproval with
                {
                    CheckpointId = string.IsNullOrWhiteSpace(latestCheckpointId)
                        ? newPendingApproval.CheckpointId
                        : latestCheckpointId
                };

                runRecord.Status = AgentBackgroundRunStatuses.WaitingApproval;
                runRecord.PendingApprovalJson = JsonSerializer.Serialize(newPendingApproval, StorageJsonOptions);
                runRecord.LedgersJson = SerializeCurrentLedgers();
                runRecord.LatestCheckpointId = latestCheckpointId;
                runRecord.StagesJson = JsonSerializer.Serialize(OrderStages(graph, stages), StorageJsonOptions);
                runRecord.TotalInputTokens = totalInputTokens;
                runRecord.TotalOutputTokens = totalOutputTokens;
                runRecord.DurationMs = (runRecord.DurationMs ?? 0) + totalSw.ElapsedMilliseconds;
                runRecord.UpdatedAtUtc = finishedAt;
                await scopedDb.SaveChangesAsync(CancellationToken.None);

                await emitter.PublishAsync("approval_required", newPendingApproval, CancellationToken.None);

                if (notifications is not null)
                {
                    notifications.Stage(new StageNotificationCommand(
                        userId,
                        string.Empty,
                        new NotificationMessage("agent.workflow.approval_required", new()
                        {
                            ["workflowName"] = workflowDef.DisplayName,
                            ["stageName"] = newPendingApproval.TargetDisplayName
                        }),
                        $"/agents/workflows?runId={workflowRunId:D}",
                        $"wf-approval-{workflowRunId:N}-{newPendingApproval.RequestId}",
                        finishedAt));
                    await scopedDb.SaveChangesAsync(CancellationToken.None);
                }

                return AgentBackgroundRunStatuses.WaitingApproval;
            }

            if (string.IsNullOrWhiteSpace(finalOutput))
            {
                finalOutput = graph.Nodes
                    .Select(n => stageTexts.TryGetValue(n.NodeId, out var sb) ? sb.ToString().Trim() : string.Empty)
                    .LastOrDefault(t => !string.IsNullOrWhiteSpace(t))
                    ?? string.Empty;
            }

            runRecord.Status = AgentBackgroundRunStatuses.Completed;
            runRecord.PendingApprovalJson = null;
            runRecord.LedgersJson = SerializeCurrentLedgers();
            runRecord.LatestCheckpointId = latestCheckpointId;
            runRecord.StagesJson = JsonSerializer.Serialize(OrderStages(graph, stages), StorageJsonOptions);
            runRecord.FinalOutputMarkdown = finalOutput;
            runRecord.TotalInputTokens = totalInputTokens;
            runRecord.TotalOutputTokens = totalOutputTokens;
            runRecord.DurationMs = (runRecord.DurationMs ?? 0) + totalSw.ElapsedMilliseconds;
            runRecord.CompletedAtUtc = finishedAt;
            runRecord.UpdatedAtUtc = finishedAt;
            await scopedDb.SaveChangesAsync(CancellationToken.None);

            await emitter.PublishAsync("workflow_completed", new
            {
                workflowRunId,
                finalOutputMarkdown = finalOutput,
                latestCheckpointId,
                totalInputTokens,
                totalOutputTokens,
                durationMs = runRecord.DurationMs
            }, CancellationToken.None);

            return AgentBackgroundRunStatuses.Completed;
        }
        catch (OperationCanceledException)
        {
            totalSw.Stop();
            runRecord.Status = AgentBackgroundRunStatuses.Cancelled;
            runRecord.LatestCheckpointId = latestCheckpointId;
            runRecord.StagesJson = JsonSerializer.Serialize(OrderStages(graph, stages), StorageJsonOptions);
            runRecord.ErrorCode = "AGENT_RUN_CANCELLED";
            runRecord.ErrorMessage = "用户已取消工作流执行";
            runRecord.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
            runRecord.UpdatedAtUtc = runRecord.CompletedAtUtc.Value;
            await scopedDb.SaveChangesAsync(CancellationToken.None);
            throw;
        }
        catch (Exception ex)
        {
            totalSw.Stop();
            if (currentNodeId is not null && stages.TryGetValue(currentNodeId, out var failedStage))
            {
                stages[currentNodeId] = failedStage with { Status = "Failed" };
            }

            runRecord.Status = AgentBackgroundRunStatuses.Failed;
            runRecord.LatestCheckpointId = latestCheckpointId;
            runRecord.StagesJson = JsonSerializer.Serialize(OrderStages(graph, stages), StorageJsonOptions);
            runRecord.ErrorCode = ex is ApiException apiEx ? apiEx.Code : "AGENT_WORKFLOW_EXECUTION_FAILED";
            runRecord.ErrorMessage = Truncate(ex.Message, 900);
            runRecord.CompletedAtUtc = clock.GetUtcNow().UtcDateTime;
            runRecord.UpdatedAtUtc = runRecord.CompletedAtUtc.Value;
            await scopedDb.SaveChangesAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task CompleteStageAsync(
        string nodeId,
        Dictionary<string, AgentWorkflowStageStateDto> stages,
        Dictionary<string, StringBuilder> stageTexts,
        Dictionary<string, Stopwatch> stageTimers,
        AgentBackgroundRunManager.AgentBackgroundRunEmitter emitter,
        CancellationToken ct)
    {
        long durationMs = 0;
        if (stageTimers.TryGetValue(nodeId, out var sw))
        {
            sw.Stop();
            durationMs = sw.ElapsedMilliseconds;
        }

        var full = stageTexts.TryGetValue(nodeId, out var sb) ? sb.ToString().Trim() : string.Empty;
        var preview = Truncate(full, 400);
        if (stages.TryGetValue(nodeId, out var current))
        {
            stages[nodeId] = current with
            {
                Status = "Completed",
                DurationMs = (current.DurationMs ?? 0) + durationMs,
                OutputPreview = preview,
                FullOutput = full,
                CompletedAtUtc = clock.GetUtcNow().UtcDateTime
            };
        }

        await emitter.PublishAsync("workflow_stage_completed", new
        {
            nodeId,
            durationMs,
            outputPreview = preview
        }, ct);
    }

    private static async Task<ResolvedSessionClient> ResolveClientForWorkflowRunAsync(
        AgentProviderService scopedProviders,
        AgentWorkflowRunRecord runRecord,
        CancellationToken ct)
    {
        var fakeSession = new AgentSessionRecord
        {
            Id = runRecord.Id,
            ProviderId = runRecord.ProviderId,
            ProviderSource = runRecord.ProviderId.HasValue ? "db" : "env",
            ProviderNameSnapshot = runRecord.ProviderNameSnapshot,
            ModelSnapshot = runRecord.ModelSnapshot
        };
        return await scopedProviders.ResolveClientForPinnedSessionAsync(fakeSession, ct);
    }

    private static AgentWorkflowPendingApprovalDto BuildPendingApproval(
        RequestInfoEvent evt,
        string checkpointId,
        DateTime utcNow,
        AgentWorkflowGraphDto graph,
        string? currentNodeId,
        Dictionary<string, AgentWorkflowStageStateDto> stages)
    {
        if (evt.Request.TryGetDataAs(out WorkflowStageApprovalRequest? stageReq))
        {
            return new AgentWorkflowPendingApprovalDto(
                RequestId: evt.Request.RequestId,
                Kind: "StageGate",
                PortId: evt.Request.PortInfo.PortId,
                TargetNodeId: stageReq.TargetNodeId,
                TargetDisplayName: stageReq.TargetDisplayName,
                Prompt: stageReq.Prompt,
                ToolName: null,
                ArgumentsJson: null,
                PreviousSummary: stageReq.PreviousSummary,
                CheckpointId: checkpointId,
                CreatedAtUtc: utcNow);
        }

        if (evt.Request.TryGetDataAs(out MagenticPlanReviewRequest? planReq))
        {
            var managerHint = planReq.IsStalled
                ? "Magentic 总控检测到进度停滞并已生成重规划方案，请批准执行或输入修订意见触发重规划："
                : "Magentic 总控已生成多专家任务账本与执行计划，请审阅批准或输入修订意见：";
            return new AgentWorkflowPendingApprovalDto(
                RequestId: evt.Request.RequestId,
                Kind: "MagenticPlanReview",
                PortId: evt.Request.PortInfo.PortId,
                TargetNodeId: "MagenticOrchestrator",
                TargetDisplayName: "Magentic 任务计划签批",
                Prompt: managerHint,
                ToolName: null,
                ArgumentsJson: null,
                PreviousSummary: planReq.Plan.Text,
                CheckpointId: checkpointId,
                CreatedAtUtc: utcNow);
        }

        if (evt.Request.TryGetDataAs(out ToolApprovalRequestContent? toolReq))
        {
            var fc = toolReq.ToolCall as FunctionCallContent;
            var toolName = fc?.Name ?? "tool";
            var argsJson = fc?.Arguments is not null
                ? JsonSerializer.Serialize(fc.Arguments, StorageJsonOptions)
                : "{}";
            var resolvedNodeId = ResolveMatchingNodeId(evt.Request.PortInfo.PortId, graph)
                ?? currentNodeId
                ?? evt.Request.PortInfo.PortId;
            var stageName = stages.TryGetValue(resolvedNodeId, out var st) ? st.DisplayName : null;
            var displayName = !string.IsNullOrWhiteSpace(stageName)
                ? $"{stageName} · {toolName}"
                : toolName;
            return new AgentWorkflowPendingApprovalDto(
                RequestId: evt.Request.RequestId,
                Kind: "ToolApproval",
                PortId: evt.Request.PortInfo.PortId,
                TargetNodeId: resolvedNodeId,
                TargetDisplayName: displayName,
                Prompt: $"智能体请求执行受控写操作工具 `{toolName}`，是否批准继续？",
                ToolName: toolName,
                ArgumentsJson: argsJson,
                PreviousSummary: null,
                CheckpointId: checkpointId,
                CreatedAtUtc: utcNow);
        }

        return new AgentWorkflowPendingApprovalDto(
            RequestId: evt.Request.RequestId,
            Kind: "ExternalInput",
            PortId: evt.Request.PortInfo.PortId,
            TargetNodeId: evt.Request.PortInfo.PortId,
            TargetDisplayName: evt.Request.PortInfo.PortId,
            Prompt: "工作流等待外部审批确认后继续执行。",
            ToolName: null,
            ArgumentsJson: null,
            PreviousSummary: null,
            CheckpointId: checkpointId,
            CreatedAtUtc: utcNow);
    }

    private static string? ResolveMatchingNodeId(string executorId, AgentWorkflowGraphDto graph)
    {
        foreach (var node in graph.Nodes)
        {
            if (string.Equals(executorId, node.NodeId, StringComparison.Ordinal)
                || executorId.StartsWith($"{node.NodeId}_", StringComparison.Ordinal)
                || executorId.Contains(node.NodeId, StringComparison.Ordinal))
            {
                return node.NodeId;
            }
        }

        return null;
    }

    private static List<AgentWorkflowStageStateDto> OrderStages(
        AgentWorkflowGraphDto graph,
        Dictionary<string, AgentWorkflowStageStateDto> stages) =>
        graph.Nodes
            .Select(n => stages.TryGetValue(n.NodeId, out var st)
                ? st
                : new AgentWorkflowStageStateDto(n.NodeId, n.AgentSlug, n.DisplayName, "Pending", null, null, null, null, null))
            .ToList();

    private static string ValidatePattern(string pattern)
    {
        var trimmed = pattern?.Trim() ?? string.Empty;
        if (!MultiAgentWorkflowPatterns.IsValid(trimmed))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", $"不支持的编排模式：{pattern}（可选：Sequential / Concurrent / Handoff / GroupChat / Magentic / WriterCritic）");
        }

        return trimmed;
    }

    private async Task<AgentWorkflowGraphDto> ValidateAndNormalizeGraphAsync(
        string pattern,
        AgentWorkflowGraphDto? graph,
        CancellationToken ct)
    {
        if (graph is null || graph.Nodes is null || graph.Nodes.Count == 0)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "工作流至少需要配置 1 个智能体节点");
        }

        if ((string.Equals(pattern, MultiAgentWorkflowPatterns.Magentic, StringComparison.Ordinal)
                || string.Equals(pattern, MultiAgentWorkflowPatterns.WriterCritic, StringComparison.Ordinal))
            && graph.Nodes.Count < 2)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", $"{pattern} 编排模式至少需要配置 2 个节点（Magentic 需 1 个总控 + 至少 1 个专家；WriterCritic 需主笔 + 评审）");
        }

        if (graph.Nodes.Count > 10)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "单条工作流最多配置 10 个节点");
        }

        var knownAgentSlugs = await db.AgentDefinitions.AsNoTracking()
            .Select(d => d.Slug)
            .ToListAsync(ct);
        var slugSet = new HashSet<string>(knownAgentSlugs, StringComparer.OrdinalIgnoreCase);

        var normalizedNodes = new List<AgentWorkflowNodeDto>(graph.Nodes.Count);
        var nodeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
        {
            var nodeId = node.NodeId.Trim();
            if (!NodeIdPattern().IsMatch(nodeId))
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", $"节点标识 '{nodeId}' 格式无效（须为字母/数字开头，仅含字母、数字、-、_）");
            }

            if (!nodeIds.Add(nodeId))
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", $"工作流包含重复节点标识 '{nodeId}'");
            }

            var agentSlug = node.AgentSlug.Trim().ToLowerInvariant();
            if (!slugSet.Contains(agentSlug))
            {
                throw ApiException.BadRequest("AGENT_NOT_FOUND", $"节点 '{nodeId}' 引用的智能体 '{agentSlug}' 不存在");
            }

            normalizedNodes.Add(new AgentWorkflowNodeDto(
                NodeId: nodeId,
                AgentSlug: agentSlug,
                DisplayName: string.IsNullOrWhiteSpace(node.DisplayName) ? nodeId : node.DisplayName.Trim(),
                InstructionOverride: string.IsNullOrWhiteSpace(node.InstructionOverride) ? null : node.InstructionOverride.Trim(),
                RequireApprovalBefore: string.Equals(pattern, MultiAgentWorkflowPatterns.Sequential, StringComparison.Ordinal) && node.RequireApprovalBefore,
                ApprovalPrompt: string.IsNullOrWhiteSpace(node.ApprovalPrompt) ? null : node.ApprovalPrompt.Trim(),
                ProviderId: node.ProviderId,
                Model: string.IsNullOrWhiteSpace(node.Model) ? null : node.Model.Trim(),
                ReasoningEffort: string.IsNullOrWhiteSpace(node.ReasoningEffort) ? null : node.ReasoningEffort.Trim().ToLowerInvariant()));
        }

        var normalizedEdges = (graph.Edges ?? [])
            .Where(e => nodeIds.Contains(e.FromNodeId.Trim()) && nodeIds.Contains(e.ToNodeId.Trim()) && e.FromNodeId.Trim() != e.ToNodeId.Trim())
            .Select(e => new AgentWorkflowEdgeDto(
                e.FromNodeId.Trim(),
                e.ToNodeId.Trim(),
                string.IsNullOrWhiteSpace(e.ConditionLabel) ? null : e.ConditionLabel.Trim()))
            .Distinct()
            .ToList();

        return new AgentWorkflowGraphDto(
            Nodes: normalizedNodes,
            Edges: normalizedEdges,
            MaxIterations: Math.Clamp(graph.MaxIterations, 1, 20),
            RequirePlanSignoff: string.Equals(pattern, MultiAgentWorkflowPatterns.Magentic, StringComparison.Ordinal) && graph.RequirePlanSignoff,
            MaxStalls: Math.Clamp(graph.MaxStalls <= 0 ? 3 : graph.MaxStalls, 1, 6));
    }

    private static AgentWorkflowGraphDto ParseGraph(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new AgentWorkflowGraphDto([], []);
        }

        return JsonSerializer.Deserialize<AgentWorkflowGraphDto>(json, StorageJsonOptions)
            ?? new AgentWorkflowGraphDto([], []);
    }

    private static List<AgentWorkflowStageStateDto> ParseStages(string? json, AgentWorkflowGraphDto graph)
    {
        if (!string.IsNullOrWhiteSpace(json))
        {
            var parsed = JsonSerializer.Deserialize<List<AgentWorkflowStageStateDto>>(json, StorageJsonOptions);
            if (parsed is { Count: > 0 })
            {
                return parsed;
            }
        }

        return graph.Nodes
            .Select(n => new AgentWorkflowStageStateDto(n.NodeId, n.AgentSlug, n.DisplayName, "Pending", null, null, null, null, null))
            .ToList();
    }

    private static AgentWorkflowPendingApprovalDto? ParsePendingApproval(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        return JsonSerializer.Deserialize<AgentWorkflowPendingApprovalDto>(json, StorageJsonOptions);
    }

    private static AgentWorkflowLedgersDto? ParseLedgers(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        return JsonSerializer.Deserialize<AgentWorkflowLedgersDto>(json, StorageJsonOptions);
    }

    private static AgentWorkflowDetailDto MapDetail(AgentWorkflowDefinitionRecord row)
    {
        var graph = ParseGraph(row.DefinitionJson);
        return new AgentWorkflowDetailDto(
            Id: row.Id,
            Slug: row.Slug,
            DisplayName: row.DisplayName,
            Description: row.Description,
            Pattern: row.Pattern,
            Graph: graph,
            MermaidPreview: BuildFallbackMermaid(row.Pattern, graph),
            RequiredPermission: row.RequiredPermission,
            IsBuiltIn: row.IsBuiltIn,
            IsEnabled: row.IsEnabled,
            SortOrder: row.SortOrder,
            CreatedAtUtc: row.CreatedAtUtc,
            UpdatedAtUtc: row.UpdatedAtUtc,
            RowVersion: row.RowVersion.ToString("D"),
            PublishAsAgent: row.PublishAsAgent);
    }

    private static AgentWorkflowRunSummaryDto MapRunSummary(AgentWorkflowRunRecord r) => new(
        Id: r.Id,
        WorkflowId: r.WorkflowId,
        WorkflowSlug: r.WorkflowSlug,
        WorkflowNameSnapshot: r.WorkflowNameSnapshot,
        PatternSnapshot: r.PatternSnapshot,
        UserId: r.UserId,
        UserDisplayName: r.UserDisplayName,
        Prompt: r.Prompt,
        Status: r.Status,
        BackgroundRunId: r.BackgroundRunId,
        ProviderNameSnapshot: r.ProviderNameSnapshot,
        ModelSnapshot: r.ModelSnapshot,
        HasPendingApproval: !string.IsNullOrWhiteSpace(r.PendingApprovalJson),
        LatestCheckpointId: r.LatestCheckpointId,
        TotalInputTokens: r.TotalInputTokens,
        TotalOutputTokens: r.TotalOutputTokens,
        DurationMs: r.DurationMs,
        ErrorCode: r.ErrorCode,
        CreatedAtUtc: r.CreatedAtUtc,
        CompletedAtUtc: r.CompletedAtUtc,
        UpdatedAtUtc: r.UpdatedAtUtc,
        RowVersion: r.RowVersion.ToString("D"));

    private static AgentWorkflowRunDetailDto MapRunDetail(
        AgentWorkflowRunRecord r,
        AgentWorkflowGraphDto graph,
        IReadOnlyList<AgentWorkflowCheckpointDto> checkpoints) => new(
        Id: r.Id,
        WorkflowId: r.WorkflowId,
        WorkflowSlug: r.WorkflowSlug,
        WorkflowNameSnapshot: r.WorkflowNameSnapshot,
        PatternSnapshot: r.PatternSnapshot,
        UserId: r.UserId,
        UserDisplayName: r.UserDisplayName,
        Prompt: r.Prompt,
        Status: r.Status,
        BackgroundRunId: r.BackgroundRunId,
        ProviderNameSnapshot: r.ProviderNameSnapshot,
        ModelSnapshot: r.ModelSnapshot,
        MermaidGraph: r.MermaidGraph ?? BuildFallbackMermaid(r.PatternSnapshot, graph),
        GraphSnapshot: graph,
        Stages: ParseStages(r.StagesJson, graph),
        PendingApproval: ParsePendingApproval(r.PendingApprovalJson),
        Checkpoints: checkpoints,
        LatestCheckpointId: r.LatestCheckpointId,
        FinalOutputMarkdown: r.FinalOutputMarkdown,
        TotalInputTokens: r.TotalInputTokens,
        TotalOutputTokens: r.TotalOutputTokens,
        DurationMs: r.DurationMs,
        TraceId: r.TraceId,
        ErrorCode: r.ErrorCode,
        ErrorMessage: r.ErrorMessage,
        CreatedAtUtc: r.CreatedAtUtc,
        CompletedAtUtc: r.CompletedAtUtc,
        UpdatedAtUtc: r.UpdatedAtUtc,
        RowVersion: r.RowVersion.ToString("D"),
        Ledgers: ParseLedgers(r.LedgersJson));

    private static string BuildFallbackMermaid(string pattern, AgentWorkflowGraphDto graph)
    {
        var sb = new StringBuilder();
        sb.AppendLine("flowchart LR");
        foreach (var node in graph.Nodes)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"  {node.NodeId}[\"{node.DisplayName} ({node.AgentSlug})\"]");
        }

        if (string.Equals(pattern, MultiAgentWorkflowPatterns.Sequential, StringComparison.Ordinal))
        {
            for (var i = 0; i < graph.Nodes.Count - 1; i++)
            {
                var from = graph.Nodes[i];
                var to = graph.Nodes[i + 1];
                if (to.RequireApprovalBefore)
                {
                    var gate = $"gate_{to.NodeId}";
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  {gate}{{\"人工审批门\"}}");
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  {from.NodeId} --> {gate} --> {to.NodeId}");
                }
                else
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  {from.NodeId} --> {to.NodeId}");
                }
            }
        }
        else if (string.Equals(pattern, MultiAgentWorkflowPatterns.Concurrent, StringComparison.Ordinal))
        {
            sb.AppendLine("  start((开始))");
            sb.AppendLine("  join((汇总))");
            foreach (var node in graph.Nodes)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  start --> {node.NodeId} --> join");
            }
        }
        else if (string.Equals(pattern, MultiAgentWorkflowPatterns.Handoff, StringComparison.Ordinal) && graph.Nodes.Count > 1)
        {
            if (graph.Edges.Count > 0)
            {
                foreach (var edge in graph.Edges)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  {edge.FromNodeId} --> {edge.ToNodeId}");
                }
            }
            else
            {
                var hub = graph.Nodes[0].NodeId;
                foreach (var spec in graph.Nodes.Skip(1))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  {hub} <--> {spec.NodeId}");
                }
            }
        }
        else if (string.Equals(pattern, MultiAgentWorkflowPatterns.GroupChat, StringComparison.Ordinal) && graph.Nodes.Count > 1)
        {
            for (var i = 0; i < graph.Nodes.Count; i++)
            {
                var from = graph.Nodes[i].NodeId;
                var to = graph.Nodes[(i + 1) % graph.Nodes.Count].NodeId;
                sb.AppendLine(CultureInfo.InvariantCulture, $"  {from} --> {to}");
            }
        }
        else if (string.Equals(pattern, MultiAgentWorkflowPatterns.Magentic, StringComparison.Ordinal) && graph.Nodes.Count > 1)
        {
            var manager = graph.Nodes[0].NodeId;
            if (graph.RequirePlanSignoff)
            {
                sb.AppendLine("  plan_signoff{\"计划人工签批\"}");
                sb.AppendLine(CultureInfo.InvariantCulture, $"  {manager} --> plan_signoff");
            }

            foreach (var spec in graph.Nodes.Skip(1))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  {manager} <-->|\"进度账本调度\"| {spec.NodeId}");
            }
        }
        else if (string.Equals(pattern, MultiAgentWorkflowPatterns.WriterCritic, StringComparison.Ordinal) && graph.Nodes.Count > 1)
        {
            var writer = graph.Nodes[0].NodeId;
            var critic = graph.Nodes[1].NodeId;
            sb.AppendLine(CultureInfo.InvariantCulture, $"  {writer} -->|\"提交候选方案\"| {critic}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"  {critic} -.->|\"打回修订 (最多 {graph.MaxIterations} 轮)\"| {writer}");
            if (graph.Nodes.Count >= 3)
            {
                var summary = graph.Nodes[2].NodeId;
                sb.AppendLine(CultureInfo.InvariantCulture, $"  {critic} -->|\"评审达标\"| {summary}");
            }
            else
            {
                sb.AppendLine("  done((定稿输出))");
                sb.AppendLine(CultureInfo.InvariantCulture, $"  {critic} -->|\"评审达标\"| done");
            }
        }

        return sb.ToString().TrimEnd();
    }

    private static List<AgentWorkflowDefinitionRecord> BuildBuiltInSeeds(DateTime utcNow)
    {
        var warRoomGraph = new AgentWorkflowGraphDto(
            Nodes:
            [
                new("stage_ops_collect", AgentsModule.OpsTroubleshooterAgentName, "运维状态与告警采集",
                    "请先使用只读工具全面采集当前系统健康状态、活跃告警与近期失败任务，输出结构化事实清单。"),
                new("stage_audit_correlate", AgentsModule.AuditComplianceAgentName, "审计轨迹与合规关联",
                    "请基于前序采集到的异常与 TraceId，检索近期 Denied/Failed 审计事件与高权限操作，补充安全合规视角证据。"),
                new("stage_remediation_plan", AgentsModule.OpsTroubleshooterAgentName, "最终处置方案输出",
                    "请综合前两阶段证据，给出清晰根因结论、优先级排序的处置步骤与风险回归建议。",
                    RequireApprovalBefore: true,
                    ApprovalPrompt: "已完成运维采集与审计关联核查，是否批准进入最终处置方案汇总阶段？")
            ],
            Edges: [],
            MaxIterations: 6);

        var triageGraph = new AgentWorkflowGraphDto(
            Nodes:
            [
                new("triage_ops", AgentsModule.OpsTroubleshooterAgentName, "运维排查专家（入口）",
                    "作为入口专家，若问题偏监控/告警/任务/缓存请直接排查；若偏审计合规/权限过度授权请移交给审计合规专家。"),
                new("specialist_audit", AgentsModule.AuditComplianceAgentName, "审计合规专家",
                    "承接审计异常、权限合规与账号状态分析请求，输出完整合规证据与建议。")
            ],
            Edges:
            [
                new("triage_ops", "specialist_audit", "审计与合规问题"),
                new("specialist_audit", "triage_ops", "返回运维处置")
            ],
            MaxIterations: 6);

        return
        [
            new AgentWorkflowDefinitionRecord
            {
                Id = Guid.CreateVersion7(),
                Slug = BuiltInWarRoomSlug,
                DisplayName = "运维告警联合会诊流水线",
                Description = "3 阶段顺序编排（运维采集 → 审计关联 → 人工审批门 → 最终处置方案），完整演示 Checkpoint 断点审批与流式续传。",
                Pattern = MultiAgentWorkflowPatterns.Sequential,
                DefinitionJson = JsonSerializer.Serialize(warRoomGraph, StorageJsonOptions),
                RequiredPermission = null,
                IsBuiltIn = true,
                IsEnabled = true,
                SortOrder = 10,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow,
                RowVersion = Guid.NewGuid()
            },
            new AgentWorkflowDefinitionRecord
            {
                Id = Guid.CreateVersion7(),
                Slug = BuiltInTriageHandoffSlug,
                DisplayName = "跨模块智能分诊交接",
                Description = "基于 Handoff 路由模式的多专家协作工作流，按问题类型自动在运维排查与审计合规专家间移交。",
                Pattern = MultiAgentWorkflowPatterns.Handoff,
                DefinitionJson = JsonSerializer.Serialize(triageGraph, StorageJsonOptions),
                RequiredPermission = null,
                IsBuiltIn = true,
                IsEnabled = true,
                SortOrder = 20,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow,
                RowVersion = Guid.NewGuid()
            },
            new AgentWorkflowDefinitionRecord
            {
                Id = Guid.CreateVersion7(),
                Slug = BuiltInMagenticSlug,
                DisplayName = "Magentic 自主规划账本协同调查",
                Description = "由 Magentic 总控动态维护任务账本（Task Ledger）与进度账本（Progress Ledger），自主调度运维与审计专家并在停滞时自适应重规划。",
                Pattern = MultiAgentWorkflowPatterns.Magentic,
                DefinitionJson = JsonSerializer.Serialize(
                    new AgentWorkflowGraphDto(
                        Nodes:
                        [
                            new("magentic_manager", AgentsModule.OpsTroubleshooterAgentName, "Magentic 调查总控",
                                "负责制定跨模块排查计划、分配调查子任务、评估专家证据进展并输出最终结论。"),
                            new("magentic_ops_expert", AgentsModule.OpsTroubleshooterAgentName, "实时运维取证专家",
                                "按照总控指令调用监控、告警、任务与缓存只读工具采集精确运行指标。"),
                            new("magentic_audit_expert", AgentsModule.AuditComplianceAgentName, "审计合规取证专家",
                                "按照总控指令检索近期高风险、失败或拒绝的审计流水与权限配置证据。")
                        ],
                        Edges: [],
                        MaxIterations: 8,
                        RequirePlanSignoff: false,
                        MaxStalls: 3),
                    StorageJsonOptions),
                RequiredPermission = null,
                PublishAsAgent = true,
                IsBuiltIn = true,
                IsEnabled = true,
                SortOrder = 30,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow,
                RowVersion = Guid.NewGuid()
            },
            new AgentWorkflowDefinitionRecord
            {
                Id = Guid.CreateVersion7(),
                Slug = BuiltInWriterCriticSlug,
                DisplayName = "故障复盘报告主笔-评审打回精修（Writer-Critic）",
                Description = "主笔专家先采集实时证据起草故障复盘与整改方案，审计合规评审官按结构化评分标准打回迭代修订直至达标定稿。",
                Pattern = MultiAgentWorkflowPatterns.WriterCritic,
                DefinitionJson = JsonSerializer.Serialize(
                    new AgentWorkflowGraphDto(
                        Nodes:
                        [
                            new("postmortem_writer", AgentsModule.OpsTroubleshooterAgentName, "复盘报告主笔",
                                "结合实时监控、告警与任务证据撰写包含影响面、时间线、根因分析与可执行行动项的复盘方案。"),
                            new("compliance_critic", AgentsModule.AuditComplianceAgentName, "合规与质量评审官",
                                "核查方案是否引用真实证据、是否遗漏审计追踪或权限最小化整改措施，未达标时给出具体打回意见。")
                        ],
                        Edges: [],
                        MaxIterations: 3),
                    StorageJsonOptions),
                RequiredPermission = null,
                PublishAsAgent = false,
                IsBuiltIn = true,
                IsEnabled = true,
                SortOrder = 40,
                CreatedAtUtc = utcNow,
                UpdatedAtUtc = utcNow,
                RowVersion = Guid.NewGuid()
            }
        ];
    }

    private static string Truncate(string value, int maxLen) =>
        value.Length <= maxLen ? value : $"{value[..maxLen]}…";

    private sealed record PendingApprovalDecision(string RequestId, bool Approved, string? Reason);
}
