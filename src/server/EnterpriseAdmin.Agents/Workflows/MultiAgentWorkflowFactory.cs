using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Agents.Workflows;

public static class MultiAgentWorkflowPatterns
{
    public const string Sequential = "Sequential";
    public const string Concurrent = "Concurrent";
    public const string Handoff = "Handoff";
    public const string GroupChat = "GroupChat";
    public const string Magentic = "Magentic";
    public const string WriterCritic = "WriterCritic";

    public static bool IsValid(string? pattern) =>
        string.Equals(pattern, Sequential, StringComparison.Ordinal)
        || string.Equals(pattern, Concurrent, StringComparison.Ordinal)
        || string.Equals(pattern, Handoff, StringComparison.Ordinal)
        || string.Equals(pattern, GroupChat, StringComparison.Ordinal)
        || string.Equals(pattern, Magentic, StringComparison.Ordinal)
        || string.Equals(pattern, WriterCritic, StringComparison.Ordinal);
}

public sealed record WorkflowNodeSpec(
    string NodeId,
    string AgentSlug,
    string DisplayName,
    string? InstructionOverride = null,
    bool RequireApprovalBefore = false,
    string? ApprovalPrompt = null,
    Guid? ProviderId = null,
    string? Model = null,
    string? ReasoningEffort = null);

public sealed record WorkflowEdgeSpec(
    string FromNodeId,
    string ToNodeId,
    string? ConditionLabel = null);

public sealed record WorkflowStageApprovalRequest(
    string GateNodeId,
    string TargetNodeId,
    string TargetDisplayName,
    string Prompt,
    string PreviousSummary);

public sealed record WorkflowStageApprovalResponse(
    bool Approved,
    string? Reason = null);

public sealed record WriterCriticReviewPayload(
    int Iteration,
    bool Approved,
    int Score,
    string Feedback,
    string DraftContent);

public sealed class WriterCriticReviewEvent(WriterCriticReviewPayload review) : WorkflowEvent(review)
{
    public WriterCriticReviewPayload Review { get; } = review;
}

/// <summary>
/// Native JSON Schema structured output contract for the Critic agent in WriterCritic workflows,
/// aligned with official Agent Framework 07_WriterCriticWorkflow.
/// </summary>
[Description("Structured review decision from the Critic agent including approval verdict, 0-100 score, and actionable revision feedback.")]
public sealed class WriterCriticDecisionSchema
{
    [JsonPropertyName("approved")]
    [Description("Set to true only when the draft is accurate, complete, well-structured, and ready to publish (score >= 85); otherwise false.")]
    public bool Approved { get; set; }

    [JsonPropertyName("score")]
    [Description("Quality score from 0 to 100.")]
    public int Score { get; set; }

    [JsonPropertyName("feedback")]
    [Description("Specific actionable revision instructions if approved is false, or a brief approval summary if approved is true.")]
    public string Feedback { get; set; } = string.Empty;
}

/// <summary>
/// Builds GA Microsoft.Agents.AI.Workflows graphs across Sequential, Concurrent, Handoff, GroupChat,
/// Magentic (Autonomous Task &amp; Progress Ledgers), and WriterCritic (Iterative Conditional Refinement) patterns,
/// with deterministic ExecutorIds, optional RequestPort human-in-the-loop gates, and ChatProtocol compatibility for Workflow.AsAIAgent().
/// </summary>
public static class MultiAgentWorkflowFactory
{
    public static JsonSerializerOptions CreateCheckpointJsonOptions()
    {
        var opts = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        return opts;
    }

    public static ChatResponseFormat CreateCriticResponseFormat() =>
        ChatResponseFormat.ForJsonSchema<WriterCriticDecisionSchema>(
            schemaName: "writer_critic_decision",
            schemaDescription: "Structured review decision with approved boolean, integer score (0-100), and feedback string.");

