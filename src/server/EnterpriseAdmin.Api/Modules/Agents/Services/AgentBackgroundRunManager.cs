using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Threading.Channels;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

public sealed record AgentRunEventEnvelope(
    int Seq,
    string EventType,
    string PayloadJson,
    DateTime CreatedAtUtc);

/// <summary>
/// Manages detached background AI runs (both chat turns and multi-agent workflow executions)
/// with durable ordered event persistence, zero-loss/zero-duplicate afterSeq replay,
/// multi-subscriber live fan-out, and explicit cancellation independent of HTTP request lifetime.
/// </summary>
public sealed partial class AgentBackgroundRunManager(
    IServiceScopeFactory scopeFactory,
    TimeProvider clock,
    ILogger<AgentBackgroundRunManager> logger) : IHostedService, IDisposable
{
    private static readonly JsonSerializerOptions SseJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private const int DeltaCoalesceChars = 80;
    private static readonly TimeSpan DeltaCoalesceInterval = TimeSpan.FromMilliseconds(90);

    private readonly ConcurrentDictionary<Guid, ActiveRunState> _activeRuns = new();
    private readonly CancellationTokenSource _shutdownCts = new();
    private int _disposed;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var utcNow = clock.GetUtcNow().UtcDateTime;

            // Only mark in-flight Queued/Running runs as interrupted on restart.
            // Runs paused in WaitingApproval keep their PostgreSQL checkpoints and remain resumable!
            var orphanedRuns = await db.AgentBackgroundRuns
                .Where(r => r.Status == AgentBackgroundRunStatuses.Queued || r.Status == AgentBackgroundRunStatuses.Running)
                .ToListAsync(cancellationToken);

            foreach (var run in orphanedRuns)
            {
                run.Status = AgentBackgroundRunStatuses.Failed;
                run.ErrorCode = "AGENT_RUN_INTERRUPTED_BY_RESTART";
                run.ErrorMessage = "服务重启导致后台运行中断，请重新发起或从最近 Checkpoint 恢复。";
                run.CompletedAtUtc = utcNow;
                run.UpdatedAtUtc = utcNow;
            }

            var orphanedWorkflowRuns = await db.AgentWorkflowRuns
                .Where(r => r.Status == AgentBackgroundRunStatuses.Queued || r.Status == AgentBackgroundRunStatuses.Running)
                .ToListAsync(cancellationToken);

            foreach (var wfRun in orphanedWorkflowRuns)
            {
                wfRun.Status = AgentBackgroundRunStatuses.Failed;
                wfRun.ErrorCode = "AGENT_RUN_INTERRUPTED_BY_RESTART";
                wfRun.ErrorMessage = "服务重启导致工作流执行中断；若存在已提交 Checkpoint，可一键从断点恢复继续。";
                wfRun.CompletedAtUtc = utcNow;
                wfRun.UpdatedAtUtc = utcNow;
            }

            if (orphanedRuns.Count > 0 || orphanedWorkflowRuns.Count > 0)
            {
                await db.SaveChangesAsync(cancellationToken);
                LogOrphanedRunsRecovered(logger, orphanedRuns.Count, orphanedWorkflowRuns.Count);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // During fresh migrations or test host startup before tables exist, avoid crashing startup.
            LogStartupRecoverySkipped(logger, ex);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _shutdownCts.Cancel();
        foreach (var (_, state) in _activeRuns)
        {
            state.Cancel();
        }

        return Task.CompletedTask;
    }

    public async Task<AgentBackgroundRunDto> StartChatMessageRunAsync(
        Guid userId,
        Guid sessionId,
        SendAgentMessageRequest request,
        IReadOnlyList<AgentRuntimeService.AgentAttachmentInput> attachments,
        string traceId,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var runtimeService = scope.ServiceProvider.GetRequiredService<AgentRuntimeService>();

        // Synchronously validate auth, ownership, version, provider & budget inside the HTTP request
        // so clients immediately get standard 400/403/404/409 ProblemDetails before 202 Accepted.
        var prepared = attachments.Count > 0
            ? await runtimeService.PrepareMessageRunWithAttachmentsAsync(userId, sessionId, request, attachments, ct)
            : await runtimeService.PrepareMessageRunAsync(userId, sessionId, request, ct);

        await EnsureNoActiveSessionRunAsync(db, sessionId, ct);

        var runRecord = await CreateRunRecordAsync(
            db,
            runKind: AgentBackgroundRunKinds.ChatTurn,
            sessionId: sessionId,
            workflowRunId: null,
            userId: userId,
            userDisplayName: prepared.AuthContext.DisplayName,
            agentName: prepared.SessionRecord.AgentName,
            traceId: traceId,
            ct: ct);

        LaunchDetachedRun(
            runRecord,
            async (emitter, activeState, runCt) =>
            {
                using var bgScope = scopeFactory.CreateScope();
                var bgRuntime = bgScope.ServiceProvider.GetRequiredService<AgentRuntimeService>();
                var bgPrepared = await bgRuntime.RebindPreparedRunForBackgroundScopeAsync(prepared, runCt);

                var hadPendingApprovals = false;
                var wasCancelled = false;
                await foreach (var evt in bgRuntime.ExecutePreparedRunStreamingAsync(bgPrepared, traceId, runCt, activeState.InjectionBridge))
                {
                    if (string.Equals(evt.EventType, "approval_required", StringComparison.Ordinal))
                    {
                        hadPendingApprovals = true;
                    }
                    else if (string.Equals(evt.EventType, "run_cancelled", StringComparison.Ordinal))
                    {
                        wasCancelled = true;
                        activeState.HasPublishedCancelledEvent = true;
                    }

                    await emitter.PublishAsync(evt.EventType, evt.Payload, CancellationToken.None);
                }

                return wasCancelled
                    ? AgentBackgroundRunStatuses.Cancelled
                    : hadPendingApprovals
                        ? AgentBackgroundRunStatuses.WaitingApproval
                        : AgentBackgroundRunStatuses.Completed;
            });

        return MapDto(runRecord);
    }

    public async Task<AgentBackgroundRunDto> StartChatReloadRunAsync(
        Guid userId,
        Guid sessionId,
        Guid targetMessageId,
        ReloadAgentMessageRequest request,
        string traceId,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var runtimeService = scope.ServiceProvider.GetRequiredService<AgentRuntimeService>();

        var prepared = await runtimeService.PrepareReloadRunAsync(userId, sessionId, targetMessageId, request, ct);
        await EnsureNoActiveSessionRunAsync(db, sessionId, ct);

        var runRecord = await CreateRunRecordAsync(
            db,
            runKind: AgentBackgroundRunKinds.ChatTurn,
            sessionId: sessionId,
            workflowRunId: null,
            userId: userId,
            userDisplayName: prepared.AuthContext.DisplayName,
            agentName: prepared.SessionRecord.AgentName,
            traceId: traceId,
            ct: ct);

        LaunchDetachedRun(
            runRecord,
            async (emitter, activeState, runCt) =>
            {
                using var bgScope = scopeFactory.CreateScope();
                var bgRuntime = bgScope.ServiceProvider.GetRequiredService<AgentRuntimeService>();
                var bgPrepared = await bgRuntime.RebindPreparedRunForBackgroundScopeAsync(prepared, runCt);

                var hadPendingApprovals = false;
                var wasCancelled = false;
                await foreach (var evt in bgRuntime.ExecutePreparedRunStreamingAsync(bgPrepared, traceId, runCt, activeState.InjectionBridge))
                {
                    if (string.Equals(evt.EventType, "approval_required", StringComparison.Ordinal))
                    {
                        hadPendingApprovals = true;
                    }
                    else if (string.Equals(evt.EventType, "run_cancelled", StringComparison.Ordinal))
                    {
                        wasCancelled = true;
                        activeState.HasPublishedCancelledEvent = true;
                    }

                    await emitter.PublishAsync(evt.EventType, evt.Payload, CancellationToken.None);
                }

                return wasCancelled
                    ? AgentBackgroundRunStatuses.Cancelled
                    : hadPendingApprovals
                        ? AgentBackgroundRunStatuses.WaitingApproval
                        : AgentBackgroundRunStatuses.Completed;
            });

        return MapDto(runRecord);
    }

    public async Task<AgentBackgroundRunDto> StartChatEditRunAsync(
        Guid userId,
        Guid sessionId,
        Guid targetMessageId,
        EditAgentMessageRequest request,
        string traceId,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var runtimeService = scope.ServiceProvider.GetRequiredService<AgentRuntimeService>();

        var prepared = await runtimeService.PrepareEditRunAsync(userId, sessionId, targetMessageId, request, ct);
        await EnsureNoActiveSessionRunAsync(db, sessionId, ct);

        var runRecord = await CreateRunRecordAsync(
            db,
            runKind: AgentBackgroundRunKinds.ChatTurn,
            sessionId: sessionId,
            workflowRunId: null,
            userId: userId,
            userDisplayName: prepared.AuthContext.DisplayName,
            agentName: prepared.SessionRecord.AgentName,
            traceId: traceId,
            ct: ct);

        LaunchDetachedRun(
            runRecord,
            async (emitter, activeState, runCt) =>
            {
                using var bgScope = scopeFactory.CreateScope();
                var bgRuntime = bgScope.ServiceProvider.GetRequiredService<AgentRuntimeService>();
                var bgPrepared = await bgRuntime.RebindPreparedRunForBackgroundScopeAsync(prepared, runCt);

                var hadPendingApprovals = false;
                var wasCancelled = false;
                await foreach (var evt in bgRuntime.ExecutePreparedRunStreamingAsync(bgPrepared, traceId, runCt, activeState.InjectionBridge))
                {
                    if (string.Equals(evt.EventType, "approval_required", StringComparison.Ordinal))
                    {
                        hadPendingApprovals = true;
                    }
                    else if (string.Equals(evt.EventType, "run_cancelled", StringComparison.Ordinal))
                    {
                        wasCancelled = true;
                        activeState.HasPublishedCancelledEvent = true;
                    }

                    await emitter.PublishAsync(evt.EventType, evt.Payload, CancellationToken.None);
                }

                return wasCancelled
                    ? AgentBackgroundRunStatuses.Cancelled
                    : hadPendingApprovals
                        ? AgentBackgroundRunStatuses.WaitingApproval
                        : AgentBackgroundRunStatuses.Completed;
            });

        return MapDto(runRecord);
    }

    public async Task<InjectRunMessageResponseDto> InjectMessageAsync(
        Guid userId,
        Guid runId,
        InjectRunMessageRequest request,
        CancellationToken ct)
    {
        var text = request.Message?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(text) || text.Length > 4000)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "插队纠偏消息不能为空且不能超过 4000 个字符");
        }

        var run = await LoadAuthorizedRunAsync(userId, runId, ct);
        if (AgentBackgroundRunStatuses.IsTerminal(run.Status)
            || !_activeRuns.TryGetValue(runId, out var activeState))
        {
            return new InjectRunMessageResponseDto(Injected: false, PendingCount: 0);
        }

        var (injected, pendingCount) = await activeState.InjectionBridge.TryEnqueueAsync(text, ct);
        if (injected && activeState.Emitter is { } liveEmitter)
        {
            await liveEmitter.PublishDirectAsync("message_injected", new
            {
                runId,
                message = text,
                pendingCount,
                injectedAtUtc = clock.GetUtcNow().UtcDateTime
            }, ct);
        }

        return new InjectRunMessageResponseDto(injected, pendingCount);
    }

    public async Task<AgentBackgroundRunDto> StartChatApprovalRunAsync(
        Guid userId,
        Guid sessionId,
        SubmitAgentApprovalRequest request,
        string traceId,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var runtimeService = scope.ServiceProvider.GetRequiredService<AgentRuntimeService>();

        var prepared = await runtimeService.PrepareApprovalRunAsync(userId, sessionId, request, ct);
        await EnsureNoActiveSessionRunAsync(db, sessionId, ct);

        var runRecord = await CreateRunRecordAsync(
            db,
            runKind: AgentBackgroundRunKinds.ChatTurn,
            sessionId: sessionId,
            workflowRunId: null,
            userId: userId,
            userDisplayName: prepared.AuthContext.DisplayName,
            agentName: prepared.SessionRecord.AgentName,
            traceId: traceId,
            ct: ct);

        LaunchDetachedRun(
            runRecord,
            async (emitter, activeState, runCt) =>
            {
                using var bgScope = scopeFactory.CreateScope();
                var bgRuntime = bgScope.ServiceProvider.GetRequiredService<AgentRuntimeService>();
                var bgPrepared = await bgRuntime.RebindPreparedRunForBackgroundScopeAsync(prepared, runCt);

                var hadPendingApprovals = false;
                var wasCancelled = false;
                await foreach (var evt in bgRuntime.ExecutePreparedRunStreamingAsync(bgPrepared, traceId, runCt, activeState.InjectionBridge))
                {
                    if (string.Equals(evt.EventType, "approval_required", StringComparison.Ordinal))
                    {
                        hadPendingApprovals = true;
                    }
                    else if (string.Equals(evt.EventType, "run_cancelled", StringComparison.Ordinal))
                    {
                        wasCancelled = true;
                        activeState.HasPublishedCancelledEvent = true;
                    }

                    await emitter.PublishAsync(evt.EventType, evt.Payload, CancellationToken.None);
                }

                return wasCancelled
                    ? AgentBackgroundRunStatuses.Cancelled
                    : hadPendingApprovals
                        ? AgentBackgroundRunStatuses.WaitingApproval
                        : AgentBackgroundRunStatuses.Completed;
            });

        return MapDto(runRecord);
    }

    internal async Task<AgentBackgroundRunRecord> CreateAndLaunchExternalRunAsync(
        string runKind,
        Guid? sessionId,
        Guid? workflowRunId,
        Guid userId,
        string userDisplayName,
        string agentName,
        string traceId,
        Func<AgentBackgroundRunEmitter, CancellationToken, Task<string>> runner,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var record = await CreateRunRecordAsync(
            db,
            runKind,
            sessionId,
            workflowRunId,
            userId,
            userDisplayName,
            agentName,
            traceId,
            ct);

        LaunchDetachedRun(record, (emitter, _, ct2) => runner(emitter, ct2));
        return record;
    }

    public async Task<AgentBackgroundRunDto?> GetActiveSessionRunAsync(Guid userId, Guid sessionId, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var authScope = scope.ServiceProvider.GetRequiredService<IAuthorizationScopeService>();
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);

        var session = await db.AgentSessions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == sessionId, ct)
            ?? throw ApiException.NotFound("AGENT_SESSION_NOT_FOUND", "会话不存在或无权访问");

        if (session.OwnerUserId != userId && !actor.PermissionCodes.Contains(AgentsModule.Manage))
        {
            throw ApiException.NotFound("AGENT_SESSION_NOT_FOUND", "会话不存在或无权访问");
        }

        var active = await db.AgentBackgroundRuns.AsNoTracking()
            .Where(r => r.SessionId == sessionId
                && (r.Status == AgentBackgroundRunStatuses.Queued || r.Status == AgentBackgroundRunStatuses.Running))
            .OrderByDescending(r => r.CreatedAtUtc)
            .FirstOrDefaultAsync(ct);

        return active is null ? null : MapDto(active);
    }

    public async Task<IReadOnlyList<AgentBackgroundRunDto>> ListRunsAsync(
        Guid userId,
        int limit,
        CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var authScope = scope.ServiceProvider.GetRequiredService<IAuthorizationScopeService>();
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);

        var capped = Math.Clamp(limit, 1, 100);
        var rows = await db.AgentBackgroundRuns.AsNoTracking()
            .Where(r => r.UserId == userId)
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(capped)
            .ToListAsync(ct);

        return rows.Select(MapDto).ToList();
    }

    public async Task<AgentBackgroundRunDto> GetRunAsync(Guid userId, Guid runId, CancellationToken ct)
    {
        var run = await LoadAuthorizedRunAsync(userId, runId, ct);
        return MapDto(run);
    }

    public async Task<AgentBackgroundRunDto> CancelRunAsync(Guid userId, Guid runId, CancellationToken ct)
    {
        var run = await LoadAuthorizedRunAsync(userId, runId, ct);
        if (AgentBackgroundRunStatuses.IsTerminal(run.Status))
        {
            return MapDto(run);
        }

        if (_activeRuns.TryGetValue(runId, out var activeState))
        {
            activeState.Cancel();
        }
        else
        {
            using var scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.AgentBackgroundRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
            if (entity is not null && !AgentBackgroundRunStatuses.IsTerminal(entity.Status))
            {
                var utcNow = clock.GetUtcNow().UtcDateTime;
                entity.Status = AgentBackgroundRunStatuses.Cancelled;
                entity.CompletedAtUtc = utcNow;
                entity.UpdatedAtUtc = utcNow;
                await db.SaveChangesAsync(ct);
                return MapDto(entity);
            }
        }

        return await GetRunAsync(userId, runId, ct);
    }

    public async IAsyncEnumerable<AgentRunEventEnvelope> SubscribeEventsAsync(
        Guid userId,
        Guid runId,
        int afterSeq,
        [EnumeratorCancellation] CancellationToken ct)
    {
        var run = await LoadAuthorizedRunAsync(userId, runId, ct);

        // Subscribe to live memory fan-out BEFORE querying DB so zero events are missed
        // in the handoff window between persisted replay and live tailing.
        Channel<AgentRunEventEnvelope>? liveChannel = null;
        Guid? subscriberId = null;
        if (_activeRuns.TryGetValue(runId, out var activeState))
        {
            (subscriberId, liveChannel) = activeState.AddSubscriber();
        }

        try
        {
            var lastYieldedSeq = Math.Max(0, afterSeq);

            // Phase 1: Replay persisted events strictly after cursor
            using (var scope = scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var persisted = await db.AgentRunEvents.AsNoTracking()
                    .Where(e => e.RunId == runId && e.Seq > lastYieldedSeq)
                    .OrderBy(e => e.Seq)
                    .Select(e => new AgentRunEventEnvelope(e.Seq, e.EventType, e.PayloadJson, e.CreatedAtUtc))
                    .ToListAsync(ct);

                foreach (var evt in persisted)
                {
                    lastYieldedSeq = evt.Seq;
                    yield return evt;
                }
            }

            if (liveChannel is null)
            {
                // Run already finished before subscription; check if any trailing events landed during replay.
                if (!AgentBackgroundRunStatuses.IsTerminal(run.Status))
                {
                    using var scope = scopeFactory.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                    var trailing = await db.AgentRunEvents.AsNoTracking()
                        .Where(e => e.RunId == runId && e.Seq > lastYieldedSeq)
                        .OrderBy(e => e.Seq)
                        .Select(e => new AgentRunEventEnvelope(e.Seq, e.EventType, e.PayloadJson, e.CreatedAtUtc))
                        .ToListAsync(ct);

                    foreach (var evt in trailing)
                    {
                        lastYieldedSeq = evt.Seq;
                        yield return evt;
                    }
                }

                yield break;
            }

            // Phase 2: Tail live broadcast deduplicating by monotonic Seq
            await foreach (var evt in liveChannel.Reader.ReadAllAsync(ct))
            {
                if (evt.Seq <= lastYieldedSeq)
                {
                    continue;
                }

                lastYieldedSeq = evt.Seq;
                yield return evt;
            }
        }
        finally
        {
            if (subscriberId.HasValue && _activeRuns.TryGetValue(runId, out var current))
            {
                current.RemoveSubscriber(subscriberId.Value);
            }
        }
    }

    private async Task<AgentBackgroundRunRecord> LoadAuthorizedRunAsync(Guid userId, Guid runId, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var authScope = scope.ServiceProvider.GetRequiredService<IAuthorizationScopeService>();
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);

        var run = await db.AgentBackgroundRuns.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == runId, ct)
            ?? throw ApiException.NotFound("AGENT_RUN_NOT_FOUND", "后台运行记录不存在或无权访问");

        if (run.UserId != userId && !actor.PermissionCodes.Contains(AgentsModule.Manage))
        {
            throw ApiException.NotFound("AGENT_RUN_NOT_FOUND", "后台运行记录不存在或无权访问");
        }

        return run;
    }

    private static async Task EnsureNoActiveSessionRunAsync(AppDbContext db, Guid sessionId, CancellationToken ct)
    {
        var hasActive = await db.AgentBackgroundRuns.AsNoTracking()
            .AnyAsync(r => r.SessionId == sessionId
                && (r.Status == AgentBackgroundRunStatuses.Queued || r.Status == AgentBackgroundRunStatuses.Running), ct);
        if (hasActive)
        {
            throw ApiException.Conflict("AGENT_RUN_ALREADY_ACTIVE", "当前会话已有正在执行中的后台运行，请等待完成或先取消后再发消息。");
        }
    }

    private async Task<AgentBackgroundRunRecord> CreateRunRecordAsync(
        AppDbContext db,
        string runKind,
        Guid? sessionId,
        Guid? workflowRunId,
        Guid userId,
        string userDisplayName,
        string agentName,
        string traceId,
        CancellationToken ct)
    {
        var utcNow = clock.GetUtcNow().UtcDateTime;
        var record = new AgentBackgroundRunRecord
        {
            Id = Guid.CreateVersion7(),
            RunKind = runKind,
            SessionId = sessionId,
            WorkflowRunId = workflowRunId,
            UserId = userId,
            UserDisplayName = userDisplayName,
            AgentName = agentName,
            Status = AgentBackgroundRunStatuses.Queued,
            LastEventSeq = 0,
            TraceId = traceId,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            RowVersion = Guid.NewGuid()
        };

        db.AgentBackgroundRuns.Add(record);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (sessionId.HasValue
            && (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation }
                || ex.InnerException?.Message.Contains("UNIQUE constraint failed", StringComparison.OrdinalIgnoreCase) == true))
        {
            db.ChangeTracker.Clear();
            throw ApiException.Conflict("AGENT_RUN_ALREADY_ACTIVE", "当前会话已有正在执行中的后台运行，请等待完成或先取消后再发消息。");
        }
        return record;
    }

    private void LaunchDetachedRun(
        AgentBackgroundRunRecord runRecord,
        Func<AgentBackgroundRunEmitter, ActiveRunState, CancellationToken, Task<string>> runner)
    {
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(_shutdownCts.Token);
        var state = new ActiveRunState(runRecord.Id, linkedCts);
        _activeRuns[runRecord.Id] = state;

        _ = Task.Run(async () =>
        {
            var emitter = new AgentBackgroundRunEmitter(
                runRecord.Id,
                state,
                scopeFactory,
                clock);
            state.Emitter = emitter;

            var finalStatus = AgentBackgroundRunStatuses.Completed;
            string? errorCode = null;
            string? errorMessage = null;

            try
            {
                await MarkRunningAsync(runRecord.Id, linkedCts.Token);
                finalStatus = await runner(emitter, state, linkedCts.Token);
                await emitter.FlushAsync(CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                finalStatus = _shutdownCts.IsCancellationRequested
                    ? AgentBackgroundRunStatuses.Failed
                    : AgentBackgroundRunStatuses.Cancelled;
                errorCode = _shutdownCts.IsCancellationRequested ? "AGENT_RUN_INTERRUPTED_BY_RESTART" : "AGENT_RUN_CANCELLED";
                errorMessage = _shutdownCts.IsCancellationRequested ? "服务停止导致后台运行中断" : "用户已取消后台运行";
                await emitter.FlushAsync(CancellationToken.None);
                if (!state.HasPublishedCancelledEvent)
                {
                    await emitter.PublishDirectAsync("run_cancelled", new { runId = runRecord.Id, reason = errorMessage }, CancellationToken.None);
                }
            }
            catch (ApiException ex)
            {
                finalStatus = AgentBackgroundRunStatuses.Failed;
                errorCode = ex.Code;
                errorMessage = ex.Title;
                await emitter.FlushAsync(CancellationToken.None);
                await emitter.PublishDirectAsync("error", new { code = ex.Code, message = ex.Title, traceId = runRecord.TraceId }, CancellationToken.None);
            }
            catch (Exception ex)
            {
                LogBackgroundRunFailed(logger, ex, runRecord.Id, runRecord.TraceId);
                finalStatus = AgentBackgroundRunStatuses.Failed;
                errorCode = "AGENT_UPSTREAM_ERROR";
                errorMessage = "模型服务调用失败，请检查模型配置或稍后重试";
                await emitter.FlushAsync(CancellationToken.None);
                await emitter.PublishDirectAsync("error", new { code = errorCode, message = errorMessage, traceId = runRecord.TraceId }, CancellationToken.None);
            }
            finally
            {
                state.InjectionBridge.Close();
                try
                {
                    await FinalizeRunAsync(runRecord.Id, finalStatus, state.CurrentSeq, errorCode, errorMessage);
                }
                catch (Exception ex)
                {
                    LogFinalizeRunFailed(logger, ex, runRecord.Id);
                }

                state.CompleteAllSubscribers();
                _activeRuns.TryRemove(runRecord.Id, out _);
                linkedCts.Dispose();
            }
        });
    }

    private async Task MarkRunningAsync(Guid runId, CancellationToken ct)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entity = await db.AgentBackgroundRuns.FirstOrDefaultAsync(r => r.Id == runId, ct);
        if (entity is null)
        {
            return;
        }

        var utcNow = clock.GetUtcNow().UtcDateTime;
        entity.Status = AgentBackgroundRunStatuses.Running;
        entity.StartedAtUtc = utcNow;
        entity.UpdatedAtUtc = utcNow;
        await db.SaveChangesAsync(ct);
    }

    private async Task FinalizeRunAsync(
        Guid runId,
        string finalStatus,
        int lastSeq,
        string? errorCode,
        string? errorMessage)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var entity = await db.AgentBackgroundRuns.FirstOrDefaultAsync(r => r.Id == runId, CancellationToken.None);
        if (entity is null)
        {
            return;
        }

        var utcNow = clock.GetUtcNow().UtcDateTime;
        entity.Status = finalStatus;
        entity.LastEventSeq = Math.Max(entity.LastEventSeq, lastSeq);
        entity.ErrorCode = errorCode;
        entity.ErrorMessage = errorMessage;
        entity.UpdatedAtUtc = utcNow;
        if (AgentBackgroundRunStatuses.IsTerminal(finalStatus))
        {
            entity.CompletedAtUtc = utcNow;
        }

        await db.SaveChangesAsync(CancellationToken.None);
    }

    internal static AgentBackgroundRunDto MapDto(AgentBackgroundRunRecord r) => new(
        Id: r.Id,
        RunKind: r.RunKind,
        SessionId: r.SessionId,
        WorkflowRunId: r.WorkflowRunId,
        UserId: r.UserId,
        UserDisplayName: r.UserDisplayName,
        AgentName: r.AgentName,
        Status: r.Status,
        LastEventSeq: r.LastEventSeq,
        ErrorCode: r.ErrorCode,
        ErrorMessage: r.ErrorMessage,
        TraceId: r.TraceId,
        CreatedAtUtc: r.CreatedAtUtc,
        StartedAtUtc: r.StartedAtUtc,
        CompletedAtUtc: r.CompletedAtUtc,
        UpdatedAtUtc: r.UpdatedAtUtc,
        RowVersion: r.RowVersion.ToString("D"));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _shutdownCts.Cancel();
            _shutdownCts.Dispose();
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Marked {BackgroundCount} orphaned background runs and {WorkflowCount} workflow runs as interrupted after host restart.")]
    private static partial void LogOrphanedRunsRecovered(ILogger logger, int backgroundCount, int workflowCount);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped orphaned run recovery during startup.")]
    private static partial void LogStartupRecoverySkipped(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Error, Message = "Background agent run {RunId} failed (TraceId: {TraceId}).")]
    private static partial void LogBackgroundRunFailed(ILogger logger, Exception ex, Guid runId, string traceId);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to finalize background agent run {RunId}.")]
    private static partial void LogFinalizeRunFailed(ILogger logger, Exception ex, Guid runId);

    internal sealed class ActiveRunState(Guid runId, CancellationTokenSource cts)
    {
        private readonly ConcurrentDictionary<Guid, Channel<AgentRunEventEnvelope>> _subscribers = new();
        private int _seq;

        public Guid RunId { get; } = runId;
        public AgentRuntimeService.RunInjectionBridge InjectionBridge { get; } = new();
        public AgentBackgroundRunEmitter? Emitter { get; set; }
        public bool HasPublishedCancelledEvent { get; set; }
        public int CurrentSeq => Volatile.Read(ref _seq);

        public int NextSeq() => Interlocked.Increment(ref _seq);

        public (Guid Id, Channel<AgentRunEventEnvelope> Channel) AddSubscriber()
        {
            var id = Guid.NewGuid();
            var channel = Channel.CreateUnbounded<AgentRunEventEnvelope>(new UnboundedChannelOptions
            {
                SingleReader = true,
                SingleWriter = false
            });
            _subscribers[id] = channel;
            return (id, channel);
        }

        public void RemoveSubscriber(Guid id)
        {
            if (_subscribers.TryRemove(id, out var ch))
            {
                ch.Writer.TryComplete();
            }
        }

        public void Broadcast(AgentRunEventEnvelope envelope)
        {
            foreach (var (_, ch) in _subscribers)
            {
                ch.Writer.TryWrite(envelope);
            }
        }

        public void CompleteAllSubscribers()
        {
            foreach (var (id, ch) in _subscribers)
            {
                ch.Writer.TryComplete();
                _subscribers.TryRemove(id, out _);
            }
        }

        public void Cancel()
        {
            try
            {
                cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    internal sealed class AgentBackgroundRunEmitter(
        Guid runId,
        ActiveRunState state,
        IServiceScopeFactory scopeFactory,
        TimeProvider clock)
    {
        private string? _bufferedDeltaType;
        private readonly StringBuilder _deltaBuffer = new();
        private DateTime _lastFlushUtc = clock.GetUtcNow().UtcDateTime;

        public async Task PublishAsync(string eventType, object payload, CancellationToken ct)
        {
            // Coalesce high-frequency text_delta / reasoning_delta BEFORE assigning Seq
            // so DB rows and live subscribers always share identical monotonic sequence numbers.
            if (eventType is "text_delta" or "reasoning_delta" && TryExtractDelta(payload, out var deltaText))
            {
                if (_bufferedDeltaType is not null && !string.Equals(_bufferedDeltaType, eventType, StringComparison.Ordinal))
                {
                    await FlushAsync(ct);
                }

                _bufferedDeltaType = eventType;
                _deltaBuffer.Append(deltaText);

                var now = clock.GetUtcNow().UtcDateTime;
                if (_deltaBuffer.Length >= DeltaCoalesceChars || (now - _lastFlushUtc) >= DeltaCoalesceInterval)
                {
                    await FlushAsync(ct);
                }

                return;
            }

            await FlushAsync(ct);
            await PublishDirectAsync(eventType, payload, ct);
        }

        public async Task FlushAsync(CancellationToken ct)
        {
            if (_bufferedDeltaType is null || _deltaBuffer.Length == 0)
            {
                _bufferedDeltaType = null;
                _deltaBuffer.Clear();
                return;
            }

            var type = _bufferedDeltaType;
            var mergedDelta = _deltaBuffer.ToString();
            _bufferedDeltaType = null;
            _deltaBuffer.Clear();
            _lastFlushUtc = clock.GetUtcNow().UtcDateTime;

            await PublishDirectAsync(type, new { delta = mergedDelta }, ct);
        }

        public async Task PublishDirectAsync(string eventType, object payload, CancellationToken ct)
        {
            var seq = state.NextSeq();
            var utcNow = clock.GetUtcNow().UtcDateTime;
            var payloadJson = JsonSerializer.Serialize(payload, SseJsonOptions);
            var envelope = new AgentRunEventEnvelope(seq, eventType, payloadJson, utcNow);

            using (var scope = scopeFactory.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                db.AgentRunEvents.Add(new AgentRunEventRecord
                {
                    RunId = runId,
                    Seq = seq,
                    EventType = eventType,
                    PayloadJson = payloadJson,
                    CreatedAtUtc = utcNow
                });
                await db.SaveChangesAsync(ct);
            }

            state.Broadcast(envelope);
        }

        private static bool TryExtractDelta(object payload, out string delta)
        {
            if (payload is null)
            {
                delta = string.Empty;
                return false;
            }

            var prop = payload.GetType().GetProperty("delta") ?? payload.GetType().GetProperty("Delta");
            if (prop?.GetValue(payload) is string s)
            {
                delta = s;
                return true;
            }

            delta = string.Empty;
            return false;
        }
    }
}
