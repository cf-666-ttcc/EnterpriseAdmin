using System.Collections.Concurrent;
using System.Diagnostics;
using EnterpriseAdmin.Agents.Compaction;
using EnterpriseAdmin.Agents.Context;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Agents.Tools;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace EnterpriseAdmin.Agents.Factory;

public sealed record EnterpriseAgentCreationOptions(
    string Name,
    string Description,
    string Instructions,
    IReadOnlyList<AITool> Tools,
    double? Temperature = null,
    int? MaxOutputTokens = null,
    int? MaxToolRounds = null,
    string? SkillsDirectory = null,
    string? AdditionalPolicyInstructions = null,
    IReadOnlyList<AIContextProvider>? ExtraContextProviders = null,
    IReadOnlyList<AIAgent>? SubAgents = null,
    Func<AgentToolInvocationRecord, CancellationToken, ValueTask>? OnToolInvoked = null,
    bool EnableOpenTelemetry = true,
    AgentCompactionSettings? Compaction = null,
    ChatResponseFormat? ResponseFormat = null,
    bool EnableSensitiveDataRedaction = true,
    Action<string, int>? OnSensitiveDataRedacted = null,
    ReasoningEffort? ReasoningEffort = null,
    string? AgentId = null,
    EnterpriseGuardrailEvaluator? Guardrails = null,
    IReadOnlyList<AgentRunbookItem>? InlineRunbooks = null,
    IChatClient? CompactionSummarizerChatClient = null,
    ChatHistoryProvider? ChatHistoryProvider = null,
    bool RequirePerServiceCallChatHistoryPersistence = false,
    IReadOnlyList<AgentToolDescriptor>? DynamicToolDescriptors = null,
    bool PersistPartialMessagesOnCancellation = false,
    bool EnableMessageInjection = false,
    CancellationToken RunCancellationToken = default);

/// <summary>
/// Composes enterprise AIAgent instances (ChatClientAgent, file-based AgentSkillsProvider,
/// EnterprisePolicyContextProvider, sub-agent delegation, function-invocation audit middleware,
/// OpenTelemetry instrumentation, and multi-agent sequential workflows).
/// Migrated and generalized from EnterpriseAgentPlatform.Core.EnterpriseAgentFactory.
/// </summary>
public static class EnterpriseAgentFactory
{
    public const string OpenTelemetrySourceName = "EnterpriseAdmin.Agents";

    public static AIAgent CreateAgent(
        IChatClient chatClient,
        IAgentUserContext userContext,
        EnterpriseAgentCreationOptions options,
        ILoggerFactory? loggerFactory = null,
        IServiceProvider? services = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(chatClient);
        ArgumentNullException.ThrowIfNull(userContext);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Name);

        var contextProviders = new List<AIContextProvider>
        {
            new EnterprisePolicyContextProvider(userContext, timeProvider, options.AdditionalPolicyInstructions)
        };

        var resolvedSkillsDir = options.SkillsDirectory ?? Path.Combine(AppContext.BaseDirectory, "Skills");
        var hasFileSkills = Directory.Exists(resolvedSkillsDir);
        var hasInlineRunbooks = options.InlineRunbooks is { Count: > 0 };
        if (hasFileSkills || hasInlineRunbooks)
        {
            var skillsBuilder = new AgentSkillsProviderBuilder();
            if (hasFileSkills)
            {
                skillsBuilder.UseFileSkills(
                    [resolvedSkillsDir],
                    scriptRunner: (_, _, _, _, _) => Task.FromResult<object?>("Script execution is disabled in this host."));
            }

            if (hasInlineRunbooks)
            {
                var inlineSkills = BuildInlineSkills(options.InlineRunbooks!);
                if (inlineSkills.Count > 0)
                {
                    skillsBuilder.UseSkills(inlineSkills);
                }
            }

            var skillsProvider = skillsBuilder
                .UseOptions(o =>
                {
                    o.DisableLoadSkillApproval = true;
                    o.DisableReadSkillResourceApproval = true;
                })
                .Build();
            contextProviders.Add(skillsProvider);
        }

#pragma warning disable MAAI001
        var compactionStrategy = options.Compaction is { Enabled: true }
            ? AgentCompactionFactory.TryCreateStrategy(options.CompactionSummarizerChatClient ?? chatClient, options.Compaction)
            : null;
#pragma warning restore MAAI001