    public static Workflow BuildWorkflow(
        string workflowName,
        string pattern,
        IReadOnlyList<(WorkflowNodeSpec Spec, AIAgent Agent)> nodes,
        IReadOnlyList<WorkflowEdgeSpec>? edges = null,
        int maxIterations = 6,
        bool requirePlanSignoff = false,
        int maxStalls = 3,
        string? responseLocale = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workflowName);
        ArgumentNullException.ThrowIfNull(nodes);
        if (nodes.Count == 0)
        {
            throw new ArgumentException("At least one agent node is required.", nameof(nodes));
        }

        return pattern switch
        {
            MultiAgentWorkflowPatterns.Sequential => BuildSequentialWithOptionalGates(workflowName, nodes),
            MultiAgentWorkflowPatterns.Concurrent => AgentWorkflowBuilder.BuildConcurrent(
                workflowName: workflowName,
                agents: nodes.Select(n => n.Agent)),
            MultiAgentWorkflowPatterns.Handoff => BuildHandoff(workflowName, nodes, edges),
            MultiAgentWorkflowPatterns.GroupChat => AgentWorkflowBuilder
                .CreateGroupChatBuilderWith(agents => new RoundRobinGroupChatManager(agents)
                {
                    MaximumIterationCount = Math.Clamp(maxIterations, 1, 20)
                })
                .AddParticipants(nodes.Select(n => n.Agent))
                .WithName(workflowName)
                .Build(),
            MultiAgentWorkflowPatterns.Magentic => BuildMagentic(
                workflowName,
                nodes,
                maxIterations,
                requirePlanSignoff,
                maxStalls,
                responseLocale),
            MultiAgentWorkflowPatterns.WriterCritic => BuildWriterCritic(
                workflowName,
                nodes,
                maxIterations),
            _ => throw new ArgumentOutOfRangeException(nameof(pattern), pattern, "Unsupported workflow pattern.")
        };
    }

    private static Workflow BuildMagentic(
        string workflowName,
        IReadOnlyList<(WorkflowNodeSpec Spec, AIAgent Agent)> nodes,
        int maxRounds,
        bool requirePlanSignoff,
        int maxStalls,
        string? responseLocale)
    {
        if (nodes.Count < 2)
        {
            throw new ArgumentException("Magentic orchestration requires at least 2 nodes: Node[0] as Manager and Node[1..] as Specialists.", nameof(nodes));
        }

        var managerAgent = nodes[0].Agent;
        var specialists = nodes.Skip(1).Select(n => n.Agent).ToList();
        var isEnglish = !string.IsNullOrWhiteSpace(responseLocale)
            && responseLocale.StartsWith("en", StringComparison.OrdinalIgnoreCase);

#pragma warning disable MAAI001
        var builder = new MagenticWorkflowBuilder(managerAgent)
            .AddParticipants(specialists)
            .WithName(workflowName)
            .WithResponseLanguage(isEnglish ? "English" : "Chinese")
            .RequirePlanSignoff(requirePlanSignoff)
            .WithMaxRounds(Math.Clamp(maxRounds, 2, 20))
            .WithMaxStalls(Math.Clamp(maxStalls, 1, 6))
            .WithMaxResets(2);

        if (!isEnglish)
        {
            builder.WithPromptOverrides(new MagenticPromptOverrides
            {
                TaskLedgerFactsPrompt =
                    "请针对以下企业运维/业务调查任务整理已知事实清单（区分已核实事实、需查证项、推测项与待推导项）：\n{task}",
                TaskLedgerPlanPrompt =
                    "基于以下参与专家团队，制定分步骤、可验证的调查与协作执行计划（优先只读核查实时证据，严禁凭空编造数据）：\n{team}",
                FinalAnswerPrompt =
                    "请综合上述所有专家已核实的实时证据与排查过程，以清晰结构化的中文报告回答以下原始任务：\n{task}"
            });
        }

        return builder.Build();
#pragma warning restore MAAI001
    }

    private static Workflow BuildWriterCritic(
        string workflowName,
        IReadOnlyList<(WorkflowNodeSpec Spec, AIAgent Agent)> nodes,
        int maxIterations)
    {
        if (nodes.Count < 2)
        {
            throw new ArgumentException("WriterCritic orchestration requires at least 2 nodes: Writer and Critic (plus optional Summary).", nameof(nodes));
        }

        var clampedMax = Math.Clamp(maxIterations, 1, 6);
        var writerNode = nodes[0];
        var criticNode = nodes[1];
        var summaryNode = nodes.Count >= 3 ? nodes[2] : ((WorkflowNodeSpec Spec, AIAgent Agent)?)null;

        var writerExec = new WriterIterativeExecutor(writerNode.Spec.NodeId, writerNode.Agent);
        var criticExec = new CriticIterativeExecutor(criticNode.Spec.NodeId, criticNode.Agent, clampedMax);
        var finalExec = new WriterCriticFinalExecutor(
            summaryNode?.Spec.NodeId ?? "wf-writer-critic-output",
            summaryNode?.Agent);

        return new WorkflowBuilder(writerExec)
            .WithName(workflowName)
            .WithOpenTelemetry()
            .AddEdge(writerExec, criticExec)
            .AddSwitch(criticExec, sw => sw
                .AddCase<WriterCriticDecisionState>(d => d?.Approved == true, finalExec)
                .AddCase<WriterCriticDecisionState>(d => d?.Approved == false, writerExec))
            .WithOutputFrom(finalExec)
            .Build();
    }

    private static Workflow BuildSequentialWithOptionalGates(
        string workflowName,
        IReadOnlyList<(WorkflowNodeSpec Spec, AIAgent Agent)> nodes)
    {
        var hasStageGate = nodes.Skip(1).Any(n => n.Spec.RequireApprovalBefore);
        if (!hasStageGate)
        {
            return AgentWorkflowBuilder.BuildSequential(
                workflowName: workflowName,
                agents: nodes.Select(n => n.Agent));
        }

        var entry = new ChatForwardingExecutor("wf-entry");
        var builder = new WorkflowBuilder(entry)
            .WithName(workflowName)
            .WithOpenTelemetry();
        ExecutorBinding previous = entry;

        for (var i = 0; i < nodes.Count; i++)
        {
            var (spec, agent) = nodes[i];
            if (i > 0 && spec.RequireApprovalBefore)
            {
                var gateId = $"gate_{spec.NodeId}";
                var portId = $"port_{spec.NodeId}";
                var gatePort = RequestPort.Create<WorkflowStageApprovalRequest, WorkflowStageApprovalResponse>(portId);
                var gateExec = new StageApprovalGateExecutor(
                    gateId,
                    spec.NodeId,
                    spec.DisplayName,
                    spec.ApprovalPrompt ?? $"是否批准进入下一阶段「{spec.DisplayName}」？");

                builder.AddEdge(previous, gateExec);
                builder.AddEdge(gateExec, gatePort);
                builder.AddEdge(gatePort, gateExec);
                builder.AddEdge(gateExec, agent);
                builder.WithOutputFrom(gateExec);
                previous = agent;
            }
            else
            {
                builder.AddEdge(previous, agent);
                previous = agent;
            }
        }

        var outputCollector = new WorkflowFinalOutputExecutor("wf-output");
        builder.AddEdge(previous, outputCollector);
        builder.WithOutputFrom(outputCollector);
        return builder.Build();
    }

    private static Workflow BuildHandoff(
        string workflowName,
        IReadOnlyList<(WorkflowNodeSpec Spec, AIAgent Agent)> nodes,
        IReadOnlyList<WorkflowEdgeSpec>? edges)
    {
        var initial = nodes[0].Agent;
        var handoff = AgentWorkflowBuilder
            .CreateHandoffBuilderWith(initial)
            .WithName(workflowName)
            .EnableReturnToPrevious();

        if (nodes.Count == 1)
        {
            return handoff.Build();
        }

        var byId = nodes.ToDictionary(n => n.Spec.NodeId, n => n.Agent, StringComparer.Ordinal);
        if (edges is { Count: > 0 })
        {
            var addedPairs = new HashSet<(string From, string To)>();
            foreach (var edge in edges)
            {
                if (!byId.ContainsKey(edge.FromNodeId)
                    || !byId.ContainsKey(edge.ToNodeId)
                    || string.Equals(edge.FromNodeId, edge.ToNodeId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (addedPairs.Add((edge.FromNodeId, edge.ToNodeId)))
                {
                    var reason = string.IsNullOrWhiteSpace(edge.ConditionLabel)
                        ? null
                        : edge.ConditionLabel.Trim();
                    handoff.WithHandoff(byId[edge.FromNodeId], byId[edge.ToNodeId], handoffReason: reason);
                }
            }

            if (addedPairs.Count > 0)
            {
                return handoff.Build();
            }
        }

        var specialists = nodes.Skip(1).Select(n => n.Agent).ToList();
        handoff.WithHandoffs(initial, specialists);
        handoff.WithHandoffs(specialists, initial);
        return handoff.Build();
    }
}

public sealed class WriterCriticFlowState
{
    public int Iteration { get; set; } = 1;
    public string OriginalTask { get; set; } = string.Empty;
}

public sealed class WriterCriticDecisionState
{
    [JsonPropertyName("approved")]
    public bool Approved { get; set; }

    [JsonPropertyName("score")]
    public int Score { get; set; } = 80;

    [JsonPropertyName("feedback")]
    public string Feedback { get; set; } = string.Empty;

    public string OriginalTask { get; set; } = string.Empty;

    public string DraftContent { get; set; } = string.Empty;

    public int Iteration { get; set; } = 1;
}

internal static class WriterCriticStateStorage
{
    private const string Scope = "WriterCriticFlowScope";
    private const string Key = "state";

    public static async ValueTask<WriterCriticFlowState> ReadAsync(IWorkflowContext context, CancellationToken ct)
    {
        var state = await context.ReadStateAsync<WriterCriticFlowState>(Key, scopeName: Scope, cancellationToken: ct).ConfigureAwait(false);
        return state ?? new WriterCriticFlowState();
    }

    public static ValueTask SaveAsync(IWorkflowContext context, WriterCriticFlowState state, CancellationToken ct) =>
        context.QueueStateUpdateAsync(Key, state, scopeName: Scope, cancellationToken: ct);
}

[SendsMessage(typeof(ChatMessage))]
internal sealed class WriterIterativeExecutor(string id, AIAgent agent) : Executor(id), IResettableExecutor
{
    private const string BufferedInputKey = "WriterBufferedInput";
    private readonly List<ChatMessage> _buffered = [];

    protected override ProtocolBuilder ConfigureProtocol(ProtocolBuilder protocolBuilder) =>
        protocolBuilder
            .ConfigureRoutes(routes => routes
                .AddHandler<List<ChatMessage>>(HandleMessagesAsync)
                .AddHandler<IEnumerable<ChatMessage>>(HandleEnumerableMessagesAsync)
                .AddHandler<ChatMessage>(HandleSingleMessageAsync)
                .AddHandler<TurnToken>(HandleTurnTokenAsync)
                .AddHandler<WriterCriticDecisionState>(HandleRevisionAsync))
            .SendsMessage<ChatMessage>();

    private ValueTask HandleMessagesAsync(List<ChatMessage> messages, IWorkflowContext context, CancellationToken ct)
    {
        _buffered.AddRange(messages);
        return ValueTask.CompletedTask;
    }

    private ValueTask HandleEnumerableMessagesAsync(IEnumerable<ChatMessage> messages, IWorkflowContext context, CancellationToken ct)
    {
        _buffered.AddRange(messages);
        return ValueTask.CompletedTask;
    }

    private ValueTask HandleSingleMessageAsync(ChatMessage message, IWorkflowContext context, CancellationToken ct)
    {
        _buffered.Add(message);
        return ValueTask.CompletedTask;
    }

    private async ValueTask HandleTurnTokenAsync(TurnToken token, IWorkflowContext context, CancellationToken ct)
    {
        var userMsg = _buffered.LastOrDefault(m => m.Role == ChatRole.User && !string.IsNullOrWhiteSpace(m.Text))
            ?? _buffered.LastOrDefault(m => !string.IsNullOrWhiteSpace(m.Text))
            ?? new ChatMessage(ChatRole.User, "请输出分析方案。");
        _buffered.Clear();

        var state = await WriterCriticStateStorage.ReadAsync(context, ct).ConfigureAwait(false);
        state.Iteration = 1;
        state.OriginalTask = userMsg.Text ?? string.Empty;
        await WriterCriticStateStorage.SaveAsync(context, state, ct).ConfigureAwait(false);

        var draft = await InvokeAgentStreamingAsync(userMsg, context, ct).ConfigureAwait(false);
        await context.SendMessageAsync(new ChatMessage(ChatRole.User, draft), ct).ConfigureAwait(false);
    }

    private async ValueTask HandleRevisionAsync(WriterCriticDecisionState decision, IWorkflowContext context, CancellationToken ct)
    {
        var state = await WriterCriticStateStorage.ReadAsync(context, ct).ConfigureAwait(false);
        var prompt = string.Create(
            CultureInfo.InvariantCulture,
            $"""
            【第 {state.Iteration} 轮修订要求】
            原始任务：
            {state.OriginalTask}

            评审专家打回意见（得分 {decision.Score}/100）：
            {decision.Feedback}

            上一版草稿：
            {decision.DraftContent}

            请逐项落实评审意见，输出完整、可直接交付的修订后方案。
            """);

        var revised = await InvokeAgentStreamingAsync(new ChatMessage(ChatRole.User, prompt), context, ct).ConfigureAwait(false);
        await context.SendMessageAsync(new ChatMessage(ChatRole.User, revised), ct).ConfigureAwait(false);
    }

    private async Task<string> InvokeAgentStreamingAsync(ChatMessage input, IWorkflowContext context, CancellationToken ct)
    {
        var sb = new StringBuilder();
        await foreach (var update in agent.RunStreamingAsync(input, cancellationToken: ct).ConfigureAwait(false))
        {
            if (!string.IsNullOrEmpty(update.Text))
            {
                sb.Append(update.Text);
            }

            await context.AddEventAsync(new AgentResponseUpdateEvent(Id, update), ct).ConfigureAwait(false);
        }

        return sb.ToString().Trim();
    }

    protected override ValueTask OnCheckpointingAsync(IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var serialized = _buffered.Select(m => new SerializedSimpleMessage(m.Role.Value, m.Text ?? string.Empty)).ToList();
        return context.QueueStateUpdateAsync(BufferedInputKey, serialized, cancellationToken);
    }

    protected override async ValueTask OnCheckpointRestoredAsync(IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var restored = await context.ReadStateAsync<List<SerializedSimpleMessage>>(BufferedInputKey, cancellationToken).ConfigureAwait(false);
        _buffered.Clear();
        if (restored is not null)
        {
            _buffered.AddRange(restored.Select(m => new ChatMessage(new ChatRole(m.Role), m.Text)));
        }
    }

    public ValueTask ResetAsync()
    {
        _buffered.Clear();
        return ValueTask.CompletedTask;
    }

    private sealed record SerializedSimpleMessage(string Role, string Text);
}

[SendsMessage(typeof(WriterCriticDecisionState))]
internal sealed class CriticIterativeExecutor(string id, AIAgent agent, int maxIterations)
    : Executor<ChatMessage, WriterCriticDecisionState>(id), IResettableExecutor
{
    public override async ValueTask<WriterCriticDecisionState> HandleAsync(
        ChatMessage message,
        IWorkflowContext context,
        CancellationToken cancellationToken = default)
    {
        var state = await WriterCriticStateStorage.ReadAsync(context, cancellationToken).ConfigureAwait(false);
        var draftText = message.Text ?? string.Empty;

        var reviewPrompt = string.Create(
            CultureInfo.InvariantCulture,
            $$"""
            请严格评审以下候选方案（当前第 {{state.Iteration}}/{{maxIterations}} 轮）。
            原始用户需求：
            {{state.OriginalTask}}

            待评审草稿：
            {{draftText}}

            请仅输出一个合法 JSON 对象（不要附加 Markdown 代码块包裹），结构如下：
            {"approved": true或false, "score": 0到100整数, "feedback": "若未通过请列出具体可执行的修订意见；若通过请简述评审结论"}
            只有当方案事实依据充分、结构清晰、满足需求且无明显疏漏（score >= 85）时才将 approved 设为 true。
            """);

        var updates = new List<AgentResponseUpdate>();
        await foreach (var update in agent.RunStreamingAsync(new ChatMessage(ChatRole.User, reviewPrompt), cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            updates.Add(update);
            // Forward tool/usage telemetry without flooding raw critic JSON into the prose text stream;
            // structured review results are emitted via WriterCriticReviewEvent below.
            var nonText = update.Contents.Where(c => c is not TextContent).ToList();
            if (nonText.Count > 0)
            {
                var telemetryUpdate = new AgentResponseUpdate(update.Role ?? ChatRole.Assistant, nonText)
                {
                    MessageId = update.MessageId,
                    ResponseId = update.ResponseId,
                    AuthorName = update.AuthorName
                };
                await context.AddEventAsync(new AgentResponseUpdateEvent(Id, telemetryUpdate), cancellationToken).ConfigureAwait(false);
            }
        }

        var response = updates.ToAgentResponse();
        var parsed = ParseDecision(response.Text);
        var currentIteration = state.Iteration;

        if (!parsed.Approved && state.Iteration >= maxIterations)
        {
            parsed.Approved = true;
            parsed.Feedback = string.IsNullOrWhiteSpace(parsed.Feedback)
                ? $"已达到最大迭代上限（{maxIterations} 轮），输出当前最优版本。"
                : $"{parsed.Feedback}（已达最大迭代上限 {maxIterations} 轮，自动定稿）";
        }
        else if (!parsed.Approved)
        {
            state.Iteration++;
            await WriterCriticStateStorage.SaveAsync(context, state, cancellationToken).ConfigureAwait(false);
        }

        parsed.Iteration = currentIteration;
        parsed.OriginalTask = state.OriginalTask;
        parsed.DraftContent = draftText;

        await context.AddEventAsync(
            new WriterCriticReviewEvent(new WriterCriticReviewPayload(
                Iteration: currentIteration,
                Approved: parsed.Approved,
                Score: parsed.Score,
                Feedback: parsed.Feedback,
                DraftContent: draftText)),
            cancellationToken).ConfigureAwait(false);

        return parsed;
    }

    private static WriterCriticDecisionState ParseDecision(string rawText)
    {
        var trimmed = rawText.Trim();
        var start = trimmed.IndexOf('{');
        var end = trimmed.LastIndexOf('}');
        if (start >= 0 && end > start)
        {
            var jsonSlice = trimmed[start..(end + 1)];
            try
            {
                var parsed = JsonSerializer.Deserialize<WriterCriticDecisionState>(jsonSlice, JsonSerializerOptions.Web);
                if (parsed is not null)
                {
                    parsed.Score = Math.Clamp(parsed.Score, 0, 100);
                    return parsed;
                }
            }
            catch (JsonException)
            {
                // Fall back to heuristic keyword check below when an upstream model returns non-strict JSON.
            }
        }

        var approved = trimmed.Contains("\"approved\":true", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("\"approved\": true", StringComparison.OrdinalIgnoreCase);
        return new WriterCriticDecisionState
        {
            Approved = approved,
            Score = approved ? 90 : 70,
            Feedback = trimmed.Length > 600 ? trimmed[..600] : trimmed
        };
    }

    public ValueTask ResetAsync() => ValueTask.CompletedTask;
}

[YieldsOutput(typeof(List<ChatMessage>))]
internal sealed class WriterCriticFinalExecutor(string id, AIAgent? summaryAgent)
    : Executor<WriterCriticDecisionState>(id), IResettableExecutor
{
    public override async ValueTask HandleAsync(
        WriterCriticDecisionState decision,
        IWorkflowContext context,
        CancellationToken cancellationToken = default)
    {
        string finalMarkdown;
        if (summaryAgent is not null)
        {
            var prompt = string.Create(
                CultureInfo.InvariantCulture,
                $"""
                请将以下已通过评审的方案整理为最终交付回复（共经历 {decision.Iteration} 轮评审，得分 {decision.Score}/100）：

                {decision.DraftContent}
                """);
            var sb = new StringBuilder();
            await foreach (var update in summaryAgent.RunStreamingAsync(new ChatMessage(ChatRole.User, prompt), cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                if (!string.IsNullOrEmpty(update.Text))
                {
                    sb.Append(update.Text);
                }

                await context.AddEventAsync(new AgentResponseUpdateEvent(Id, update), cancellationToken).ConfigureAwait(false);
            }

            finalMarkdown = sb.ToString().Trim();
        }
        else
        {
            finalMarkdown = decision.DraftContent;
        }

        await context.YieldOutputAsync(
            new List<ChatMessage> { new(ChatRole.Assistant, finalMarkdown) },
            cancellationToken).ConfigureAwait(false);
    }

    public ValueTask ResetAsync() => ValueTask.CompletedTask;
}

[SendsMessage(typeof(WorkflowStageApprovalRequest))]
[SendsMessage(typeof(List<ChatMessage>))]
[SendsMessage(typeof(TurnToken))]
[YieldsOutput(typeof(List<ChatMessage>))]
internal sealed class StageApprovalGateExecutor(
    string id,
    string targetNodeId,
    string targetDisplayName,
    string approvalPrompt) : Executor(id), IResettableExecutor
{
    private const string BufferedMessagesKey = "BufferedMessages";
    private List<ChatMessage> _buffered = [];

    protected override ProtocolBuilder ConfigureProtocol(ProtocolBuilder protocolBuilder) =>
        protocolBuilder
            .ConfigureRoutes(routeBuilder => routeBuilder
                .AddHandler<List<ChatMessage>>(HandleMessagesAsync)
                .AddHandler<ChatMessage>(HandleSingleMessageAsync)
                .AddHandler<TurnToken>(HandleTurnTokenAsync)
                .AddHandler<WorkflowStageApprovalResponse>(HandleApprovalDecisionAsync))
            .SendsMessage<WorkflowStageApprovalRequest>()
            .SendsMessage<List<ChatMessage>>()
            .SendsMessage<TurnToken>()
            .YieldsOutput<List<ChatMessage>>();

    private ValueTask HandleMessagesAsync(List<ChatMessage> messages, IWorkflowContext context, CancellationToken ct)
    {
        _buffered.AddRange(messages);
        return ValueTask.CompletedTask;
    }

    private ValueTask HandleSingleMessageAsync(ChatMessage message, IWorkflowContext context, CancellationToken ct)
    {
        _buffered.Add(message);
        return ValueTask.CompletedTask;
    }

    private async ValueTask HandleTurnTokenAsync(TurnToken token, IWorkflowContext context, CancellationToken ct)
    {
        var lastAssistant = _buffered.LastOrDefault(m => m.Role == ChatRole.Assistant && !string.IsNullOrWhiteSpace(m.Text));
        var summary = lastAssistant?.Text ?? string.Empty;
        if (summary.Length > 500)
        {
            summary = $"{summary[..500]}…";
        }

        await context.SendMessageAsync(
            new WorkflowStageApprovalRequest(
                GateNodeId: Id,
                TargetNodeId: targetNodeId,
                TargetDisplayName: targetDisplayName,
                Prompt: approvalPrompt,
                PreviousSummary: summary),
            ct).ConfigureAwait(false);
    }

    private async ValueTask HandleApprovalDecisionAsync(
        WorkflowStageApprovalResponse decision,
        IWorkflowContext context,
        CancellationToken ct)
    {
        if (!decision.Approved)
        {
            var rejectReason = string.IsNullOrWhiteSpace(decision.Reason)
                ? "审批人已驳回进入下一阶段。"
                : $"审批人已驳回进入下一阶段：{decision.Reason.Trim()}";
            var finalMessages = new List<ChatMessage>(_buffered)
            {
                new(ChatRole.Assistant, $"[工作流已在阶段「{targetDisplayName}」前终止]\n{rejectReason}")
            };
            await context.YieldOutputAsync(finalMessages, ct).ConfigureAwait(false);
            return;
        }

        var forward = new List<ChatMessage>(_buffered);
        if (!string.IsNullOrWhiteSpace(decision.Reason))
        {
            forward.Add(new ChatMessage(ChatRole.User, $"[审批意见] {decision.Reason.Trim()}"));
        }

        await context.SendMessageAsync(forward, ct).ConfigureAwait(false);
        await context.SendMessageAsync(new TurnToken(emitEvents: true), ct).ConfigureAwait(false);
    }

    protected override ValueTask OnCheckpointingAsync(IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var serialized = _buffered.Select(m => new SerializedGateMessage(m.Role.Value, m.Text ?? string.Empty)).ToList();
        return context.QueueStateUpdateAsync(BufferedMessagesKey, serialized, cancellationToken);
    }

    protected override async ValueTask OnCheckpointRestoredAsync(IWorkflowContext context, CancellationToken cancellationToken = default)
    {
        var serialized = await context.ReadStateAsync<List<SerializedGateMessage>>(BufferedMessagesKey, cancellationToken).ConfigureAwait(false);
        _buffered = (serialized ?? [])
            .Select(m => new ChatMessage(new ChatRole(m.Role), m.Text))
            .ToList();
    }

    public ValueTask ResetAsync()
    {
        _buffered.Clear();
        return ValueTask.CompletedTask;
    }

    private sealed record SerializedGateMessage(string Role, string Text);
}

[YieldsOutput(typeof(List<ChatMessage>))]
internal sealed class WorkflowFinalOutputExecutor(string id) : Executor(id), IResettableExecutor
{
    private readonly List<ChatMessage> _messages = [];

    protected override ProtocolBuilder ConfigureProtocol(ProtocolBuilder protocolBuilder) =>
        protocolBuilder
            .ConfigureRoutes(routeBuilder => routeBuilder
                .AddHandler<List<ChatMessage>>(HandleMessagesAsync)
                .AddHandler<ChatMessage>(HandleSingleMessageAsync)
                .AddHandler<TurnToken>(HandleTurnTokenAsync))
            .YieldsOutput<List<ChatMessage>>();

    private ValueTask HandleMessagesAsync(List<ChatMessage> messages, IWorkflowContext context, CancellationToken ct)
    {
        _messages.AddRange(messages);
        return ValueTask.CompletedTask;
    }

    private ValueTask HandleSingleMessageAsync(ChatMessage message, IWorkflowContext context, CancellationToken ct)
    {
        _messages.Add(message);
        return ValueTask.CompletedTask;
    }

    private ValueTask HandleTurnTokenAsync(TurnToken token, IWorkflowContext context, CancellationToken ct) =>
        context.YieldOutputAsync(new List<ChatMessage>(_messages), ct);

    public ValueTask ResetAsync()
    {
        _messages.Clear();
        return ValueTask.CompletedTask;
    }
}
