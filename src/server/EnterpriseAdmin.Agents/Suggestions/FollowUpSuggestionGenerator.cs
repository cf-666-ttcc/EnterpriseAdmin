using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace EnterpriseAdmin.Agents.Suggestions;

public sealed record GeneratedFollowUpSuggestion(
    string Title,
    string Prompt);

[Description("Structured follow-up prompt suggestions tailored to the latest operations/assistant turn.")]
public sealed class FollowUpSuggestionsPayload
{
    [JsonPropertyName("items")]
    [Description("2 to 3 concise, concrete follow-up prompts the user can click next.")]
    public List<FollowUpSuggestionCandidate> Items { get; set; } = [];
}

public sealed class FollowUpSuggestionCandidate
{
    [JsonPropertyName("title")]
    [Description("Short chip label (max 24 characters).")]
    public string? Title { get; set; }

    [JsonPropertyName("prompt")]
    [Description("Complete actionable prompt text to send when clicked (max 180 characters).")]
    public string? Prompt { get; set; }
}

/// <summary>
/// Generates 2-3 context-aware follow-up suggestions after a completed assistant turn.
/// Aligned with official Agent_Step02_StructuredOutput (ChatResponseFormat.ForJsonSchema)
/// with automatic graceful fallback for OpenAI-compatible gateways lacking strict json_schema support.
/// </summary>
public static partial class FollowUpSuggestionGenerator
{
    private static readonly TimeSpan GenerationTimeout = TimeSpan.FromSeconds(8);

    public static async Task<IReadOnlyList<GeneratedFollowUpSuggestion>> GenerateAsync(
        IChatClient chatClient,
        string userMessage,
        string assistantReply,
        string locale,
        ILogger? logger = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(chatClient);

        if (string.IsNullOrWhiteSpace(userMessage) || string.IsNullOrWhiteSpace(assistantReply))
        {
            return [];
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(GenerationTimeout);

        var languageInstruction = locale.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? "Write all titles and prompts in English."
            : "请使用简体中文撰写所有标题与追问提示词。";

        var trimmedUser = userMessage.Length > 600 ? userMessage[..600] : userMessage;
        var trimmedAssistant = assistantReply.Length > 1400 ? assistantReply[..1400] : assistantReply;

        var messages = new List<ChatMessage>
        {
            new(ChatRole.System,
                "You generate 2 to 3 concise, high-value follow-up questions or next actions for an enterprise ops/admin assistant conversation. " +
                "Each item must be directly grounded in the previous exchange and immediately clickable. " +
                languageInstruction +
                " Return ONLY valid JSON matching {\"items\":[{\"title\":\"...\",\"prompt\":\"...\"}]}. Do not include markdown fences."),
            new(ChatRole.User,
                $"User message:\n{trimmedUser}\n\nAssistant reply:\n{trimmedAssistant}")
        };

        var structuredOptions = new ChatOptions
        {
            Temperature = 0.2f,
            MaxOutputTokens = 256,
            ResponseFormat = ChatResponseFormat.ForJsonSchema<FollowUpSuggestionsPayload>(
                schemaName: "follow_up_suggestions",
                schemaDescription: "2-3 concise next-turn follow-up suggestions.")
        };

        ChatResponse? response = null;
        try
        {
            response = await chatClient.GetResponseAsync(messages, structuredOptions, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (logger is not null)
            {
                LogStructuredFallback(logger, ex);
            }
            try
            {
                var fallbackOptions = new ChatOptions
                {
                    Temperature = 0.2f,
                    MaxOutputTokens = 256
                };
                response = await chatClient.GetResponseAsync(messages, fallbackOptions, timeoutCts.Token).ConfigureAwait(false);
            }
            catch (Exception fallbackEx)
            {
                if (logger is not null)
                {
                    LogFallbackFailed(logger, fallbackEx);
                }
                return [];
            }
        }

        return ParseSuggestions(response?.Text);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Structured follow-up suggestion generation fell back to plain JSON mode.")]
    private static partial void LogStructuredFallback(ILogger logger, Exception ex);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Follow-up suggestion fallback call failed.")]
    private static partial void LogFallbackFailed(ILogger logger, Exception ex);

    public static IReadOnlyList<GeneratedFollowUpSuggestion> ParseSuggestions(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return [];
        }

        var trimmed = rawText.Trim();
        List<FollowUpSuggestionCandidate>? candidates = null;

        var objStart = trimmed.IndexOf('{');
        var objEnd = trimmed.LastIndexOf('}');
        if (objStart >= 0 && objEnd > objStart)
        {
            try
            {
                var payload = JsonSerializer.Deserialize<FollowUpSuggestionsPayload>(
                    trimmed[objStart..(objEnd + 1)],
                    JsonSerializerOptions.Web);
                if (payload?.Items is { Count: > 0 })
                {
                    candidates = payload.Items;
                }
            }
            catch (JsonException)
            {
                // Fall through to array extraction
            }
        }

        if (candidates is null)
        {
            var arrStart = trimmed.IndexOf('[');
            var arrEnd = trimmed.LastIndexOf(']');
            if (arrStart >= 0 && arrEnd > arrStart)
            {
                try
                {
                    candidates = JsonSerializer.Deserialize<List<FollowUpSuggestionCandidate>>(
                        trimmed[arrStart..(arrEnd + 1)],
                        JsonSerializerOptions.Web);
                }
                catch (JsonException)
                {
                    candidates = null;
                }
            }
        }

        if (candidates is null || candidates.Count == 0)
        {
            return [];
        }

        var results = new List<GeneratedFollowUpSuggestion>(3);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in candidates)
        {
            var prompt = item.Prompt?.Trim();
            if (string.IsNullOrWhiteSpace(prompt) || prompt.Length < 2)
            {
                continue;
            }

            if (prompt.Length > 200)
            {
                prompt = prompt[..200];
            }

            if (!seen.Add(prompt))
            {
                continue;
            }

            var title = string.IsNullOrWhiteSpace(item.Title) ? prompt : item.Title.Trim();
            if (title.Length > 40)
            {
                title = $"{title[..37]}...";
            }

            results.Add(new GeneratedFollowUpSuggestion(title, prompt));
            if (results.Count >= 3)
            {
                break;
            }
        }

        return results;
    }
}