        if (options.ExtraContextProviders is { Count: > 0 })
        {
            contextProviders.AddRange(options.ExtraContextProviders);
        }

        var conditionallyWrappedToolNames = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);

        AITool WrapIfConditionallyEscalated(AITool tool)
        {
            if (options.Guardrails is not null
                && tool is AIFunction aiFn
                && tool is not ApprovalRequiredAIFunction
                && options.Guardrails.HasConditionalApprovalEscalationForTool(aiFn.Name))
            {
                conditionallyWrappedToolNames.TryAdd(aiFn.Name, 0);
                return new ApprovalRequiredAIFunction(aiFn);
            }

            return tool;
        }

        List<AITool> tools = [];
        if (options.DynamicToolDescriptors is { Count: > DynamicToolCatalogPlugin.DefaultActivationThreshold } dynamicDescriptors)
        {
            var dynamicCatalog = new DynamicToolCatalogPlugin(
                dynamicDescriptors,
                toolWrapper: WrapIfConditionallyEscalated);
            tools.AddRange(dynamicCatalog.InitialTools);
            contextProviders.Add(dynamicCatalog.ContextProvider);
        }
        else
        {
            foreach (var tool in options.Tools)
            {
                tools.Add(WrapIfConditionallyEscalated(tool));
            }
        }

        if (options.SubAgents is { Count: > 0 })
        {
            foreach (var subAgent in options.SubAgents)
            {
                tools.Add(subAgent.AsAIFunction());
            }
        }

        var chatOptions = new ChatOptions
        {
            Instructions = options.Instructions,
            Tools = tools
        };

        var activeReasoning = options.ReasoningEffort is { } effort
            && effort != Microsoft.Extensions.AI.ReasoningEffort.None;

        if (options.ReasoningEffort.HasValue)
        {
            chatOptions.Reasoning = new ReasoningOptions
            {
                Effort = options.ReasoningEffort.Value,
                Output = activeReasoning ? ReasoningOutput.Full : ReasoningOutput.None
            };
        }

        // Reasoning models (OpenAI o-series/gpt-5 reasoning, Claude extended thinking, etc.)
        // frequently reject requests that send a custom temperature alongside reasoning effort.
        // Preserve temperature for standard / auto / reasoning-disabled runs, and omit it
        // automatically whenever an active reasoning effort (Low..ExtraHigh) is requested.
        if (options.Temperature.HasValue && !activeReasoning)
        {
            chatOptions.Temperature = (float)options.Temperature.Value;
        }

        if (options.MaxOutputTokens.HasValue)
        {
            chatOptions.MaxOutputTokens = options.MaxOutputTokens.Value;
        }

        if (options.ResponseFormat is not null)
        {
            chatOptions.ResponseFormat = options.ResponseFormat;
        }

        var effectiveChatClient = options.EnableSensitiveDataRedaction
            ? new SensitiveDataRedactingChatClient(chatClient, options.OnSensitiveDataRedacted)
            : chatClient;

        if (options.Guardrails is { ActiveRules.Count: > 0 })
        {
            effectiveChatClient = new PolicyGuardrailChatClient(effectiveChatClient, options.Guardrails);
        }

        if (options.EnableOpenTelemetry)
        {
            effectiveChatClient = effectiveChatClient
                .AsBuilder()
                .UseOpenTelemetry(loggerFactory: loggerFactory, sourceName: OpenTelemetrySourceName)
                .Build(services);
        }

        // Wrap inner to FunctionInvokingChatClient so compaction runs on every model call inside
        // tool-calling loops without mutating persisted chat history or duplicating history in StateBag.
