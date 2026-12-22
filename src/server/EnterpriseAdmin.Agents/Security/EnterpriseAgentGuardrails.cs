using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Agents.Security;

public sealed class AgentGuardrailDeniedException(
    Guid? ruleId,
    string ruleName,
    string phase,
    string reason) : InvalidOperationException(reason)
{
    public Guid? RuleId { get; } = ruleId;
    public string RuleName { get; } = ruleName;
    public string Phase { get; } = phase;
}

public sealed record GuardrailArgumentAssertionSpec(
    string Path,
    string Operator,
    string? Value);

public sealed record GuardrailConditionSpec(
    string MatchMode,
    string? TextRegex,
    IReadOnlyList<string> Keywords,
    IReadOnlyList<GuardrailArgumentAssertionSpec> ArgumentAssertions);

public sealed record GuardrailRuleSpec(
    Guid Id,
    string Name,
    string Phase,
    string? TargetAgentSlug,
    string? ToolNamePattern,
    GuardrailConditionSpec Condition,
    string Verdict,
    string EnforcementMode,
    string? MessageTemplate,
    int Priority);

public sealed record GuardrailHitEvent(
    Guid? RuleId,
    string RuleName,
    string Phase,
    string Verdict,
    string EnforcementMode,
    bool WasEnforced,
    string AgentName,
    string? ToolName,
    string MatchedDetail);

public sealed record GuardrailEvaluationResult(
    bool Matched,
    GuardrailRuleSpec? Rule,
    bool ShouldEnforce,
    string? Message,
    string? MatchedDetail);

