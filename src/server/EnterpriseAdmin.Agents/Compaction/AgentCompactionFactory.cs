using System.Runtime.CompilerServices;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace EnterpriseAdmin.Agents.Compaction;

public sealed record AgentCompactionSettings(
    bool Enabled = true,
    int TokenBudget = 12000,
    int MaxTurns = 12,
    int ToolResultMessageThreshold = 10);

/// <summary>
/// Builds a progressive 4-stage CompactionStrategy aligned with Microsoft.Agents.AI's
/// Agent_Step18_CompactionPipeline and applies official CompactionProvider incrementally inside
/// tool-calling loops with state persisted in AgentSession.StateBag while isolating ephemeral
/// AIContextProvider trailing messages (e.g. TodoProvider) so they never confuse CompactionMessageIndex.
///   1. ToolResultCompactionStrategy at 50% of input budget
///   2. SummarizationCompactionStrategy at 65% of input budget (supports a cheaper dedicated summarizer client)
///   3. SlidingWindowCompactionStrategy when user turns exceed MaxTurns
///   4. TruncationCompactionStrategy at 80% of input budget
/// </summary>
public static class AgentCompactionFactory
{
    public const string StateKey = "EnterpriseAdmin.Compaction.v1";
    public const int MinTokenBudget = 2000;
    public const int MaxTokenBudget = 2_000_000;
    public const double ToolEvictionThresholdRatio = 0.50;
    public const double SummarizationThresholdRatio = 0.65;
    public const double TruncationThresholdRatio = 0.80;

    /// <summary>
    /// Computes the effective input token budget for a session, matching
    /// ContextWindowCompactionStrategy.InputBudgetTokens = MaxContextWindowTokens - MaxOutputTokens
    /// when ContextWindowTokens is configured; otherwise falls back to globalBudget.
    /// </summary>
    public static int ResolveEffectiveTokenBudget(int globalBudget, int? contextWindowTokens, int maxOutputTokens)
    {
        if (!contextWindowTokens.HasValue)
        {
            return Math.Clamp(globalBudget, MinTokenBudget, MaxTokenBudget);
        }

        var inputBudget = contextWindowTokens.Value - Math.Max(0, maxOutputTokens);
        return Math.Clamp(inputBudget, MinTokenBudget, MaxTokenBudget);
    }

#pragma warning disable MAAI001 // CompactionProvider/CompactionStrategy are marked experimental in Microsoft.Agents.AI 1.29.0; isolated to this single adapter.
    public static CompactionStrategy? TryCreateStrategy(
        IChatClient summarizerChatClient,
        AgentCompactionSettings settings)
    {
        ArgumentNullException.ThrowIfNull(summarizerChatClient);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.Enabled)
        {
            return null;
        }

        var inputBudget = Math.Clamp(settings.TokenBudget, MinTokenBudget, MaxTokenBudget);
        var toolEvictionTokens = Math.Max(1000, (int)(inputBudget * ToolEvictionThresholdRatio));
        var summarizeTokens = Math.Max(toolEvictionTokens, (int)(inputBudget * SummarizationThresholdRatio));
        var truncationTokens = Math.Max(summarizeTokens, (int)(inputBudget * TruncationThresholdRatio));
        var maxTurns = Math.Clamp(settings.MaxTurns, 4, 50);

        return new PipelineCompactionStrategy(
            new ToolResultCompactionStrategy(
                CompactionTriggers.TokensExceed(toolEvictionTokens),
                minimumPreservedGroups: 2),
            new SummarizationCompactionStrategy(
                summarizerChatClient,
                CompactionTriggers.TokensExceed(summarizeTokens)),
            new SlidingWindowCompactionStrategy(
                CompactionTriggers.TurnsExceed(maxTurns)),
            new TruncationCompactionStrategy(
                CompactionTriggers.TokensExceed(truncationTokens),
                minimumPreservedGroups: 2));
    }

    /// <summary>
    /// Wraps an inner IChatClient (below FunctionInvokingChatClient) with the official stateful
    /// <see cref="CompactionProvider"/> while keeping ephemeral AIContextProvider messages (such as
    /// TodoProvider's trailing checklist) outside CompactionMessageIndex so incremental turn detection
    /// and persisted StateBag summaries stay exact across turns and tool-calling loops.
    /// </summary>
    public static IChatClient WrapWithInLoopCompaction(
        IChatClient innerClient,
        CompactionStrategy strategy,
        ILoggerFactory? loggerFactory = null) =>
        new StatefulInLoopCompactionChatClient(
            innerClient,
            strategy,
            new CompactionProvider(strategy, StateKey, loggerFactory),
            loggerFactory?.CreateLogger<StatefulInLoopCompactionChatClient>());

    private sealed class StatefulInLoopCompactionChatClient(
        IChatClient innerClient,
        CompactionStrategy strategy,
        CompactionProvider provider,
        ILogger? logger) : DelegatingChatClient(innerClient)
    {
        public override async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var compacted = await CompactPreservingEphemeralAsync(messages, options, cancellationToken).ConfigureAwait(false);
            return await base.GetResponseAsync(compacted, options, cancellationToken).ConfigureAwait(false);
        }

        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var compacted = await CompactPreservingEphemeralAsync(messages, options, cancellationToken).ConfigureAwait(false);
            await foreach (var update in base.GetStreamingResponseAsync(compacted, options, cancellationToken).ConfigureAwait(false))
            {
                yield return update;
            }
        }

        private async Task<List<ChatMessage>> CompactPreservingEphemeralAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options,
            CancellationToken ct)
        {
            var conversation = new List<ChatMessage>();
            var ephemeral = new List<ChatMessage>();

            foreach (var msg in messages)
            {
                if (msg.GetAgentRequestMessageSourceType() == AgentRequestMessageSourceType.AIContextProvider)
                {
                    ephemeral.Add(msg);
                }
                else
                {
                    conversation.Add(msg);
                }
            }

            IEnumerable<ChatMessage> compactedConversation;
            if (AIAgent.CurrentRunContext is { Agent: not null, Session: not null } runCtx)
            {
                var aiCtx = await provider.InvokingAsync(
                    new AIContextProvider.InvokingContext(
                        runCtx.Agent,
                        runCtx.Session,
                        new AIContext
                        {
                            Instructions = options?.Instructions,
                            Messages = conversation,
                            Tools = options?.Tools
                        }),
                    ct).ConfigureAwait(false);
                compactedConversation = aiCtx.Messages ?? conversation;
            }
            else
            {
                compactedConversation = await CompactionProvider
                    .CompactAsync(strategy, conversation, logger, ct)
                    .ConfigureAwait(false);
            }

            var result = compactedConversation as List<ChatMessage> ?? [.. compactedConversation];
            if (ephemeral.Count > 0)
            {
                result.AddRange(ephemeral);
            }

            return result;
        }
    }
#pragma warning restore MAAI001
}
