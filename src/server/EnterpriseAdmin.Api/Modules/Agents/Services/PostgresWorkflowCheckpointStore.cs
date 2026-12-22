using System.Text.Json;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Agents.AI.Workflows.Checkpointing;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

/// <summary>
/// PostgreSQL-backed implementation of GA Microsoft.Agents.AI.Workflows <see cref="ICheckpointStore{TStoreObject}"/>
/// storing JSON checkpoints in <c>agent_workflow_checkpoints</c> so multi-agent workflows survive
/// process restarts and support arbitrary checkpoint rehydration and HITL approval resumption.
/// </summary>
public sealed class PostgresWorkflowCheckpointStore(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    Func<AgentWorkflowCheckpointRecord, CancellationToken, Task>? onCheckpointCommitted = null)
    : ICheckpointStore<JsonElement>
{
    public async ValueTask<IEnumerable<CheckpointInfo>> RetrieveIndexAsync(
        string sessionId,
        CheckpointInfo? withParent = null)
    {
        var workflowRunId = ParseRunId(sessionId);
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var query = db.AgentWorkflowCheckpoints.AsNoTracking()
            .Where(c => c.WorkflowRunId == workflowRunId);

        if (withParent is not null)
        {
            query = query.Where(c => c.ParentCheckpointId == withParent.CheckpointId);
        }

        // Contractually required by CheckpointManager: oldest commit first, newest last.
        var rows = await query
            .OrderBy(c => c.StepIndex)
            .ThenBy(c => c.CreatedAtUtc)
            .Select(c => c.CheckpointId)
            .ToListAsync();

        return rows.Select(id => new CheckpointInfo(sessionId, id)).ToList();
    }

    public async ValueTask<CheckpointInfo> CreateCheckpointAsync(
        string sessionId,
        JsonElement value,
        CheckpointInfo? parent = null)
    {
        var workflowRunId = ParseRunId(sessionId);
        var checkpointId = Guid.NewGuid().ToString("N");
        var utcNow = clock.GetUtcNow().UtcDateTime;

        AgentWorkflowCheckpointRecord record;
        using (var scope = scopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var maxStep = await db.AgentWorkflowCheckpoints.AsNoTracking()
                .Where(c => c.WorkflowRunId == workflowRunId)
                .Select(c => (int?)c.StepIndex)
                .MaxAsync() ?? 0;

            record = new AgentWorkflowCheckpointRecord
            {
                Id = Guid.CreateVersion7(),
                WorkflowRunId = workflowRunId,
                CheckpointId = checkpointId,
                ParentCheckpointId = parent?.CheckpointId,
                StepIndex = maxStep + 1,
                ExecutorId = ExtractLastExecutorId(value),
                PayloadJson = value.GetRawText(),
                CreatedAtUtc = utcNow
            };

            db.AgentWorkflowCheckpoints.Add(record);
            await db.SaveChangesAsync();
        }

        if (onCheckpointCommitted is not null)
        {
            await onCheckpointCommitted(record, CancellationToken.None);
        }

        return new CheckpointInfo(sessionId, checkpointId);
    }

    public async ValueTask<JsonElement> RetrieveCheckpointAsync(
        string sessionId,
        CheckpointInfo key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var workflowRunId = ParseRunId(sessionId);

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var payloadJson = await db.AgentWorkflowCheckpoints.AsNoTracking()
            .Where(c => c.WorkflowRunId == workflowRunId && c.CheckpointId == key.CheckpointId)
            .Select(c => c.PayloadJson)
            .FirstOrDefaultAsync()
            ?? throw new KeyNotFoundException($"Checkpoint '{key.CheckpointId}' was not found for workflow run '{sessionId}'.");

        // PostgreSQL jsonb columns reorder keys by length then lexicographically, moving "$type" after shorter keys
        // such as "role" or "text". Re-normalize metadata properties first so System.Text.Json polymorphic types
        // (AIContent, ToolApprovalRequestContent, MagenticPlanReviewRequest, etc.) deserialize reliably on rehydration.
        return AgentRuntimeService.NormalizeSessionStateJson(payloadJson);
    }

    private static Guid ParseRunId(string sessionId)
    {
        if (!Guid.TryParse(sessionId, out var runId))
        {
            throw new ArgumentException($"Invalid workflow run sessionId '{sessionId}'.", nameof(sessionId));
        }

        return runId;
    }

    private static string? ExtractLastExecutorId(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (value.TryGetProperty("executorId", out var execProp) && execProp.ValueKind == JsonValueKind.String)
        {
            return execProp.GetString();
        }

        return null;
    }
}