/// <summary>
/// Evaluates parameter-level and text-level dynamic guardrail rules across
/// PreModelCall, PostModelCall, PreToolCall, and PostToolCall phases.
/// </summary>
public sealed class EnterpriseGuardrailEvaluator(
    string agentSlug,
    IReadOnlyList<GuardrailRuleSpec> rules,
    Func<GuardrailHitEvent, CancellationToken, ValueTask>? onRuleHit = null)
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    private readonly List<GuardrailRuleSpec> _orderedRules = rules
        .Where(r => IsAgentMatch(r.TargetAgentSlug, agentSlug))
        .OrderBy(r => r.Priority)
        .ToList();

    public IReadOnlyList<GuardrailRuleSpec> ActiveRules => _orderedRules;

    public bool HasConditionalApprovalEscalationForTool(string toolName) =>
        _orderedRules.Any(r =>
            string.Equals(r.Phase, "PreToolCall", StringComparison.OrdinalIgnoreCase)
            && string.Equals(r.EnforcementMode, "Enforce", StringComparison.OrdinalIgnoreCase)
            && string.Equals(r.Verdict, "RequireApproval", StringComparison.OrdinalIgnoreCase)
            && IsWildcardMatch(r.ToolNamePattern, toolName));

    public bool HasEnforcedPostModelRedactRules() =>
        _orderedRules.Any(r =>
            string.Equals(r.Phase, "PostModelCall", StringComparison.OrdinalIgnoreCase)
            && string.Equals(r.EnforcementMode, "Enforce", StringComparison.OrdinalIgnoreCase)
            && string.Equals(r.Verdict, "Redact", StringComparison.OrdinalIgnoreCase));

    public bool HasEnforcedPostModelDenyRules() =>
        _orderedRules.Any(r =>
            string.Equals(r.Phase, "PostModelCall", StringComparison.OrdinalIgnoreCase)
            && string.Equals(r.EnforcementMode, "Enforce", StringComparison.OrdinalIgnoreCase)
            && string.Equals(r.Verdict, "Deny", StringComparison.OrdinalIgnoreCase));

    public async ValueTask<GuardrailEvaluationResult> EvaluateEnforcedPostModelDenyAsync(
        string text,
        bool emitAuditHit,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new GuardrailEvaluationResult(false, null, false, null, null);
        }

        foreach (var rule in _orderedRules)
        {
            if (!string.Equals(rule.Phase, "PostModelCall", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(rule.EnforcementMode, "Enforce", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(rule.Verdict, "Deny", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!TryEvaluateCondition(rule.Condition, text, arguments: null, out var detail))
            {
                continue;
            }

            var msg = BuildRuleMessage(rule, detail);
            if (emitAuditHit && onRuleHit is not null)
            {
                await onRuleHit(
                    new GuardrailHitEvent(
                        rule.Id,
                        rule.Name,
                        "PostModelCall",
                        rule.Verdict,
                        rule.EnforcementMode,
                        WasEnforced: true,
                        AgentName: agentSlug,
                        ToolName: null,
                        MatchedDetail: detail),
                    ct).ConfigureAwait(false);
            }

            return new GuardrailEvaluationResult(true, rule, ShouldEnforce: true, msg, detail);
        }

        return new GuardrailEvaluationResult(false, null, false, null, null);
    }

    public async ValueTask<string> RedactPostModelChunkAsync(
        string text,
        bool emitAuditHit,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var current = text;
        foreach (var rule in _orderedRules)
        {
            if (!string.Equals(rule.Phase, "PostModelCall", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(rule.EnforcementMode, "Enforce", StringComparison.OrdinalIgnoreCase)
                || !string.Equals(rule.Verdict, "Redact", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!TryEvaluateCondition(rule.Condition, current, arguments: null, out var detail))
            {
                continue;
            }

            if (emitAuditHit && onRuleHit is not null)
            {
                await onRuleHit(
                    new GuardrailHitEvent(
                        rule.Id,
                        rule.Name,
                        "PostModelCall",
                        rule.Verdict,
                        rule.EnforcementMode,
                        WasEnforced: true,
                        AgentName: agentSlug,
                        ToolName: null,
                        MatchedDetail: detail),
                    ct).ConfigureAwait(false);
            }

            var mask = string.IsNullOrWhiteSpace(rule.MessageTemplate)
                ? "[POLICY_REDACTED]"
                : rule.MessageTemplate.Trim();
            current = ApplyTextRedaction(rule.Condition, current, mask);
        }

        return current;
    }

    public async ValueTask<GuardrailEvaluationResult> EvaluateTextPhaseAsync(
        string phase,
        string? text,
        string? toolName,
        bool emitAuditHit,
        CancellationToken ct)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new GuardrailEvaluationResult(false, null, false, null, null);
        }

        foreach (var rule in _orderedRules)
        {
            if (!string.Equals(rule.Phase, phase, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (toolName is not null && !string.IsNullOrWhiteSpace(rule.ToolNamePattern) && !IsWildcardMatch(rule.ToolNamePattern, toolName))
            {
                continue;
            }

            if (!TryEvaluateCondition(rule.Condition, text, arguments: null, out var detail))
            {
                continue;
            }

            var enforce = string.Equals(rule.EnforcementMode, "Enforce", StringComparison.OrdinalIgnoreCase);
            var msg = BuildRuleMessage(rule, detail);

            if (emitAuditHit && onRuleHit is not null)
            {
                await onRuleHit(
                    new GuardrailHitEvent(
                        rule.Id,
                        rule.Name,
                        phase,
                        rule.Verdict,
                        rule.EnforcementMode,
                        WasEnforced: enforce,
                        AgentName: agentSlug,
                        ToolName: toolName,
                        MatchedDetail: detail),
                    ct).ConfigureAwait(false);
            }

            if (!enforce)
            {
                // AuditOnly shadow mode records the hit and continues evaluating lower-priority rules.
                continue;
            }

            return new GuardrailEvaluationResult(true, rule, ShouldEnforce: true, msg, detail);
        }

        return new GuardrailEvaluationResult(false, null, false, null, null);
    }

    public async ValueTask<GuardrailEvaluationResult> EvaluatePreToolCallAsync(
        string toolName,
        IDictionary<string, object?>? arguments,
        bool emitAuditHit,
        CancellationToken ct)
    {
        var serializedArgs = arguments is { Count: > 0 }
            ? JsonSerializer.Serialize(arguments)
            : "{}";

        foreach (var rule in _orderedRules)
        {
            if (!string.Equals(rule.Phase, "PreToolCall", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!IsWildcardMatch(rule.ToolNamePattern, toolName))
            {
                continue;
            }

            if (!TryEvaluateCondition(rule.Condition, serializedArgs, arguments, out var detail))
            {
                continue;
            }

            var enforce = string.Equals(rule.EnforcementMode, "Enforce", StringComparison.OrdinalIgnoreCase);
            var msg = BuildRuleMessage(rule, detail);

            if (emitAuditHit && onRuleHit is not null)
            {
                await onRuleHit(
                    new GuardrailHitEvent(
                        rule.Id,
                        rule.Name,
                        "PreToolCall",
                        rule.Verdict,
                        rule.EnforcementMode,
                        WasEnforced: enforce,
                        AgentName: agentSlug,
                        ToolName: toolName,
                        MatchedDetail: detail),
                    ct).ConfigureAwait(false);
            }

            if (!enforce)
            {
                continue;
            }

            return new GuardrailEvaluationResult(true, rule, ShouldEnforce: true, msg, detail);
        }

        return new GuardrailEvaluationResult(false, null, false, null, null);
    }

    public static string ApplyTextRedaction(GuardrailConditionSpec condition, string input, string replacement)
    {
        var output = input;
        if (!string.IsNullOrWhiteSpace(condition.TextRegex))
        {
            output = Regex.Replace(output, condition.TextRegex, replacement, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
        }

        foreach (var kw in condition.Keywords)
        {
            if (!string.IsNullOrWhiteSpace(kw))
            {
                output = Regex.Replace(output, Regex.Escape(kw), replacement, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
            }
        }

        return output;
    }

    public static bool TryEvaluateCondition(
        GuardrailConditionSpec condition,
        string? textPayload,
        IDictionary<string, object?>? arguments,
        out string matchedDetail)
    {
        var checks = new List<(bool Passed, string Detail)>();

        if (!string.IsNullOrWhiteSpace(condition.TextRegex))
        {
            var target = textPayload ?? string.Empty;
            var m = Regex.Match(target, condition.TextRegex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
            checks.Add((m.Success, m.Success ? $"regex '{condition.TextRegex}' matched '{Truncate(m.Value, 60)}'" : "regex mismatch"));
        }

        if (condition.Keywords is { Count: > 0 })
        {
            var target = textPayload ?? string.Empty;
            var hitKw = condition.Keywords.FirstOrDefault(k => !string.IsNullOrWhiteSpace(k) && target.Contains(k, StringComparison.OrdinalIgnoreCase));
            checks.Add((hitKw is not null, hitKw is not null ? $"keyword '{hitKw}' matched" : "keyword mismatch"));
        }

        if (condition.ArgumentAssertions is { Count: > 0 })
        {
            JsonDocument? parsedDoc = null;
            if (arguments is null && !string.IsNullOrWhiteSpace(textPayload) && textPayload.TrimStart().StartsWith('{'))
            {
                try
                {
                    parsedDoc = JsonDocument.Parse(textPayload);
                }
                catch (JsonException)
                {
                    parsedDoc = null;
                }
            }

            try
            {
                foreach (var assertion in condition.ArgumentAssertions)
                {
                    var extracted = ExtractArgumentValue(assertion.Path, arguments, parsedDoc?.RootElement);
                    var ok = EvaluateAssertion(extracted, assertion.Operator, assertion.Value);
                    checks.Add((ok, ok
                        ? $"arg '{assertion.Path}' ({extracted ?? "null"}) {assertion.Operator} '{assertion.Value}'"
                        : $"arg '{assertion.Path}' mismatch"));
                }
            }
            finally
            {
                parsedDoc?.Dispose();
            }
        }

        // Empty condition matches unconditionally for the targeted phase/tool pattern.
        if (checks.Count == 0)
        {
            matchedDetail = "unconditional tool/phase match";
            return true;
        }

        var matchAny = string.Equals(condition.MatchMode, "any", StringComparison.OrdinalIgnoreCase);
        var passed = matchAny ? checks.Any(c => c.Passed) : checks.All(c => c.Passed);
        matchedDetail = passed
            ? string.Join("; ", checks.Where(c => c.Passed).Select(c => c.Detail))
            : string.Empty;
        return passed;
    }

    private static string? ExtractArgumentValue(
        string path,
        IDictionary<string, object?>? arguments,
        JsonElement? fallbackRoot)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var segments = path.Trim().Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (segments.Length == 0)
        {
            return null;
        }

        if (arguments is not null)
        {
            object? currentObj = null;
            var foundTop = false;
            foreach (var kv in arguments)
            {
                if (string.Equals(kv.Key, segments[0], StringComparison.OrdinalIgnoreCase))
                {
                    currentObj = kv.Value;
                    foundTop = true;
                    break;
                }
            }

            if (foundTop)
            {
                if (segments.Length == 1)
                {
                    return UnwrapToString(currentObj);
                }

                if (currentObj is JsonElement je)
                {
                    return NavigateJsonElement(je, segments.AsSpan(1));
                }

                var serialized = JsonSerializer.SerializeToElement(currentObj);
                return NavigateJsonElement(serialized, segments.AsSpan(1));
            }
        }

        if (fallbackRoot.HasValue)
        {
            return NavigateJsonElement(fallbackRoot.Value, segments);
        }

        return null;
    }

    private static string? NavigateJsonElement(JsonElement current, ReadOnlySpan<string> segments)
    {
        var cursor = current;
        foreach (var seg in segments)
        {
            if (cursor.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var matched = false;
            foreach (var prop in cursor.EnumerateObject())
            {
                if (string.Equals(prop.Name, seg, StringComparison.OrdinalIgnoreCase))
                {
                    cursor = prop.Value;
                    matched = true;
                    break;
                }
            }

            if (!matched)
            {
                return null;
            }
        }

        return JsonElementToString(cursor);
    }

    private static string? UnwrapToString(object? val) => val switch
    {
        null => null,
        JsonElement je => JsonElementToString(je),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => val.ToString()
    };

    private static string? JsonElementToString(JsonElement el) => el.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => el.GetString(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number => el.GetRawText(),
        _ => el.GetRawText()
    };

    private static bool EvaluateAssertion(string? actual, string op, string? expected)
    {
        var normOp = op.Trim().ToLowerInvariant();
        if (normOp == "exists")
        {
            return !string.IsNullOrEmpty(actual);
        }

        if (normOp == "empty")
        {
            return string.IsNullOrEmpty(actual);
        }

        var exp = expected ?? string.Empty;
        if (normOp is ">" or ">=" or "<" or "<=")
        {
            if (!double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out var aNum)
                || !double.TryParse(exp, NumberStyles.Float, CultureInfo.InvariantCulture, out var eNum))
            {
                return false;
            }

            return normOp switch
            {
                ">" => aNum > eNum,
                ">=" => aNum >= eNum,
                "<" => aNum < eNum,
                "<=" => aNum <= eNum,
                _ => false
            };
        }

        return normOp switch
        {
            "==" or "eq" => string.Equals(actual ?? string.Empty, exp, StringComparison.OrdinalIgnoreCase),
            "!=" or "neq" => !string.Equals(actual ?? string.Empty, exp, StringComparison.OrdinalIgnoreCase),
            "contains" => actual is not null && actual.Contains(exp, StringComparison.OrdinalIgnoreCase),
            "not_contains" => actual is null || !actual.Contains(exp, StringComparison.OrdinalIgnoreCase),
            "regex" => actual is not null && !string.IsNullOrWhiteSpace(exp)
                && Regex.IsMatch(actual, exp, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout),
            _ => false
        };
    }

    public static bool IsAgentMatch(string? targetAgentSlug, string actualSlug) =>
        string.IsNullOrWhiteSpace(targetAgentSlug)
        || targetAgentSlug == "*"
        || string.Equals(targetAgentSlug.Trim(), actualSlug, StringComparison.OrdinalIgnoreCase);

    public static bool IsWildcardMatch(string? pattern, string value)
    {
        if (string.IsNullOrWhiteSpace(pattern) || pattern.Trim() == "*")
        {
            return true;
        }

        var p = pattern.Trim();
        if (!p.Contains('*'))
        {
            return string.Equals(p, value, StringComparison.OrdinalIgnoreCase);
        }

        var regex = "^" + Regex.Escape(p).Replace("\\*", ".*", StringComparison.Ordinal) + "$";
        return Regex.IsMatch(value, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
    }

    private static string BuildRuleMessage(GuardrailRuleSpec rule, string detail) =>
        string.IsNullOrWhiteSpace(rule.MessageTemplate)
            ? $"命中动态策略护栏「{rule.Name}」（{detail}）"
            : rule.MessageTemplate.Trim();

    private static string Truncate(string s, int max) => s.Length <= max ? s : $"{s[..max]}...";
}

/// <summary>
/// ChatClient middleware enforcing PreModelCall and PostModelCall dynamic guardrail rules.
/// </summary>
public sealed class PolicyGuardrailChatClient(
    IChatClient innerClient,
    EnterpriseGuardrailEvaluator evaluator) : DelegatingChatClient(innerClient)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var prepared = await PrepareInboundAsync(messages, cancellationToken).ConfigureAwait(false);
        var response = await base.GetResponseAsync(prepared, options, cancellationToken).ConfigureAwait(false);

        foreach (var msg in response.Messages)
        {
            if (msg.Role != ChatRole.Assistant || string.IsNullOrEmpty(msg.Text))
            {
                continue;
            }

            var postEval = await evaluator.EvaluateTextPhaseAsync("PostModelCall", msg.Text, toolName: null, emitAuditHit: true, cancellationToken).ConfigureAwait(false);
            if (!postEval.Matched || postEval.Rule is null)
            {
                continue;
            }

            if (string.Equals(postEval.Rule.Verdict, "Deny", StringComparison.OrdinalIgnoreCase))
            {
                ReplaceMessageText(msg, $"[策略护栏拦截] {postEval.Message}");
            }
            else if (string.Equals(postEval.Rule.Verdict, "Redact", StringComparison.OrdinalIgnoreCase))
            {
                var mask = string.IsNullOrWhiteSpace(postEval.Rule.MessageTemplate) ? "[POLICY_REDACTED]" : postEval.Rule.MessageTemplate.Trim();
                ReplaceMessageText(msg, EnterpriseGuardrailEvaluator.ApplyTextRedaction(postEval.Rule.Condition, msg.Text, mask));
            }
        }

        return response;
    }

    private const int StreamingHoldbackChars = 128;

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var prepared = await PrepareInboundAsync(messages, cancellationToken).ConfigureAwait(false);
        var fullText = new StringBuilder();
        var hasDenyRules = evaluator.HasEnforcedPostModelDenyRules();
        var useHoldbackBuffer = evaluator.HasEnforcedPostModelRedactRules() || hasDenyRules;
        var pending = useHoldbackBuffer ? new StringBuilder() : null;
        ChatRole? lastRole = null;
        string? lastMessageId = null;

        async ValueTask ThrowIfPostModelDeniedAsync()
        {
            if (!hasDenyRules || fullText.Length == 0)
            {
                return;
            }

            var denyEval = await evaluator
                .EvaluateEnforcedPostModelDenyAsync(fullText.ToString(), emitAuditHit: true, cancellationToken)
                .ConfigureAwait(false);
            if (denyEval.Matched && denyEval.Rule is not null)
            {
                throw new AgentGuardrailDeniedException(
                    denyEval.Rule.Id,
                    denyEval.Rule.Name,
                    "PostModelCall",
                    denyEval.Message ?? $"模型输出已被策略护栏「{denyEval.Rule.Name}」拦截");
            }
        }

        await foreach (var update in base.GetStreamingResponseAsync(prepared, options, cancellationToken).ConfigureAwait(false))
        {
            lastRole = update.Role ?? lastRole;
            lastMessageId = update.MessageId ?? lastMessageId;

            if (!useHoldbackBuffer)
            {
                if (!string.IsNullOrEmpty(update.Text))
                {
                    fullText.Append(update.Text);
                }

                yield return update;
                continue;
            }

            var emittedAny = false;
            var hasText = false;
            var nonTextContents = new List<AIContent>();

            foreach (var content in update.Contents)
            {
                if (content is TextContent tc && !string.IsNullOrEmpty(tc.Text))
                {
                    hasText = true;
                    fullText.Append(tc.Text);
                    pending!.Append(tc.Text);
                }
                else
                {
                    nonTextContents.Add(content);
                }
            }

            if (hasText)
            {
                // Pre-check accumulated stream text BEFORE yielding any buffered delta to the client.
                await ThrowIfPostModelDeniedAsync().ConfigureAwait(false);

                // Run redaction across the entire pending buffer (including holdback tail) before slicing,
                // so sensitive patterns spanning chunk boundaries are redacted prior to flushing the prefix.
                var redactedWindow = await evaluator
                    .RedactPostModelChunkAsync(pending!.ToString(), emitAuditHit: true, cancellationToken)
                    .ConfigureAwait(false);
                if (!string.Equals(redactedWindow, pending.ToString(), StringComparison.Ordinal))
                {
                    pending.Clear();
                    pending.Append(redactedWindow);
                }
            }

            if (hasText && pending!.Length > StreamingHoldbackChars)
            {
                var flushText = ExtractSafeChunk(pending);
                if (flushText.Length > 0)
                {
                    yield return CloneUpdateWithContents(update, [new TextContent(flushText)]);
                    emittedAny = true;
                }
            }

            if (nonTextContents.Count > 0)
            {
                if (pending!.Length > 0 && nonTextContents.Any(c => c is FunctionCallContent))
                {
                    await ThrowIfPostModelDeniedAsync().ConfigureAwait(false);
                    var sanitized = await evaluator.RedactPostModelChunkAsync(pending.ToString(), emitAuditHit: true, cancellationToken).ConfigureAwait(false);
                    pending.Clear();
                    yield return CloneUpdateWithContents(update, [new TextContent(sanitized)]);
                }

                yield return CloneUpdateWithContents(update, nonTextContents);
                emittedAny = true;
            }

            if (!emittedAny && !hasText)
            {
                yield return update;
            }
        }

        await ThrowIfPostModelDeniedAsync().ConfigureAwait(false);

        if (pending is { Length: > 0 })
        {
            var sanitized = await evaluator.RedactPostModelChunkAsync(pending.ToString(), emitAuditHit: true, cancellationToken).ConfigureAwait(false);
            yield return new ChatResponseUpdate(lastRole ?? ChatRole.Assistant, [new TextContent(sanitized)])
            {
                MessageId = lastMessageId
            };
        }

        // Run final AuditOnly evaluation on full streamed assistant text when no enforced Deny rule already terminated the stream.
        if (fullText.Length > 0)
        {
            var postEval = await evaluator.EvaluateTextPhaseAsync("PostModelCall", fullText.ToString(), toolName: null, emitAuditHit: !hasDenyRules, cancellationToken).ConfigureAwait(false);
            if (postEval.Matched && postEval.Rule is not null && string.Equals(postEval.Rule.Verdict, "Deny", StringComparison.OrdinalIgnoreCase))
            {
                throw new AgentGuardrailDeniedException(
                    postEval.Rule.Id,
                    postEval.Rule.Name,
                    "PostModelCall",
                    postEval.Message ?? $"模型输出已被策略护栏「{postEval.Rule.Name}」拦截");
            }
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

    private async Task<List<ChatMessage>> PrepareInboundAsync(IEnumerable<ChatMessage> messages, CancellationToken ct)
    {
        var list = messages.ToList();

        // Collect all trailing user messages added since the last assistant/tool turn so multi-message or steered turns are all checked.
        var trailingUserIndices = new List<int>();
        for (var i = list.Count - 1; i >= 0; i--)
        {
            var role = list[i].Role;
            if (role == ChatRole.Assistant || role == ChatRole.Tool)
            {
                break;
            }

            if (role == ChatRole.User && !string.IsNullOrWhiteSpace(list[i].Text))
            {
                trailingUserIndices.Add(i);
            }
        }

        trailingUserIndices.Reverse();
        foreach (var idx in trailingUserIndices)
        {
            var userMsg = list[idx];
            var preEval = await evaluator.EvaluateTextPhaseAsync("PreModelCall", userMsg.Text, toolName: null, emitAuditHit: true, ct).ConfigureAwait(false);
            if (!preEval.Matched || preEval.Rule is null)
            {
                continue;
            }

            if (string.Equals(preEval.Rule.Verdict, "Deny", StringComparison.OrdinalIgnoreCase))
            {
                throw new AgentGuardrailDeniedException(
                    preEval.Rule.Id,
                    preEval.Rule.Name,
                    "PreModelCall",
                    preEval.Message ?? $"输入消息已被策略护栏「{preEval.Rule.Name}」拦截");
            }

            if (string.Equals(preEval.Rule.Verdict, "Redact", StringComparison.OrdinalIgnoreCase))
            {
                var mask = string.IsNullOrWhiteSpace(preEval.Rule.MessageTemplate) ? "[POLICY_REDACTED]" : preEval.Rule.MessageTemplate.Trim();
                var cloned = userMsg.Clone();
                ReplaceMessageText(cloned, EnterpriseGuardrailEvaluator.ApplyTextRedaction(preEval.Rule.Condition, userMsg.Text!, mask));
                list[idx] = cloned;
            }
        }

        return list;
    }

    private static void ReplaceMessageText(ChatMessage message, string replacementText)
    {
        var replaced = false;
        for (var i = message.Contents.Count - 1; i >= 0; i--)
        {
            if (message.Contents[i] is TextContent)
            {
                if (!replaced)
                {
                    message.Contents[i] = new TextContent(replacementText);
                    replaced = true;
                }
                else
                {
                    message.Contents.RemoveAt(i);
                }
            }
        }

        if (!replaced)
        {
            message.Contents.Add(new TextContent(replacementText));
        }
    }
}

/// <summary>
/// Intercepts all outbound ToolApprovalRequestContent items in a turn that match an enforced PreToolCall Deny rule,
/// immediately denying them in-band instead of surfacing forbidden approval prompts to the user.
/// Supports multi-tool parallel batches cleanly (all-denied batches loop back in-band; mixed batches strip denied
/// requests while preserving valid human-approval requests).
/// </summary>
public sealed class PolicyDeniedApprovalInterceptingAgent(
    AIAgent innerAgent,
    EnterpriseGuardrailEvaluator evaluator) : DelegatingAIAgent(innerAgent)
{
    protected override async Task<AgentResponse> RunCoreAsync(
        IEnumerable<ChatMessage> messages,
        AgentSession? session = null,
        AgentRunOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        session ??= await InnerAgent.CreateSessionAsync(cancellationToken).ConfigureAwait(false);
        var currentMessages = messages;

        for (var pass = 0; pass < 4; pass++)
        {
            var response = await InnerAgent.RunAsync(currentMessages, session, options, cancellationToken).ConfigureAwait(false);
            var allApprovalRequests = response.Messages
                .SelectMany(m => m.Contents)
                .OfType<ToolApprovalRequestContent>()
                .ToList();

            if (allApprovalRequests.Count == 0)
            {
                return response;
            }

            List<(ToolApprovalRequestContent Request, string Reason)> deniedRequests = [];
            var deniedRequestIds = new HashSet<string>(StringComparer.Ordinal);
            var allowedCount = 0;

            foreach (var approvalReq in allApprovalRequests)
            {
                if (approvalReq.ToolCall is FunctionCallContent fnCall)
                {
                    var eval = await evaluator.EvaluatePreToolCallAsync(fnCall.Name, fnCall.Arguments, emitAuditHit: true, cancellationToken).ConfigureAwait(false);
                    if (eval.Matched && eval.Rule is not null && string.Equals(eval.Rule.Verdict, "Deny", StringComparison.OrdinalIgnoreCase))
                    {
                        var reason = $"[Policy Guardrail Denied: {eval.Rule.Name}] {eval.Message}. Do not retry this forbidden call.";
                        deniedRequests.Add((approvalReq, reason));
                        deniedRequestIds.Add(approvalReq.RequestId);
                        continue;
                    }
                }

                allowedCount++;
            }

            if (deniedRequests.Count == 0)
            {
                return response;
            }

            // If all surfaced approval requests in this turn were denied, reply to ALL of them in-band so the model can recover.
            if (allowedCount == 0)
            {
                IList<AIContent> rejections = deniedRequests
                    .Select(d => (AIContent)d.Request.CreateResponse(approved: false, reason: d.Reason))
                    .ToList();
                currentMessages = [new ChatMessage(ChatRole.User, rejections)];
                continue;
            }

            // Mixed parallel batch: strip denied approval requests so only permitted approvals reach the user,
            // and append a visible guardrail notice for the blocked tool calls.
            foreach (var msg in response.Messages)
            {
                for (var i = msg.Contents.Count - 1; i >= 0; i--)
                {
                    if (msg.Contents[i] is ToolApprovalRequestContent req && deniedRequestIds.Contains(req.RequestId))
                    {
                        msg.Contents.RemoveAt(i);
                    }
                }
            }

            var noticeText = string.Join("\n", deniedRequests.Select(d => $"> {d.Reason}"));
            response.Messages.Add(new ChatMessage(ChatRole.Assistant, noticeText));
            return response;
        }

        return await InnerAgent.RunAsync(currentMessages, session, options, cancellationToken).ConfigureAwait(false);
    }

    protected override async IAsyncEnumerable<AgentResponseUpdate> RunCoreStreamingAsync(
        IEnumerable<ChatMessage> messages,
        AgentSession? session = null,
        AgentRunOptions? options = null,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        session ??= await InnerAgent.CreateSessionAsync(cancellationToken).ConfigureAwait(false);
        var currentMessages = messages;

        for (var pass = 0; pass < 4; pass++)
        {
            List<(ToolApprovalRequestContent Request, string Reason)> deniedRequests = [];
            var allowedCount = 0;

            await foreach (var update in InnerAgent.RunStreamingAsync(currentMessages, session, options, cancellationToken).ConfigureAwait(false))
            {
                var approvalReqs = update.Contents.OfType<ToolApprovalRequestContent>().ToList();
                if (approvalReqs.Count == 0)
                {
                    yield return update;
                    continue;
                }

                List<AIContent> keptContents = [];
                var strippedAny = false;
                foreach (var content in update.Contents)
                {
                    if (content is ToolApprovalRequestContent approvalReq && approvalReq.ToolCall is FunctionCallContent fnCall)
                    {
                        var eval = await evaluator.EvaluatePreToolCallAsync(fnCall.Name, fnCall.Arguments, emitAuditHit: true, cancellationToken).ConfigureAwait(false);
                        if (eval.Matched && eval.Rule is not null && string.Equals(eval.Rule.Verdict, "Deny", StringComparison.OrdinalIgnoreCase))
                        {
                            var reason = $"[Policy Guardrail Denied: {eval.Rule.Name}] {eval.Message}. Do not retry this forbidden call.";
                            deniedRequests.Add((approvalReq, reason));
                            strippedAny = true;
                            continue;
                        }

                        allowedCount++;
                    }
                    else if (content is ToolApprovalRequestContent)
                    {
                        allowedCount++;
                    }

                    keptContents.Add(content);
                }

                if (!strippedAny)
                {
                    yield return update;
                }
                else if (keptContents.Count > 0)
                {
                    yield return new AgentResponseUpdate(update.Role ?? ChatRole.Assistant, keptContents)
                    {
                        MessageId = update.MessageId,
                        ResponseId = update.ResponseId,
                        AuthorName = update.AuthorName,
                        CreatedAt = update.CreatedAt,
                        FinishReason = update.FinishReason
                    };
                }
            }

            if (deniedRequests.Count == 0)
            {
                yield break;
            }

            if (allowedCount > 0)
            {
                // Mixed batch: emit notice for denied tools and let caller resolve the remaining allowed approvals.
                var noticeText = "\n\n" + string.Join("\n", deniedRequests.Select(d => $"> {d.Reason}"));
                yield return new AgentResponseUpdate(ChatRole.Assistant, noticeText);
                yield break;
            }

            IList<AIContent> rejections = deniedRequests
                .Select(d => (AIContent)d.Request.CreateResponse(approved: false, reason: d.Reason))
                .ToList();
            currentMessages = [new ChatMessage(ChatRole.User, rejections)];
        }
    }
}
