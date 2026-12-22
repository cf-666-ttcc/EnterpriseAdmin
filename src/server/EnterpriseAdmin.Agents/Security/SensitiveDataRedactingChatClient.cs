using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Agents.Security;

public sealed record RedactionResult(string Text, int RedactedCount, IReadOnlyDictionary<string, int> CountsByType);

/// <summary>
/// Masks accidental credentials, tokens, connection-string passwords, and common PII
/// from tool outputs and assistant responses without logging or returning original values.
/// </summary>
public static partial class SensitiveDataRedactor
{
    private static readonly (string Type, Regex Pattern, Func<Match, string> Replacer)[] Rules =
    [
        ("BEARER_TOKEN", BearerTokenRegex(), static _ => "Bearer [REDACTED:BEARER_TOKEN]"),
        ("API_KEY", ApiKeyRegex(), static _ => "[REDACTED:API_KEY]"),
        ("CONN_SECRET", ConnStringSecretRegex(), static m => $"{m.Groups[1].Value}=[REDACTED:CONN_SECRET]"),
        ("ID_CARD", ChinaIdCardRegex(), static _ => "[REDACTED:ID_CARD]"),
        ("PHONE", ChinaMobileRegex(), static _ => "[REDACTED:PHONE]")
    ];

    public static RedactionResult Redact(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return new RedactionResult(input ?? string.Empty, 0, EmptyCounts);
        }

        var current = input;
        var total = 0;
        Dictionary<string, int>? counts = null;

        foreach (var (type, pattern, replacer) in Rules)
        {
            var ruleHits = 0;
            current = pattern.Replace(current, match =>
            {
                ruleHits++;
                return replacer(match);
            });

            if (ruleHits > 0)
            {
                total += ruleHits;
                counts ??= new Dictionary<string, int>(StringComparer.Ordinal);
                counts[type] = counts.GetValueOrDefault(type) + ruleHits;
            }
        }

        return new RedactionResult(current, total, counts ?? EmptyCounts);
    }

    private static readonly IReadOnlyDictionary<string, int> EmptyCounts =
        new Dictionary<string, int>(StringComparer.Ordinal);

    [GeneratedRegex(@"Bearer\s+[A-Za-z0-9\-._~+/]{16,}=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"\b(?:sk|rk|pk)-[A-Za-z0-9_\-]{16,}\b", RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyRegex();

    [GeneratedRegex(@"\b(Password|Pwd|Secret|ApiKey|AccessKey)\s*=\s*([^;\s""']{4,})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ConnStringSecretRegex();

    [GeneratedRegex(@"(?<!\d)[1-9]\d{5}(?:19|20)\d{2}(?:0[1-9]|1[0-2])(?:0[1-9]|[12]\d|3[01])\d{3}[\dXx](?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex ChinaIdCardRegex();

    [GeneratedRegex(@"(?<!\d)1[3-9]\d{9}(?!\d)", RegexOptions.CultureInvariant)]
    private static partial Regex ChinaMobileRegex();
}

/// <summary>
/// DelegatingChatClient guardrail that redacts sensitive data from assistant responses
/// (including cross-chunk streaming text via a small rolling tail buffer).
/// </summary>
public sealed class SensitiveDataRedactingChatClient(
    IChatClient innerClient,
    Action<string, int>? onRedacted = null) : DelegatingChatClient(innerClient)
{
    private const int StreamingHoldbackChars = 96;

    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var response = await base.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        foreach (var message in response.Messages)
        {
            if (message.Role != ChatRole.Assistant)
            {
                continue;
            }

            for (var i = 0; i < message.Contents.Count; i++)
            {
                if (message.Contents[i] is TextContent tc && !string.IsNullOrEmpty(tc.Text))
                {
                    var redacted = RedactAndNotify(tc.Text);
                    if (redacted.RedactedCount > 0)
                    {
                        message.Contents[i] = new TextContent(redacted.Text);
                    }
                }
            }
        }

        return response;
    }

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var pending = new StringBuilder();
        ChatRole? lastRole = null;
        string? lastMessageId = null;

        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken).ConfigureAwait(false))
        {
            lastRole = update.Role ?? lastRole;
            lastMessageId = update.MessageId ?? lastMessageId;

            var emittedAny = false;
            var hasText = false;
            var nonTextContents = new List<AIContent>();

            foreach (var content in update.Contents)
            {
                if (content is TextContent tc && !string.IsNullOrEmpty(tc.Text))
                {
                    hasText = true;
                    pending.Append(tc.Text);
                }
                else if (content is TextReasoningContent rc && !string.IsNullOrEmpty(rc.Text))
                {
                    var redacted = RedactAndNotify(rc.Text);
                    nonTextContents.Add(redacted.RedactedCount > 0 ? new TextReasoningContent(redacted.Text) : rc);
                }
                else
                {
                    nonTextContents.Add(content);
                }
            }

            if (hasText && pending.Length > StreamingHoldbackChars)
            {
                var flushText = ExtractSafeChunk(pending);
                if (flushText.Length > 0)
                {
                    var redacted = RedactAndNotify(flushText);
                    yield return CloneUpdateWithContents(update, [new TextContent(redacted.Text)]);
                    emittedAny = true;
                }
            }

            if (nonTextContents.Count > 0)
            {
                if (pending.Length > 0 && nonTextContents.Any(c => c is FunctionCallContent))
                {
                    var flushed = RedactAndNotify(pending.ToString());
                    pending.Clear();
                    yield return CloneUpdateWithContents(update, [new TextContent(flushed.Text)]);
                }

                yield return CloneUpdateWithContents(update, nonTextContents);
                emittedAny = true;
            }

            if (!emittedAny && !hasText)
            {
                yield return update;
            }
        }

        if (pending.Length > 0)
        {
            var flushed = RedactAndNotify(pending.ToString());
            yield return new ChatResponseUpdate(lastRole ?? ChatRole.Assistant, [new TextContent(flushed.Text)])
            {
                MessageId = lastMessageId
            };
        }
    }

    private static string ExtractSafeChunk(StringBuilder pending)
    {
        var maxCut = pending.Length - StreamingHoldbackChars;
        var text = pending.ToString();
        var cut = -1;
        for (var i = maxCut; i >= 0; i--)
        {
            var ch = text[i];
            if (char.IsWhiteSpace(ch) || ch is ';' or ',' or '。' or '，' or '\n' or '\r')
            {
                var prefix = text.AsSpan(0, i + 1).TrimEnd();
                if (prefix.EndsWith("Bearer", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                cut = i + 1;
                break;
            }
        }

        if (cut <= 0)
        {
            if (pending.Length < StreamingHoldbackChars * 3)
            {
                return string.Empty;
            }

            cut = maxCut;
        }

        var chunk = text[..cut];
        pending.Remove(0, cut);
        return chunk;
    }

    private RedactionResult RedactAndNotify(string text)
    {
        var result = SensitiveDataRedactor.Redact(text);
        if (result.RedactedCount > 0 && onRedacted is not null)
        {
            foreach (var (type, count) in result.CountsByType)
            {
                onRedacted(type, count);
            }
        }

        return result;
    }

    private static ChatResponseUpdate CloneUpdateWithContents(ChatResponseUpdate source, IList<AIContent> contents) =>
        new(source.Role ?? ChatRole.Assistant, contents)
        {
            MessageId = source.MessageId,
            ResponseId = source.ResponseId,
            AuthorName = source.AuthorName,
            CreatedAt = source.CreatedAt,
            FinishReason = source.FinishReason,
            ModelId = source.ModelId
        };
}
