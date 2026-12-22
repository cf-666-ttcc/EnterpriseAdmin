using System.Text;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

/// <summary>
/// Unified background read-only AI execution engine for cross-module domain events and scheduled jobs.
/// Enforces F14 module state, module AI policy, daily token budget, redaction guardrail, and audit logging.
/// </summary>
public sealed class AgentBackgroundRunner(
    IAuthorizationScopeService authScope,
    AgentProviderService providerService,
    AgentUsageService usageService,
    IEnumerable<IAgentToolCatalogProvider> toolCatalogProviders,
    ISystemSettingsReader settings,
    IOptionsMonitor<AgentProviderOptions> optionsMonitor,
    ILoggerFactory loggerFactory,
    IServiceProvider serviceProvider,
    TimeProvider clock,
    IModuleStateProvider? moduleStates = null,
    IModuleAgentPolicyProvider? moduleAgentPolicies = null) : IAgentBackgroundRunner
{
    public async Task<AgentBackgroundRunResult> RunReadOnlyAsync(
        AgentBackgroundRunRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var traceId = string.IsNullOrWhiteSpace(request.TraceId) ? Guid.NewGuid().ToString("N") : request.TraceId;

        if (!optionsMonitor.CurrentValue.Enabled)
        {
            return Fail("AGENT_FEATURE_DISABLED", "智能助手功能未启用");
        }

        // L1: F14 runtime module checks
        if (moduleStates is not null)
        {
            if (!await moduleStates.IsEnabledAsync(AgentsModule.ModuleKey, ct))
            {
                return Fail("MODULE_DISABLED", "智能体模块已停用");
            }

            if (!string.IsNullOrWhiteSpace(request.OwnerModuleKey)
                && !await moduleStates.IsEnabledAsync(request.OwnerModuleKey, ct))
            {
                return Fail("MODULE_DISABLED", $"所属模块 '{request.OwnerModuleKey}' 已停用");
            }
        }

        // L2: Module-level AI policy check
        if (moduleAgentPolicies is not null && !string.IsNullOrWhiteSpace(request.OwnerModuleKey))
        {
            var ownerPolicy = await moduleAgentPolicies.GetPolicyAsync(request.OwnerModuleKey, ct);
            if (!ownerPolicy.IsAiEnabled || !ownerPolicy.AllowReadTools)
            {
                return Fail("MODULE_AI_DISABLED", $"模块 '{request.OwnerModuleKey}' 的 AI 能力或只读工具未启用");
            }
        }

        // Daily token budget guardrail
        try
        {
            await usageService.EnsureWithinBudgetAsync(request.ActingUserId, ct);
        }
        catch (ApiException ex)
        {
            return Fail(ex.Code, ex.Title);
        }

        var resolution = await providerService.ResolveDefaultClientForBackgroundAsync(ct);
        if (!resolution.IsReady || resolution.Client?.Resolution.ChatClient is null)
        {
            return Fail(resolution.UnavailableCode ?? "AGENT_NOT_CONFIGURED", "默认模型供应商未就绪");
        }

        // Build read-only user context (either acting user's live permissions or scoped system background context)
        IAgentUserContext userContext;
        if (request.ActingUserId.HasValue)
        {
            var liveAuth = await authScope.GetCurrentUserContextAsync(request.ActingUserId.Value, ct);
            userContext = new EnterpriseAgentUserContext(liveAuth, traceId);
        }
        else
        {
            userContext = new BackgroundSystemAgentUserContext(traceId);
        }

        var (tools, loadedToolNames) = await CollectReadOnlyToolsAsync(request.OwnerModuleKey, request.AllowedToolNames, userContext, ct);

        var effectiveInstructions = AgentRuntimeService.RenderInstructionVariables(
            request.Instructions,
            userContext,
            clock.GetUtcNow().UtcDateTime);

        var allStatuses = moduleStates is not null
            ? await moduleStates.GetAllStatusesAsync(ct)
            : null;
        var allPolicies = moduleAgentPolicies is not null
            ? await moduleAgentPolicies.GetAllPoliciesAsync(ct)
            : null;
        var moduleGuidance = AgentRuntimeService.BuildModuleGuidanceSection(
            request.OwnerModuleKey,
            loadedToolNames,
            allStatuses,
            allPolicies,
            userContext,
            clock.GetUtcNow().UtcDateTime);
        if (!string.IsNullOrWhiteSpace(moduleGuidance))
        {
            effectiveInstructions = $"{effectiveInstructions}\n\n{moduleGuidance}";
        }

        var outputRedaction = optionsMonitor.CurrentValue.OutputRedactionEnabled;
        var rawRedaction = await settings.TryGetValueAsync(AgentsModule.SettingOutputRedactionEnabled, ct);
        if (bool.TryParse(rawRedaction, out var parsedRedaction))
        {
            outputRedaction = parsedRedaction;
        }

        var agent = EnterpriseAgentFactory.CreateAgent(
            chatClient: resolution.Client.Resolution.ChatClient,
            userContext: userContext,
            options: new EnterpriseAgentCreationOptions(
                Name: request.PreferredAgentSlug ?? $"bg-{request.OwnerModuleKey}",
                Description: request.Purpose,
                Instructions: effectiveInstructions,
                Tools: tools,
                Temperature: resolution.Client.Temperature,
                MaxOutputTokens: Math.Min(resolution.Client.MaxOutputTokens, 1024),
                MaxToolRounds: Math.Clamp(request.MaxToolRounds, 1, 6),
                SkillsDirectory: null,
                EnableSensitiveDataRedaction: outputRedaction),
            loggerFactory: loggerFactory,
            services: serviceProvider,
            timeProvider: clock);

        var session = await agent.CreateSessionAsync(ct);
        var textBuilder = new StringBuilder();
        long? inputTokens = null;
        long? outputTokens = null;

        await foreach (var update in agent.RunStreamingAsync(
            [new ChatMessage(ChatRole.User, request.Prompt)],
            session,
            cancellationToken: ct))
        {
            foreach (var content in update.Contents)
            {
                if (content is TextContent tc && !string.IsNullOrEmpty(tc.Text))
                {
                    textBuilder.Append(tc.Text);
                }
                else if (content is UsageContent uc)
                {
                    if (uc.Details.InputTokenCount is { } inTok)
                    {
                        inputTokens = (inputTokens ?? 0) + inTok;
                    }

                    if (uc.Details.OutputTokenCount is { } outTok)
                    {
                        outputTokens = (outputTokens ?? 0) + outTok;
                    }
                }
            }
        }

        var finalText = outputRedaction
            ? SensitiveDataRedactor.Redact(textBuilder.ToString().Trim()).Text
            : textBuilder.ToString().Trim();

        return new AgentBackgroundRunResult(
            Succeeded: true,
            OutputText: finalText,
            ProviderName: resolution.ProviderName,
            Model: resolution.Model,
            InputTokens: inputTokens,
            OutputTokens: outputTokens,
            FailureCode: null,
            FailureMessage: null);
    }

    private async Task<(IReadOnlyList<AITool> Tools, IReadOnlyList<string> ToolNames)> CollectReadOnlyToolsAsync(
        string ownerModuleKey,
        IReadOnlyCollection<string>? allowedToolNames,
        IAgentUserContext userContext,
        CancellationToken ct)
    {
        if (allowedToolNames is { Count: 0 })
        {
            return ([], []);
        }

        var allowSet = allowedToolNames?.ToHashSet(StringComparer.Ordinal);
        var result = new List<AITool>();
        var resultNames = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var provider in toolCatalogProviders)
        {
            if (!string.IsNullOrWhiteSpace(ownerModuleKey)
                && !string.Equals(provider.OwnerModuleKey, ownerModuleKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (moduleStates is not null && !await moduleStates.IsEnabledAsync(provider.OwnerModuleKey, ct))
            {
                continue;
            }

            var policy = moduleAgentPolicies is not null
                ? await moduleAgentPolicies.GetPolicyAsync(provider.OwnerModuleKey, ct)
                : null;
            if (policy is not null && (!policy.IsAiEnabled || !policy.AllowReadTools))
            {
                continue;
            }

            var readOnlyAllowed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in provider.DescribeTools())
            {
                if (item.IsWriteOperation)
                {
                    continue;
                }

                if (allowSet is not null && !allowSet.Contains(item.Name))
                {
                    continue;
                }

                if (policy is not null && !ModuleAgentPolicyProvider.EvaluateToolAccess(policy, item.Name, isWriteOperation: false).Allowed)
                {
                    continue;
                }

                readOnlyAllowed.Add(item.Name);
            }

            if (readOnlyAllowed.Count == 0)
            {
                continue;
            }

            foreach (var desc in provider.CreateTools(userContext, readOnlyAllowed, requireApprovalForWriteTools: true))
            {
                if (!desc.Metadata.RequiresApproval && seen.Add(desc.Metadata.Name))
                {
                    result.Add(desc.Tool);
                    resultNames.Add(desc.Metadata.Name);
                }
            }
        }

        return (result, resultNames);
    }

    private static AgentBackgroundRunResult Fail(string code, string message) =>
        new(false, null, null, null, null, null, code, message);

    private sealed class BackgroundSystemAgentUserContext(string traceId) : IAgentUserContext
    {
        private static readonly HashSet<string> EmptyPermissions = new(StringComparer.Ordinal);

        public Guid UserId => Guid.Empty;
        public string UserName => "system-background-agent";
        public string DisplayName => "system-background-agent";
        public string TenantId => "default";
        public Guid? DepartmentId => null;
        public string TraceId => traceId;
        public IReadOnlySet<string> Permissions => EmptyPermissions;
        public bool HasPermission(string permissionCode) => false;
    }
}
