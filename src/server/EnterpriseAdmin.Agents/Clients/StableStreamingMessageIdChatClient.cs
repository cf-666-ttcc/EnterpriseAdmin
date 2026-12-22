using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Agents.Clients;

/// <summary>
/// Ensures all streaming updates from a single OpenAI-compatible response share a stable MessageId
/// and ResponseId, preventing streaming adapters and gateways (e.g. DeepSeek, Qwen, vLLM, Ollama)
/// from splitting every token chunk into separate message items.
/// Migrated from EnterpriseAgentPlatform.Host.
/// </summary>
public sealed class StableStreamingMessageIdChatClient(IChatClient innerClient) : DelegatingChatClient(innerClient)
{
    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        string? stableMessageId = null;
        string? stableResponseId = null;

        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            stableMessageId ??= string.IsNullOrWhiteSpace(update.MessageId)
                ? $"msg_{Guid.NewGuid():N}"
                : update.MessageId;
            stableResponseId ??= string.IsNullOrWhiteSpace(update.ResponseId)
                ? $"resp_{Guid.NewGuid():N}"
                : update.ResponseId;

            if (update.MessageId != stableMessageId)
            {
                update.MessageId = stableMessageId;
            }

            if (update.ResponseId != stableResponseId)
            {
                update.ResponseId = stableResponseId;
            }

            yield return update;
        }
    }
}