#pragma warning disable MAAI001
        if (compactionStrategy is not null)
        {
            effectiveChatClient = AgentCompactionFactory.WrapWithInLoopCompaction(
                effectiveChatClient,
                compactionStrategy,
                loggerFactory);
        }

        var agentOptions = new ChatClientAgentOptions
        {
            Id = string.IsNullOrWhiteSpace(options.AgentId) ? null : options.AgentId,
            Name = options.Name,
            Description = options.Description,
            ChatOptions = chatOptions,
            AIContextProviders = contextProviders,
            ChatHistoryProvider = options.ChatHistoryProvider,
            RequirePerServiceCallChatHistoryPersistence = options.RequirePerServiceCallChatHistoryPersistence,
            PersistPartialMessagesOnCancellation = options.PersistPartialMessagesOnCancellation,
            EnableMessageInjection = options.EnableMessageInjection
        };
#pragma warning restore MAAI001

        var baseAgent = new ChatClientAgent(
            effectiveChatClient,
            agentOptions,
            loggerFactory: loggerFactory,
            services: services);

        if (options.MaxToolRounds is > 0 && baseAgent.GetService<FunctionInvokingChatClient>() is { } functionInvoking)
        {
            functionInvoking.MaximumIterationsPerRequest = options.MaxToolRounds.Value;
        }

        var builder = baseAgent.AsBuilder();

        if (options.OnToolInvoked is not null || options.Guardrails is { ActiveRules.Count: > 0 })
        {
            var onToolInvoked = options.OnToolInvoked;
            var guardrails = options.Guardrails;
            var agentName = options.Name;
            builder.Use(async (agent, context, next, ct) =>
            {
                var sw = Stopwatch.StartNew();
                var toolName = context.Function.Name;
                try
                {
                    if (guardrails is not null)
                    {
                        var preToolEval = await guardrails.EvaluatePreToolCallAsync(
                            toolName,
                            context.Arguments,
                            emitAuditHit: true,
                            ct).ConfigureAwait(false);
                        if (preToolEval.Matched && preToolEval.Rule is not null
                            && string.Equals(preToolEval.Rule.Verdict, "Deny", StringComparison.OrdinalIgnoreCase))
                        {
                            sw.Stop();
                            if (onToolInvoked is not null)
                            {
                                await onToolInvoked(
                                    new AgentToolInvocationRecord(
                                        agentName,
                                        toolName,
                                        Succeeded: false,
                                        DurationMs: sw.ElapsedMilliseconds,
                                        FailureCode: "GUARDRAIL_DENIED"),
                                    ct).ConfigureAwait(false);
                            }

                            return $"[Policy Guardrail Denied: {preToolEval.Rule.Name}] {preToolEval.Message}";
                        }
                    }

                    var result = await next(context, ct).ConfigureAwait(false);
                    sw.Stop();
                    var resultText = result?.ToString();

                    if (guardrails is not null && !string.IsNullOrEmpty(resultText))
                    {
                        var postToolEval = await guardrails.EvaluateTextPhaseAsync(
                            "PostToolCall",
                            resultText,
                            toolName,
                            emitAuditHit: true,
                            ct).ConfigureAwait(false);
                        if (postToolEval.Matched && postToolEval.Rule is not null)
                        {
                            if (string.Equals(postToolEval.Rule.Verdict, "Deny", StringComparison.OrdinalIgnoreCase))
                            {
                                result = $"[Policy Guardrail Blocked Tool Output: {postToolEval.Rule.Name}] {postToolEval.Message}";
                                resultText = result.ToString();
                            }
                            else if (string.Equals(postToolEval.Rule.Verdict, "Redact", StringComparison.OrdinalIgnoreCase))
                            {
                                var mask = string.IsNullOrWhiteSpace(postToolEval.Rule.MessageTemplate)
                                    ? "[POLICY_REDACTED]"
                                    : postToolEval.Rule.MessageTemplate.Trim();
                                result = EnterpriseGuardrailEvaluator.ApplyTextRedaction(postToolEval.Rule.Condition, resultText, mask);
                                resultText = result.ToString();
                            }
                        }
                    }

                    var denied = resultText is not null
                        && (resultText.StartsWith("Access denied", StringComparison.OrdinalIgnoreCase)
                            || resultText.StartsWith("[Policy Guardrail", StringComparison.OrdinalIgnoreCase));

                    if (onToolInvoked is not null)
                    {
                        await onToolInvoked(
                            new AgentToolInvocationRecord(
                                agentName,
                                toolName,
                                Succeeded: !denied,
                                DurationMs: sw.ElapsedMilliseconds,
                                FailureCode: denied ? "POLICY_OR_PERMISSION_DENIED" : null),
                            ct).ConfigureAwait(false);
                    }

                    return result;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    sw.Stop();
                    if (onToolInvoked is not null)
                    {
                        await onToolInvoked(
                            new AgentToolInvocationRecord(
                                agentName,
                                toolName,
                                Succeeded: false,
                                DurationMs: sw.ElapsedMilliseconds,
                                FailureCode: ex.GetType().Name),
                            ct).ConfigureAwait(false);
                    }

                    throw;
                }
            });
        }

        if (options.Guardrails is { ActiveRules.Count: > 0 } activeGuardrails)
        {
            var runCt = options.RunCancellationToken;
            builder.UseToolApproval(new ToolApprovalAgentOptions
            {
                AutoApprovalRules =
                [
                    async ctx =>
                    {
                        var fnCall = ctx.FunctionCallContent;
                        var eval = await activeGuardrails.EvaluatePreToolCallAsync(
                            fnCall.Name,
                            fnCall.Arguments,
                            emitAuditHit: true,
                            runCt).ConfigureAwait(false);

                        if (eval.Matched && eval.Rule is not null)
                        {
                            return string.Equals(eval.Rule.Verdict, "AutoApprove", StringComparison.OrdinalIgnoreCase);
                        }

                        // Tools wrapped solely for conditional threshold escalation auto-approve when below threshold.
                        return conditionallyWrappedToolNames.ContainsKey(fnCall.Name);
                    },
                    AgentSkillsProvider.ReadOnlyToolsAutoApprovalRule
                ]
            });

            builder.Use(inner => new PolicyDeniedApprovalInterceptingAgent(inner, activeGuardrails));
        }
        else if (hasFileSkills || hasInlineRunbooks)
        {
            builder.UseToolApproval(new ToolApprovalAgentOptions
            {
                AutoApprovalRules = [AgentSkillsProvider.ReadOnlyToolsAutoApprovalRule]
            });
        }

        if (options.EnableOpenTelemetry)
        {
            builder.UseOpenTelemetry(sourceName: OpenTelemetrySourceName);
        }

        return builder.Build(services);
    }

    /// <summary>
    /// Wraps a mutating AIFunction with GA ApprovalRequiredAIFunction when HITL approval is enabled.
    /// </summary>
    public static AITool WrapWriteTool(AIFunction tool, bool requireHumanApproval) =>
        requireHumanApproval ? new ApprovalRequiredAIFunction(tool) : tool;

    /// <summary>
    /// Creates an official SDK <see cref="AgentModeProvider"/> supporting <c>execute</c> (default) and
    /// <c>plan</c> (read-only analysis &amp; planning) operating modes. Built-in <c>mode_set</c> is disabled
    /// so mode transitions remain an explicit user-controlled security boundary in the UI/API.
    /// </summary>
    public static AgentModeProvider CreateDefaultAgentModeProvider() =>
        new(new AgentModeProviderOptions
        {
            DefaultMode = "execute",
            DisableModeSetTool = true,
            DisableModeGetTool = false,
            Modes =
            [
                new AgentModeProviderOptions.AgentMode(
                    "execute",
                    """
                    Autonomous execution mode (default).
                    - Answer straightforward questions directly.
                    - For multi-step operational or analysis requests, use authorized tools autonomously, maintain todo items if needed, and deliver a complete, verified result.
                    - Mutating actions remain subject to RBAC permissions, policy guardrails, and human-in-the-loop approval gates.
                    """),
                new AgentModeProviderOptions.AgentMode(
                    "plan",
                    """
                    Read-only planning mode.
                    - Write/mutating tools are disabled in this mode.
                    - Use read-only inspection, search, and diagnostic tools to gather real evidence, clarify ambiguities, and produce a concrete, step-by-step execution plan (including affected resources, risks, and verification steps).
                    - Ask the user to review the plan and switch the session to Execute mode before performing any state-changing actions.
                    """)
            ]
        });

    /// <summary>
    /// Composes multiple specialized agents into a sequential workflow exposed as a single AIAgent.
    /// Migrated from EnterpriseAgentPlatform.Core.EnterpriseAgentFactory.CreateReviewWorkflowAgent.
    /// </summary>
    public static AIAgent CreateSequentialWorkflowAgent(
        string workflowName,
        IReadOnlyList<AIAgent> agents)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workflowName);
        ArgumentNullException.ThrowIfNull(agents);
        if (agents.Count == 0)
        {
            throw new ArgumentException("At least one agent is required to build a sequential workflow.", nameof(agents));
        }

        return AgentWorkflowBuilder
            .BuildSequential(workflowName: workflowName, agents: agents)
            .AsAIAgent(name: workflowName)
            .AsBuilder()
            .UseOpenTelemetry(sourceName: OpenTelemetrySourceName)
            .Build();
    }

    /// <summary>
    /// Converts database-managed runbooks into official AgentInlineSkill instances with
    /// spec-compliant kebab-case names (^[a-z0-9]([a-z0-9]*-[a-z0-9])*[a-z0-9]*$).
    /// </summary>
    public static IReadOnlyList<AgentSkill> BuildInlineSkills(IReadOnlyList<AgentRunbookItem> runbooks)
    {
        var usedNames = new HashSet<string>(StringComparer.Ordinal);
        var skills = new List<AgentSkill>(runbooks.Count);

        foreach (var item in runbooks)
        {
            var baseName = NormalizeSkillName(item.Slug);
            var candidate = baseName;
            var suffix = 2;
            while (!usedNames.Add(candidate))
            {
                var suffixStr = $"-{suffix++}";
                var prefixLen = Math.Max(1, 64 - suffixStr.Length);
                candidate = $"{baseName[..Math.Min(baseName.Length, prefixLen)].TrimEnd('-')}{suffixStr}";
            }

            var rawDesc = string.IsNullOrWhiteSpace(item.Description)
                ? $"{item.Name} ({item.Category})"
                : $"[{item.Category}] {item.Name} - {item.Description.Trim()}";
            var description = rawDesc.Length > 1000 ? rawDesc[..1000] : rawDesc;

            var instructions = string.IsNullOrWhiteSpace(item.ContentMarkdown)
                ? item.Name
                : item.ContentMarkdown;

            skills.Add(new AgentInlineSkill(candidate, description, instructions));
        }

        return skills;
    }

    public static string NormalizeSkillName(string? rawSlug)
    {
        if (string.IsNullOrWhiteSpace(rawSlug))
        {
            return "runbook";
        }

        var sb = new System.Text.StringBuilder(rawSlug.Length);
        var prevHyphen = false;
        foreach (var ch in rawSlug.Trim().ToLowerInvariant())
        {
            if (ch is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                sb.Append(ch);
                prevHyphen = false;
            }
            else if (!prevHyphen && sb.Length > 0)
            {
                sb.Append('-');
                prevHyphen = true;
            }
        }

        var normalized = sb.ToString().Trim('-');
        if (normalized.Length == 0)
        {
            return "runbook";
        }

        return normalized.Length > 64 ? normalized[..64].TrimEnd('-') : normalized;
    }
}
