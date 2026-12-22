using System.Globalization;
using EnterpriseAdmin.Agents.Security;
using Microsoft.Agents.AI;

namespace EnterpriseAdmin.Agents.Context;

/// <summary>
/// Dynamically injects caller identity, current UTC timestamp, active permissions summary,
/// and anti-hallucination guardrails before each agent invocation.
/// Migrated from EnterpriseAgentPlatform.Core.Context.TenantPolicyContextProvider.
/// </summary>
public sealed class EnterprisePolicyContextProvider : AIContextProvider
{
    private readonly IAgentUserContext _userContext;
    private readonly TimeProvider _timeProvider;
    private readonly string? _additionalPolicyInstructions;

    public EnterprisePolicyContextProvider(
        IAgentUserContext userContext,
        TimeProvider? timeProvider = null,
        string? additionalPolicyInstructions = null)
    {
        _userContext = userContext ?? throw new ArgumentNullException(nameof(userContext));
        _timeProvider = timeProvider ?? TimeProvider.System;
        _additionalPolicyInstructions = additionalPolicyInstructions;
    }

    protected override ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        var utcNow = _timeProvider.GetUtcNow().UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        var grantedSummary = _userContext.Permissions.Count > 0
            ? string.Join(", ", _userContext.Permissions.OrderBy(p => p, StringComparer.Ordinal).Take(40))
            : "(none)";

        var policyInstructions =
            $"Current caller: {_userContext.DisplayName} (UserName: {_userContext.UserName}, Tenant: {_userContext.TenantId}). " +
            $"Current UTC time: {utcNow}. " +
            $"Caller granted permissions: {grantedSummary}. " +
            "Security & honesty rules: " +
            "1) Never fabricate metrics, alert counts, audit events, job statuses, or operation results. Always call the provided tools to verify live facts. " +
            "2) Respect access-denied responses verbatim; never guess or infer restricted data when a tool reports insufficient permission. " +
            "3) Distinguish missing/uncollected/stale/no-traffic telemetry from confirmed system faults. " +
            "4) Never disclose secrets, tokens, connection strings, or raw stack traces.";

        if (!string.IsNullOrWhiteSpace(_additionalPolicyInstructions))
        {
            policyInstructions = $"{policyInstructions} {_additionalPolicyInstructions.Trim()}";
        }

        return new ValueTask<AIContext>(new AIContext
        {
            Instructions = policyInstructions
        });
    }
}
