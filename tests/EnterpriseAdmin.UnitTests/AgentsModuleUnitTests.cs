using System.Runtime.CompilerServices;
using System.Text;
using EnterpriseAdmin.Agents.Clients;
using EnterpriseAdmin.Agents.Compaction;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Mcp;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Modules.Announcements;
using EnterpriseAdmin.Api.Modules.Jobs;
using EnterpriseAdmin.Api.Modules.Organization;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.System.Entities;
using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Agents;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using EnterpriseAdmin.Api.Modules.Agents.Services;
using EnterpriseAdmin.Api.Modules.Announcements.Agents;
using EnterpriseAdmin.Api.Modules.CacheManagement.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Agents;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Persistence;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Logging;
using EnterpriseAdmin.Api.Modules.Logging.Agents;
using EnterpriseAdmin.Api.Modules.Logging.Infrastructure.Queries;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Configuration;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Dtos;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
using EnterpriseAdmin.Api.Modules.Monitoring;
using EnterpriseAdmin.Api.Modules.Monitoring.Agents;
using EnterpriseAdmin.Api.Modules.Monitoring.Entities;
using EnterpriseAdmin.Api.Modules.Monitoring.Services;
using EnterpriseAdmin.Api.Modules.Organization.Agents;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Persistence;
using EnterpriseAdmin.Api.Modules.Permissions.Agents;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Persistence;
using EnterpriseAdmin.Api.Modules.System;
using EnterpriseAdmin.Api.Modules.System.Agents;
#if INCLUDE_EXAMPLE_MODULES
using EnterpriseAdmin.Api.Modules.Assets;
using EnterpriseAdmin.Api.Modules.Assets.Agents;
using EnterpriseAdmin.Api.Modules.Assets.Entities;
using EnterpriseAdmin.Api.Modules.Assets.Services;
using EnterpriseAdmin.Api.Modules.Expenses;
using EnterpriseAdmin.Api.Modules.Expenses.Agents;
using EnterpriseAdmin.Api.Modules.Expenses.Entities;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
#endif
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace EnterpriseAdmin.UnitTests;

public sealed class AgentsModuleUnitTests
{
    [Theory]
    [InlineData("https://my-res.openai.azure.com", "https://my-res.openai.azure.com/openai/v1/")]
    [InlineData("https://my-res.openai.azure.com/", "https://my-res.openai.azure.com/openai/v1/")]
    [InlineData("https://my-res.openai.azure.com/openai", "https://my-res.openai.azure.com/openai/v1/")]
    [InlineData("https://my-res.openai.azure.com/openai/v1", "https://my-res.openai.azure.com/openai/v1/")]
    [InlineData("https://my-res.openai.azure.com/openai/v1/", "https://my-res.openai.azure.com/openai/v1/")]
    public void AzureOpenAIEndpoint_NormalizesToV1Route(string raw, string expected)
    {
        var ok = OpenAICompatibleAgentChatClientFactory.TryNormalizeAzureOpenAIV1Endpoint(raw, out var normalized);
        Assert.True(ok);
        Assert.Equal(expected, normalized!.AbsoluteUri);
    }

    [Fact]
    public void AzureOpenAIEndpoint_RejectsNonHttpsRemoteUri()
    {
        var ok = OpenAICompatibleAgentChatClientFactory.TryNormalizeAzureOpenAIV1Endpoint("http://example.openai.azure.com", out _);
        Assert.False(ok);
    }

    [Fact]
    public void ChatClientFactory_ReportsUnconfiguredStatesAndSupportsLoopbackCompatibleGateway()
    {
        var emptyConfig = new ConfigurationBuilder().Build();

        // Disabled feature
        var disabled = new OpenAICompatibleAgentChatClientFactory(
            new StaticOptionsMonitor<AgentProviderOptions>(new AgentProviderOptions { Enabled = false }),
            emptyConfig).Resolve();
        Assert.False(disabled.IsReady);
        Assert.Equal("AGENT_FEATURE_DISABLED", disabled.UnconfiguredReason);

        // OpenAI without key
        var noKey = new OpenAICompatibleAgentChatClientFactory(
            new StaticOptionsMonitor<AgentProviderOptions>(new AgentProviderOptions { Provider = AgentProviders.OpenAI }),
            emptyConfig).Resolve();
        Assert.False(noKey.IsReady);
        Assert.Equal("AGENT_API_KEY_MISSING", noKey.UnconfiguredReason);

        // OpenAICompatible missing endpoint
        var noEndpoint = new OpenAICompatibleAgentChatClientFactory(
            new StaticOptionsMonitor<AgentProviderOptions>(new AgentProviderOptions { Provider = AgentProviders.OpenAICompatible }),
            emptyConfig).Resolve();
        Assert.False(noEndpoint.IsReady);
        Assert.Equal("AGENT_ENDPOINT_REQUIRED", noEndpoint.UnconfiguredReason);

        // Local Ollama loopback gateway does not require an API key
        var ollama = new OpenAICompatibleAgentChatClientFactory(
            new StaticOptionsMonitor<AgentProviderOptions>(new AgentProviderOptions
            {
                Provider = AgentProviders.OpenAICompatible,
                Endpoint = "http://localhost:11434/v1",
                Model = "qwen2.5:14b"
            }),
            emptyConfig).Resolve();
        Assert.True(ollama.IsReady);
        Assert.NotNull(ollama.ChatClient);
        Assert.Equal("localhost", ollama.EndpointHost);
        Assert.Equal("qwen2.5:14b", ollama.Model);

        // Remote OpenAI-compatible gateway (e.g. DeepSeek/Qwen) with API key
        var deepSeek = new OpenAICompatibleAgentChatClientFactory(
            new StaticOptionsMonitor<AgentProviderOptions>(new AgentProviderOptions
            {
                Provider = AgentProviders.OpenAICompatible,
                Endpoint = "https://api.deepseek.com/v1",
                ApiKey = "unit-test-placeholder-token",
                Model = "deepseek-chat"
            }),
            emptyConfig).Resolve();
        Assert.True(deepSeek.IsReady);
        Assert.Equal("api.deepseek.com", deepSeek.EndpointHost);
    }

    [Fact]
    public async Task StableStreamingMessageIdChatClient_AssignsSingleStableMessageIdAcrossChunks()
    {
        var inner = new ScriptedChatClient(_ =>
        [
            new ChatResponseUpdate(ChatRole.Assistant, "Hello ") { MessageId = null, ResponseId = null },
            new ChatResponseUpdate(ChatRole.Assistant, "World") { MessageId = "drifted-msg", ResponseId = "drifted-resp" }
        ]);
        var wrapped = new StableStreamingMessageIdChatClient(inner);

        var updates = new List<ChatResponseUpdate>();
        await foreach (var u in wrapped.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")]))
        {
            updates.Add(u);
        }

        Assert.Equal(2, updates.Count);
        Assert.False(string.IsNullOrWhiteSpace(updates[0].MessageId));
        Assert.Equal(updates[0].MessageId, updates[1].MessageId);
        Assert.Equal(updates[0].ResponseId, updates[1].ResponseId);
    }

    [Fact]
    public async Task EnterpriseAgentFactory_SequentialWorkflow_RunsAgentsInOrder()
    {
        var chatClient = new ScriptedChatClient(messages =>
        {
            var last = messages.Count > 0 ? messages[^1].Text ?? string.Empty : string.Empty;
            var reply = last.Contains("auditor:", StringComparison.Ordinal)
                ? "approver: recommended-action"
                : $"auditor: reviewed({last})";
            return [new ChatResponseUpdate(ChatRole.Assistant, reply)];
        });

        var a1 = new ChatClientAgent(chatClient, instructions: "Step 1", name: "auditor");
        var a2 = new ChatClientAgent(chatClient, instructions: "Step 2", name: "approver");
        var workflowAgent = EnterpriseAgentFactory.CreateSequentialWorkflowAgent("ops-review-workflow", [a1, a2]);

        var response = await workflowAgent.RunAsync("alert-high-5xx");
        Assert.Contains("approver: recommended-action", response.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpsTroubleshooter_FiltersToolsByPermissionsAndBlocksDirectUnauthorizedCalls()
    {
        await using var harness = await AgentTestHarness.CreateAsync(
            new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]));

        var minimalUserId = await harness.SeedUserAsync("ops.minimal", [AgentsModule.Chat]);
        var fullOpsUserId = await harness.SeedUserAsync(
            "ops.full",
            [AgentsModule.Chat, MonitoringModule.Read, MonitoringModule.AlertsHandle, LoggingModule.Read, SystemModule.CacheRead, SystemModule.ModulesRead]);

        // Minimal user only sees list_recent_jobs (self-only)
        var minimalCatalog = await harness.Runtime.GetCatalogAsync(minimalUserId, "trace-min", CancellationToken.None);
        var minimalTools = minimalCatalog.Agents.Single(a => a.Name == AgentsModule.OpsTroubleshooterAgentName).AvailableTools.Select(t => t.Name).ToArray();
        Assert.Equal(["list_recent_jobs"], minimalTools);

        // Direct tool invocation by minimal user must return Access denied
        var minimalAuth = await harness.AuthScope.GetCurrentUserContextAsync(minimalUserId, CancellationToken.None);
        var minimalCtx = new EnterpriseAgentUserContext(minimalAuth, "trace-min");
        var overviewDeny = await harness.MonitoringTools.GetOperationalOverviewAsync(minimalCtx, CancellationToken.None);
        var auditDeny = await harness.AuditTools.SearchAuditEventsAsync(minimalCtx, null, null, null, 24, 10, CancellationToken.None);
        var cacheDeny = await harness.SystemTools.GetCacheOverviewAsync(minimalCtx, CancellationToken.None);
        var ackDeny = await harness.MonitoringTools.AcknowledgeAlertAsync(minimalCtx, Guid.NewGuid().ToString("D"), Guid.NewGuid().ToString("D"), null, CancellationToken.None);

        Assert.StartsWith("Access denied", overviewDeny, StringComparison.Ordinal);
        Assert.StartsWith("Access denied", auditDeny, StringComparison.Ordinal);
        Assert.StartsWith("Access denied", cacheDeny, StringComparison.Ordinal);
        Assert.StartsWith("Access denied", ackDeny, StringComparison.Ordinal);

        // Full ops user sees full toolset with acknowledge_alert gated by HITL approval
        var fullCatalog = await harness.Runtime.GetCatalogAsync(fullOpsUserId, "trace-full", CancellationToken.None);
        var fullTools = fullCatalog.Agents.Single(a => a.Name == AgentsModule.OpsTroubleshooterAgentName).AvailableTools;
        Assert.Contains(fullTools, t => t.Name == "get_operational_overview" && !t.RequiresApproval);
        Assert.Contains(fullTools, t => t.Name == "search_audit_events" && !t.RequiresApproval);
        Assert.Contains(fullTools, t => t.Name == "get_cache_overview" && !t.RequiresApproval);
        Assert.Contains(fullTools, t => t.Name == "acknowledge_alert" && t.RequiresApproval);
    }

    [Fact]
    public async Task AgentRuntime_StreamsToolCallPersistsSessionIsolatesOwnerAndAuditsSafely()
    {
        var turn = 0;
        var chatClient = new ScriptedChatClient(messages =>
        {
            turn++;
            if (turn == 1)
            {
                return
                [
                    new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent("call-overview-1", "get_operational_overview", new Dictionary<string, object?>())])
                ];
            }

            return
            [
                new ChatResponseUpdate(ChatRole.Assistant, "当前服务存活，数据库探针尚未采集（NotCollected），无活动告警。"),
                new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 120, OutputTokenCount = 35 })])
            ];
        });

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var ownerId = await harness.SeedUserAsync("ops.owner", [AgentsModule.Chat, MonitoringModule.Read]);
        var otherId = await harness.SeedUserAsync("ops.other", [AgentsModule.Chat, MonitoringModule.Read]);

        var created = await harness.Runtime.CreateSessionAsync(ownerId, new CreateAgentSessionRequest(), "trace-create", CancellationToken.None);
        var prepared = await harness.Runtime.PrepareMessageRunAsync(
            ownerId,
            created.Id,
            new SendAgentMessageRequest("请检查当前运行概况", created.RowVersion),
            CancellationToken.None);

        var events = new List<AgentStreamEvent>();
        await foreach (var evt in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared, "trace-run-1", CancellationToken.None))
        {
            events.Add(evt);
        }

        Assert.Contains(events, e => e.EventType == "run_started");
        Assert.Contains(events, e => e.EventType == "tool_started");
        Assert.Contains(events, e => e.EventType == "tool_completed");
        Assert.Contains(events, e => e.EventType == "text_delta");
        Assert.Equal("run_completed", events[^1].EventType);

        // Persisted session state & messages
        var detail = await harness.Runtime.GetSessionDetailAsync(ownerId, created.Id, CancellationToken.None);
        Assert.Equal(2, detail.Messages.Count);
        Assert.Equal("user", detail.Messages[0].Role);
        Assert.Equal("assistant", detail.Messages[1].Role);
        Assert.Contains("NotCollected", detail.Messages[1].Content, StringComparison.Ordinal);
        Assert.Single(detail.Messages[1].ToolCalls);
        Assert.Equal("get_operational_overview", detail.Messages[1].ToolCalls[0].Name);
        Assert.Equal("completed", detail.Messages[1].ToolCalls[0].Status);
        Assert.Equal(120, detail.Messages[1].InputTokens);
        Assert.Equal(35, detail.Messages[1].OutputTokens);

        var dbSession = await harness.Db.AgentSessions.AsNoTracking().SingleAsync(s => s.Id == created.Id);
        Assert.False(string.IsNullOrWhiteSpace(dbSession.SessionStateJson));

        // Cross-user isolation must return 404 AGENT_SESSION_NOT_FOUND
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Runtime.GetSessionDetailAsync(otherId, created.Id, CancellationToken.None));
        Assert.Equal(404, ex.StatusCode);
        Assert.Equal("AGENT_SESSION_NOT_FOUND", ex.Code);
    }

    [Fact]
    public async Task AgentRuntime_HitlApproval_SuspendsBeforeWriteAndExecutesAfterUserApproves()
    {
        var alertId = Guid.CreateVersion7();
        var ruleId = Guid.CreateVersion7();
        var rowVersion = Guid.NewGuid();

        var step = 0;
        var chatClient = new ScriptedChatClient(_ =>
        {
            step++;
            if (step == 1)
            {
                return
                [
                    new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent(
                        "call-ack-1",
                        "acknowledge_alert",
                        new Dictionary<string, object?>
                        {
                            ["alertId"] = alertId.ToString("D"),
                            ["rowVersion"] = rowVersion.ToString("D"),
                            ["note"] = "正在跟进处理"
                        })])
                ];
            }

            return
            [
                new ChatResponseUpdate(ChatRole.Assistant, "已完成告警确认，当前告警状态已更新为 Acknowledged。")
            ];
        });

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var nowUtc = harness.Clock.GetUtcNow().UtcDateTime;
        harness.Db.AlertRules.Add(new AlertRule
        {
            Id = ruleId,
            RuleKey = "api_5xx_rate",
            Name = "API 5xx 错误率过高",
            Scope = "api",
            MetricKey = "api.5xx_rate",
            ComparisonOperator = ">=",
            Unit = "%",
            Threshold = 5m,
            ConsecutiveBreachesRequired = 2,
            ObservationWindowSeconds = 300,
            MinSampleCount = 20,
            Severity = "Critical",
            IsEnabled = true,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            RowVersion = Guid.NewGuid()
        });
        harness.Db.AlertIncidents.Add(new AlertIncident
        {
            Id = alertId,
            RuleId = ruleId,
            RuleKey = "api_5xx_rate",
            RuleName = "API 5xx 错误率过高",
            Scope = "api",
            MetricKey = "api.5xx_rate",
            Unit = "%",
            Severity = "Critical",
            Status = AlertIncidentStatus.Active,
            DataSource = "in-process:api-window",
            TriggeredAtUtc = nowUtc,
            TriggerReason = "5xx error rate reached 8%",
            TriggerValue = 8m,
            ThresholdSnapshot = 5m,
            ComparisonOperatorSnapshot = ">=",
            LastObservedAtUtc = nowUtc,
            LastObservedValue = 8m,
            SampleCount = 50,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            RowVersion = rowVersion
        });
        await harness.Db.SaveChangesAsync();

        var opsUserId = await harness.SeedUserAsync(
            "ops.handler",
            [AgentsModule.Chat, MonitoringModule.Read, MonitoringModule.AlertsHandle]);

        var session = await harness.Runtime.CreateSessionAsync(opsUserId, new CreateAgentSessionRequest(), "trace-hitl-0", CancellationToken.None);

        // Turn 1: agent attempts acknowledge_alert -> suspended with approval_required, alert stays Active
        var turn1 = await harness.Runtime.PrepareMessageRunAsync(
            opsUserId,
            session.Id,
            new SendAgentMessageRequest($"请帮我确认告警 {alertId}", session.RowVersion),
            CancellationToken.None);

        var turn1Events = new List<AgentStreamEvent>();
        await foreach (var evt in harness.Runtime.ExecutePreparedRunStreamingAsync(turn1, "trace-hitl-1", CancellationToken.None))
        {
            turn1Events.Add(evt);
        }

        Assert.Contains(turn1Events, e => e.EventType == "approval_required");

        var afterTurn1Detail = await harness.Runtime.GetSessionDetailAsync(opsUserId, session.Id, CancellationToken.None);
        Assert.Single(afterTurn1Detail.PendingApprovals);
        var pendingApproval = afterTurn1Detail.PendingApprovals[0];
        Assert.Equal("acknowledge_alert", pendingApproval.ToolName);

        var incidentAfterTurn1 = await harness.Db.AlertIncidents.AsNoTracking().SingleAsync(i => i.Id == alertId);
        Assert.Equal(AlertIncidentStatus.Active, incidentAfterTurn1.Status);

        // Turn 2: user approves -> tool executes, alert transitions to Acknowledged, pending approvals cleared
        var turn2 = await harness.Runtime.PrepareApprovalRunAsync(
            opsUserId,
            session.Id,
            new SubmitAgentApprovalRequest(pendingApproval.RequestId, Approved: true, Reason: null, RowVersion: afterTurn1Detail.RowVersion),
            CancellationToken.None);

        var turn2Events = new List<AgentStreamEvent>();
        await foreach (var evt in harness.Runtime.ExecutePreparedRunStreamingAsync(turn2, "trace-hitl-2", CancellationToken.None))
        {
            turn2Events.Add(evt);
        }

        Assert.Contains(turn2Events, e => e.EventType == "text_delta");
        Assert.Equal("run_completed", turn2Events[^1].EventType);

        var afterTurn2Detail = await harness.Runtime.GetSessionDetailAsync(opsUserId, session.Id, CancellationToken.None);
        Assert.Empty(afterTurn2Detail.PendingApprovals);

        var incidentAfterTurn2 = await harness.Db.AlertIncidents.AsNoTracking().SingleAsync(i => i.Id == alertId);
        Assert.Equal(AlertIncidentStatus.Acknowledged, incidentAfterTurn2.Status);
        Assert.Equal("正在跟进处理", incidentAfterTurn2.AcknowledgeNote);
    }

    [Fact]
    public async Task AgentProviders_CrudEncryptionMaskingAndUniqueDefaultSwitch()
    {
        await using var harness = await AgentTestHarness.CreateAsync(
            new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "OK")]));

        var adminId = await harness.SeedUserAsync("ops.admin", [AgentsModule.Chat, AgentsModule.Manage]);
        var chatOnlyId = await harness.SeedUserAsync("ops.chat", [AgentsModule.Chat]);

        // Chat-only user cannot list or create providers
        var forbiddenEx = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Providers.ListAsync(chatOnlyId, CancellationToken.None));
        Assert.Equal(403, forbiddenEx.StatusCode);

        const string rawDeepSeekSecret = "unit-placeholder-deepseek-9988";
        var deepSeek = await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "DeepSeek Prod",
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "https://api.deepseek.com/v1",
                ApiKey: rawDeepSeekSecret,
                OrganizationId: null,
                Models: ["deepseek-chat", "deepseek-reasoner", "deepseek-chat"],
                DefaultModel: "deepseek-chat",
                RequestTimeoutSeconds: 90,
                Temperature: 0.1,
                MaxOutputTokens: 4096,
                IsEnabled: true,
                IsDefault: true,
                SortOrder: 10),
            "trace-prov-1",
            CancellationToken.None);

        Assert.True(deepSeek.HasApiKey);
        Assert.Equal("****9988", deepSeek.ApiKeyMask);
        Assert.Equal(["deepseek-chat", "deepseek-reasoner"], deepSeek.Models);
        Assert.Equal("api.deepseek.com", deepSeek.EndpointHost);
        Assert.True(deepSeek.IsDefault);

        // Database stores encrypted ciphertext, never plaintext
        var rawEntity = await harness.Db.AgentProviders.AsNoTracking().SingleAsync(p => p.Id == deepSeek.Id);
        Assert.NotNull(rawEntity.EncryptedApiKey);
        Assert.DoesNotContain(rawDeepSeekSecret, rawEntity.EncryptedApiKey, StringComparison.Ordinal);

        // Create second provider (Azure OpenAI) as new default -> atomically clears DeepSeek default
        var azure = await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "Azure East",
                ProviderType: AgentProviders.AzureOpenAI,
                Endpoint: "https://my-ops.openai.azure.com",
                ApiKey: "unit-placeholder-azure-4455",
                OrganizationId: null,
                Models: ["gpt-4.1-mini", "gpt-4.1"],
                DefaultModel: "gpt-4.1-mini",
                IsEnabled: true,
                IsDefault: true,
                SortOrder: 20),
            "trace-prov-2",
            CancellationToken.None);

        Assert.Equal("https://my-ops.openai.azure.com/openai/v1/", azure.Endpoint);
        Assert.True(azure.IsDefault);

        var list = await harness.Providers.ListAsync(adminId, CancellationToken.None);
        Assert.Equal(2, list.Count);
        Assert.Single(list, p => p.IsDefault);
        Assert.False(list.Single(p => p.Id == deepSeek.Id).IsDefault);

        // Update DeepSeek without passing ApiKey -> preserves existing encrypted secret
        var deepSeekLatest = list.Single(p => p.Id == deepSeek.Id);
        var updatedDeepSeek = await harness.Providers.UpdateAsync(
            adminId,
            deepSeek.Id,
            new UpdateAgentProviderRequest(
                Name: "DeepSeek Prod",
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "https://api.deepseek.com/v1",
                ApiKey: null,
                ClearApiKey: false,
                OrganizationId: null,
                Models: ["deepseek-chat", "deepseek-reasoner"],
                DefaultModel: "deepseek-reasoner",
                RequestTimeoutSeconds: 120,
                Temperature: 0.2,
                MaxOutputTokens: 2048,
                ContextWindowTokens: null,
                IsEnabled: true,
                IsDefault: false,
                SortOrder: 10,
                RowVersion: deepSeekLatest.RowVersion),
            "trace-prov-3",
            CancellationToken.None);

        Assert.True(updatedDeepSeek.HasApiKey);
        Assert.Equal("****9988", updatedDeepSeek.ApiKeyMask);
        Assert.Equal("deepseek-reasoner", updatedDeepSeek.DefaultModel);

        // Loopback Ollama allows null API key and ClearApiKey
        var ollama = await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "Local Ollama",
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "http://localhost:11434/v1",
                ApiKey: null,
                OrganizationId: null,
                Models: ["qwen2.5:14b"],
                DefaultModel: "qwen2.5:14b",
                IsEnabled: true,
                IsDefault: false,
                SortOrder: 30),
            "trace-prov-4",
            CancellationToken.None);

        Assert.False(ollama.HasApiKey);
        Assert.Null(ollama.ApiKeyMask);
    }

    [Fact]
    public async Task AgentRuntime_PinsProviderAndModelPerSession_IndependentOfDefaultSwitch()
    {
        await using var harness = await AgentTestHarness.CreateAsync(
            new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "排查正常")]));

        var adminId = await harness.SeedUserAsync("ops.multi", [AgentsModule.Chat, AgentsModule.Manage]);

        var deepSeek = await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "DeepSeek",
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "https://api.deepseek.com/v1",
                ApiKey: "unit-placeholder-ds-1111",
                OrganizationId: null,
                Models: ["deepseek-chat", "deepseek-reasoner"],
                DefaultModel: "deepseek-chat",
                RequestTimeoutSeconds: 75,
                Temperature: 0.15,
                MaxOutputTokens: 3000,
                IsEnabled: true,
                IsDefault: true,
                SortOrder: 1),
            "trace-pin-1",
            CancellationToken.None);

        var qwen = await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "Qwen",
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "https://dashscope.aliyuncs.com/compatible-mode/v1",
                ApiKey: "unit-placeholder-qw-2222",
                OrganizationId: null,
                Models: ["qwen-plus", "qwen-max"],
                DefaultModel: "qwen-plus",
                RequestTimeoutSeconds: 95,
                Temperature: 0.35,
                MaxOutputTokens: 4096,
                IsEnabled: true,
                IsDefault: false,
                SortOrder: 2),
            "trace-pin-2",
            CancellationToken.None);

        // Catalog reflects DB providers and default provider
        var catalog = await harness.Runtime.GetCatalogAsync(adminId, "trace-cat", CancellationToken.None);
        Assert.Equal("db", catalog.ProviderSource);
        Assert.True(catalog.IsConfigured);
        Assert.Equal(deepSeek.Id, catalog.DefaultProviderId);
        Assert.Equal(2, catalog.Providers.Count);

        // Reject model not in provider's allowlist
        var invalidModelEx = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Runtime.CreateSessionAsync(
                adminId,
                new CreateAgentSessionRequest(ProviderId: deepSeek.Id, Model: "qwen-max"),
                "trace-bad-model",
                CancellationToken.None));
        Assert.Equal("AGENT_MODEL_NOT_ALLOWED", invalidModelEx.Code);

        // Pin Session A -> DeepSeek / deepseek-reasoner, Session B -> Qwen / qwen-max
        var sessionA = await harness.Runtime.CreateSessionAsync(
            adminId,
            new CreateAgentSessionRequest(ProviderId: deepSeek.Id, Model: "deepseek-reasoner"),
            "trace-sess-a",
            CancellationToken.None);
        var sessionB = await harness.Runtime.CreateSessionAsync(
            adminId,
            new CreateAgentSessionRequest(ProviderId: qwen.Id, Model: "qwen-max"),
            "trace-sess-b",
            CancellationToken.None);

        Assert.Equal(deepSeek.Id, sessionA.ProviderId);
        Assert.Equal("DeepSeek", sessionA.ProviderNameSnapshot);
        Assert.Equal("deepseek-reasoner", sessionA.ModelSnapshot);
        Assert.Equal(qwen.Id, sessionB.ProviderId);
        Assert.Equal("qwen-max", sessionB.ModelSnapshot);

        // Switch global default to Qwen
        await harness.Providers.SetDefaultAsync(
            adminId,
            qwen.Id,
            new SetDefaultAgentProviderRequest(qwen.RowVersion),
            "trace-set-default",
            CancellationToken.None);

        // Run Session A -> MUST still resolve DeepSeek / deepseek-reasoner with DeepSeek's key & temperature
        var runA = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            sessionA.Id,
            new SendAgentMessageRequest("检查 A", sessionA.RowVersion),
            CancellationToken.None);
        Assert.Equal("deepseek-reasoner", runA.ClientResolution.Model);
        Assert.Equal(0.15, runA.Temperature);
        Assert.Equal(3000, runA.MaxOutputTokens);
        Assert.Equal("https://api.deepseek.com/v1", harness.ChatFactory.ResolvedDescriptors[^1].Endpoint);
        Assert.Equal("unit-placeholder-ds-1111", harness.ChatFactory.ResolvedDescriptors[^1].ApiKey);
        Assert.Equal(75, harness.ChatFactory.ResolvedDescriptors[^1].RequestTimeoutSeconds);

        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(runA, "trace-run-a", CancellationToken.None))
        {
        }

        // Run Session B -> MUST resolve Qwen / qwen-max with Qwen's key & temperature
        var runB = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            sessionB.Id,
            new SendAgentMessageRequest("检查 B", sessionB.RowVersion),
            CancellationToken.None);
        Assert.Equal("qwen-max", runB.ClientResolution.Model);
        Assert.Equal(0.35, runB.Temperature);
        Assert.Equal(4096, runB.MaxOutputTokens);
        Assert.Equal("https://dashscope.aliyuncs.com/compatible-mode/v1", harness.ChatFactory.ResolvedDescriptors[^1].Endpoint);
        Assert.Equal("unit-placeholder-qw-2222", harness.ChatFactory.ResolvedDescriptors[^1].ApiKey);
    }

    [Fact]
    public async Task AgentRuntime_PinnedSessionFailsFastWhenProviderDisabledOrDeleted_HistoryRemainsReadable()
    {
        await using var harness = await AgentTestHarness.CreateAsync(
            new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "历史回复内容")]));

        var adminId = await harness.SeedUserAsync("ops.lifecycle", [AgentsModule.Chat, AgentsModule.Manage]);

        var p1 = await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "Primary Provider",
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "https://api.deepseek.com/v1",
                ApiKey: "unit-placeholder-p1-1111",
                OrganizationId: null,
                Models: ["deepseek-chat"],
                DefaultModel: "deepseek-chat",
                IsEnabled: true,
                IsDefault: true,
                SortOrder: 1),
            "trace-lc-1",
            CancellationToken.None);

        var p2 = await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "Backup Provider",
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "https://dashscope.aliyuncs.com/compatible-mode/v1",
                ApiKey: "unit-placeholder-p2-2222",
                OrganizationId: null,
                Models: ["qwen-plus"],
                DefaultModel: "qwen-plus",
                IsEnabled: true,
                IsDefault: false,
                SortOrder: 2),
            "trace-lc-2",
            CancellationToken.None);

        var session = await harness.Runtime.CreateSessionAsync(
            adminId,
            new CreateAgentSessionRequest(ProviderId: p1.Id, Model: "deepseek-chat"),
            "trace-lc-3",
            CancellationToken.None);

        var turn1 = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            session.Id,
            new SendAgentMessageRequest("首轮排查", session.RowVersion),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(turn1, "trace-lc-4", CancellationToken.None))
        {
        }

        // Disable Primary Provider (keep Backup enabled) -> session MUST fail fast, NOT fall back to Backup
        await harness.Providers.UpdateAsync(
            adminId,
            p1.Id,
            new UpdateAgentProviderRequest(
                Name: p1.Name,
                ProviderType: p1.ProviderType,
                Endpoint: p1.Endpoint,
                ApiKey: null,
                ClearApiKey: false,
                OrganizationId: null,
                Models: p1.Models,
                DefaultModel: p1.DefaultModel,
                RequestTimeoutSeconds: null,
                Temperature: null,
                MaxOutputTokens: null,
                ContextWindowTokens: null,
                IsEnabled: false,
                IsDefault: false,
                SortOrder: 1,
                RowVersion: p1.RowVersion),
            "trace-lc-5",
            CancellationToken.None);

        var disabledDetail = await harness.Runtime.GetSessionDetailAsync(adminId, session.Id, CancellationToken.None);
        Assert.False(disabledDetail.IsProviderAvailable);
        Assert.Equal("AGENT_SESSION_PROVIDER_DISABLED", disabledDetail.ProviderUnavailableCode);
        Assert.Equal(2, disabledDetail.Messages.Count);

        var disabledEx = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Runtime.PrepareMessageRunAsync(
                adminId,
                session.Id,
                new SendAgentMessageRequest("继续排查", disabledDetail.RowVersion),
                CancellationToken.None));
        Assert.Equal(409, disabledEx.StatusCode);
        Assert.Equal("AGENT_SESSION_PROVIDER_DISABLED", disabledEx.Code);

        // Delete Primary Provider -> snapshots and history preserved, sending fails with DELETED
        await harness.Providers.DeleteAsync(adminId, p1.Id, "trace-lc-6", CancellationToken.None);

        var deletedDetail = await harness.Runtime.GetSessionDetailAsync(adminId, session.Id, CancellationToken.None);
        Assert.Null(deletedDetail.ProviderId);
        Assert.Equal("Primary Provider", deletedDetail.ProviderNameSnapshot);
        Assert.Equal("deepseek-chat", deletedDetail.ModelSnapshot);
        Assert.False(deletedDetail.IsProviderAvailable);
        Assert.Equal("AGENT_SESSION_PROVIDER_DELETED", deletedDetail.ProviderUnavailableCode);
        Assert.Equal(2, deletedDetail.Messages.Count);

        var deletedEx = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Runtime.PrepareMessageRunAsync(
                adminId,
                session.Id,
                new SendAgentMessageRequest("继续排查", deletedDetail.RowVersion),
                CancellationToken.None));
        Assert.Equal(409, deletedEx.StatusCode);
        Assert.Equal("AGENT_SESSION_PROVIDER_DELETED", deletedEx.Code);

        // Disable Backup Provider too -> DB is authoritative, catalog reports AGENT_NO_ENABLED_PROVIDER (no env fallback)
        await harness.Providers.UpdateAsync(
            adminId,
            p2.Id,
            new UpdateAgentProviderRequest(
                Name: p2.Name,
                ProviderType: p2.ProviderType,
                Endpoint: p2.Endpoint,
                ApiKey: null,
                ClearApiKey: false,
                OrganizationId: null,
                Models: p2.Models,
                DefaultModel: p2.DefaultModel,
                RequestTimeoutSeconds: null,
                Temperature: null,
                MaxOutputTokens: null,
                ContextWindowTokens: null,
                IsEnabled: false,
                IsDefault: false,
                SortOrder: 2,
                RowVersion: p2.RowVersion),
            "trace-lc-7",
            CancellationToken.None);

        var emptyEnabledCatalog = await harness.Runtime.GetCatalogAsync(adminId, "trace-lc-8", CancellationToken.None);
        Assert.Equal("db", emptyEnabledCatalog.ProviderSource);
        Assert.False(emptyEnabledCatalog.IsConfigured);
        Assert.Equal("AGENT_NO_ENABLED_PROVIDER", emptyEnabledCatalog.UnconfiguredReason);
    }

    [Fact]
    public async Task AgentProviders_ConnectivityTest_SucceedsAndAudits()
    {
        await using var harness = await AgentTestHarness.CreateAsync(
            new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "OK")]));

        var adminId = await harness.SeedUserAsync("ops.tester", [AgentsModule.Manage]);
        var provider = await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "Test Gateway",
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "https://api.deepseek.com/v1",
                ApiKey: "unit-placeholder-test-7777",
                OrganizationId: null,
                Models: ["deepseek-chat"],
                DefaultModel: "deepseek-chat",
                IsEnabled: true,
                IsDefault: true,
                SortOrder: 1),
            "trace-test-1",
            CancellationToken.None);

        var result = await harness.Providers.TestConnectivityAsync(
            adminId,
            provider.Id,
            new TestAgentProviderRequest("deepseek-chat"),
            "trace-test-2",
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("deepseek-chat", result.Model);
        Assert.Null(result.ErrorCode);
    }

    [Fact]
    public void McpEndpointSecurityValidator_EnforcesHttpsSsrfAndHeaderGuards()
    {
        Assert.False(McpEndpointSecurityValidator.TryValidateEndpointFormat("http://mcp.example.com/sse", false, out _, out var err1));
        Assert.Equal("AGENT_MCP_HTTPS_REQUIRED", err1);

        Assert.False(McpEndpointSecurityValidator.TryValidateEndpointFormat("https://169.254.169.254/latest/meta-data", true, out _, out var err2));
        Assert.Equal("AGENT_MCP_ENDPOINT_BLOCKED", err2);

        Assert.False(McpEndpointSecurityValidator.TryValidateEndpointFormat("https://10.0.0.5/mcp", false, out _, out var err3));
        Assert.Equal("AGENT_MCP_ENDPOINT_BLOCKED", err3);

        Assert.True(McpEndpointSecurityValidator.TryValidateEndpointFormat("https://10.0.0.5/mcp", true, out _, out _));
        Assert.True(McpEndpointSecurityValidator.TryValidateEndpointFormat("http://localhost:8080/mcp", false, out _, out _));
        Assert.True(McpEndpointSecurityValidator.TryValidateEndpointFormat("https://mcp.example.com/v1", false, out _, out _));

        Assert.False(McpEndpointSecurityValidator.IsValidAuthHeaderName("Cookie"));
        Assert.False(McpEndpointSecurityValidator.IsValidAuthHeaderName("Host"));
        Assert.True(McpEndpointSecurityValidator.IsValidAuthHeaderName("X-MCP-Token"));
    }

    [Fact]
    public async Task AgentMcpServers_CrudEncryptionSyncAllowlistAndHitlWrapping()
    {
        var fakeMcp = new FakeMcpClientConnector(
        [
            AIFunctionFactory.Create(() => "ok", name: "query_metrics", description: "Read Prometheus metrics"),
            AIFunctionFactory.Create(() => "restarted", name: "restart_pod", description: "Restart Kubernetes pod"),
            AIFunctionFactory.Create(() => "ignored", name: "drop_cluster", description: "Dangerous op")
        ]);

        await using var harness = await AgentTestHarness.CreateAsync(
            new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]),
            mcpConnector: fakeMcp);

        var adminId = await harness.SeedUserAsync("ops.mcp.admin", [AgentsModule.Chat, AgentsModule.Manage, MonitoringModule.Read]);
        var basicUserId = await harness.SeedUserAsync("ops.mcp.basic", [AgentsModule.Chat]);

        const string rawSecret = "mcp-secret-placeholder-6655";
        var created = await harness.McpServers.CreateAsync(
            adminId,
            new CreateAgentMcpServerRequest(
                Name: "Prometheus MCP",
                Slug: "prom",
                Description: "Read metrics and guarded pod ops",
                TransportType: McpTransportTypes.StreamableHttp,
                Endpoint: "https://prom-mcp.example.com/mcp",
                AuthType: McpAuthTypes.Bearer,
                AuthHeaderName: null,
                AuthSecret: rawSecret,
                AllowedTools: ["query_metrics", "restart_pod"],
                ReadOnlyTools: ["query_metrics"],
                RequireApprovalForAllTools: true,
                RequiredPermission: MonitoringModule.Read,
                TimeoutSeconds: 30,
                IsEnabled: true,
                SortOrder: 1),
            "trace-mcp-1",
            CancellationToken.None);

        Assert.True(created.HasAuthSecret);
        Assert.Equal("****6655", created.AuthSecretMask);
        var rawEntity = await harness.Db.AgentMcpServers.AsNoTracking().SingleAsync(x => x.Id == created.Id);
        Assert.DoesNotContain(rawSecret, rawEntity.EncryptedAuthSecret!, StringComparison.Ordinal);

        // Test & sync tools
        var testRes = await harness.McpServers.TestAndSyncAsync(adminId, created.Id, "trace-mcp-2", CancellationToken.None);
        Assert.True(testRes.Succeeded);
        Assert.Equal(3, testRes.ToolCount);

        // Basic user lacks MonitoringModule.Read -> sees 0 MCP tools
        var basicAuth = await harness.AuthScope.GetCurrentUserContextAsync(basicUserId, CancellationToken.None);
        var basicCtx = new EnterpriseAgentUserContext(basicAuth, "trace-mcp-3");
        await using var basicLoaded = await harness.McpServers.LoadRuntimeToolsAsync(basicCtx, globalRequireApproval: true, CancellationToken.None);
        Assert.Empty(basicLoaded.Tools);

        // Admin user has MonitoringModule.Read -> sees only allowlisted 2 tools: query_metrics (read-only) & restart_pod (HITL)
        var adminAuth = await harness.AuthScope.GetCurrentUserContextAsync(adminId, CancellationToken.None);
        var adminCtx = new EnterpriseAgentUserContext(adminAuth, "trace-mcp-4");
        await using var adminLoaded = await harness.McpServers.LoadRuntimeToolsAsync(adminCtx, globalRequireApproval: true, CancellationToken.None);
        Assert.Equal(2, adminLoaded.Tools.Count);
        Assert.Contains(adminLoaded.Tools, t => t.Metadata.Name == "mcp_prom__query_metrics" && !t.Metadata.RequiresApproval);
        Assert.Contains(adminLoaded.Tools, t => t.Metadata.Name == "mcp_prom__restart_pod" && t.Metadata.RequiresApproval);
        Assert.DoesNotContain(adminLoaded.Tools, t => t.Metadata.Name == "mcp_prom__drop_cluster");
    }

    [Fact]
    public async Task AgentRuntime_TodoProviderAndUsageAnalytics_PersistTodosAndScopeUsage()
    {
        var turn = 0;
        var chatClient = new ScriptedChatClient(_ =>
        {
            turn++;
            if (turn == 1)
            {
                return
                [
                    new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent(
                        "call-todo-1",
                        "todos_add",
                        new Dictionary<string, object?>
                        {
                            ["todos"] = new[]
                            {
                                new Dictionary<string, object?> { ["title"] = "核对运行概况与活跃告警" },
                                new Dictionary<string, object?> { ["title"] = "检查失败后台任务" }
                            }
                        })])
                ];
            }

            return
            [
                new ChatResponseUpdate(ChatRole.Assistant, "已建立排查计划清单。"),
                new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 210, OutputTokenCount = 65 })])
            ];
        });

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var opsUserId = await harness.SeedUserAsync("ops.todo", [AgentsModule.Chat, MonitoringModule.Read]);
        var managerId = await harness.SeedUserAsync("ops.mgr", [AgentsModule.Chat, AgentsModule.Manage]);

        var session = await harness.Runtime.CreateSessionAsync(opsUserId, new CreateAgentSessionRequest(), "trace-todo-0", CancellationToken.None);
        var prepared = await harness.Runtime.PrepareMessageRunAsync(
            opsUserId,
            session.Id,
            new SendAgentMessageRequest("请帮我制定排查步骤", session.RowVersion),
            CancellationToken.None);

        var events = new List<AgentStreamEvent>();
        await foreach (var evt in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared, "trace-todo-1", CancellationToken.None))
        {
            events.Add(evt);
        }

        Assert.Contains(events, e => e.EventType == "todos_updated");

        var detail = await harness.Runtime.GetSessionDetailAsync(opsUserId, session.Id, CancellationToken.None);
        Assert.Equal(2, detail.Todos.Count);
        Assert.Contains(detail.Todos, t => t.Title == "核对运行概况与活跃告警");

        // Usage analytics: mine vs all permission guard
        var mineUsage = await harness.Usage.GetUsageSummaryAsync(opsUserId, 7, "mine", CancellationToken.None);
        Assert.Equal(1, mineUsage.TotalSessions);
        Assert.Equal(1, mineUsage.TotalChatRuns);
        Assert.Equal(210, mineUsage.TotalInputTokens);
        Assert.Equal(65, mineUsage.TotalOutputTokens);

        var deniedAll = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Usage.GetUsageSummaryAsync(opsUserId, 7, "all", CancellationToken.None));
        Assert.Equal(403, deniedAll.StatusCode);

        var allUsage = await harness.Usage.GetUsageSummaryAsync(managerId, 7, "all", CancellationToken.None);
        Assert.Equal(210, allUsage.TotalInputTokens);
        Assert.Single(allUsage.ByProviderModel);
    }

    [Fact]
    public async Task AgentAlertDiagnosis_ExecutesReadOnlyStructuredReportAndNotifiesMonitoringUsers()
    {
        const string structuredReportJson = """
            {
              "summary": "API 5xx 错误率升高至 8.2%，主要由下游连接超时导致。",
              "probableRootCause": "数据库连接池短时耗尽并伴随重试任务堆积。",
              "confidence": "High",
              "impactAssessment": "部分写接口在最近 5 分钟内返回 500。",
              "evidenceItems": ["5xx 错误率 8.2% >= 5%", "最近 24 小时存在 2 个失败任务"],
              "recommendedActions": ["核查 PostgreSQL 慢查询与活跃连接数", "确认并重放失败任务"],
              "relatedTraceIds": ["trace-alert-99"]
            }
            """;

        var chatClient = new ScriptedChatClient(_ =>
            [
                new ChatResponseUpdate(ChatRole.Assistant, structuredReportJson),
                new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 340, OutputTokenCount = 150 })])
            ]);

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var alertId = Guid.CreateVersion7();
        var ruleId = Guid.CreateVersion7();
        var nowUtc = harness.Clock.GetUtcNow().UtcDateTime;

        harness.Db.AlertRules.Add(new AlertRule
        {
            Id = ruleId,
            RuleKey = "api_5xx_rate",
            Name = "API 5xx 错误率过高",
            Scope = "api",
            MetricKey = "api.5xx_rate",
            ComparisonOperator = ">=",
            Unit = "%",
            Threshold = 5m,
            ConsecutiveBreachesRequired = 2,
            ObservationWindowSeconds = 300,
            MinSampleCount = 20,
            Severity = "Critical",
            IsEnabled = true,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            RowVersion = Guid.NewGuid()
        });
        harness.Db.AlertIncidents.Add(new AlertIncident
        {
            Id = alertId,
            RuleId = ruleId,
            RuleKey = "api_5xx_rate",
            RuleName = "API 5xx 错误率过高",
            Scope = "api",
            MetricKey = "api.5xx_rate",
            Unit = "%",
            Severity = "Critical",
            Status = AlertIncidentStatus.Active,
            DataSource = "in-process:api-window",
            TriggeredAtUtc = nowUtc,
            TriggerReason = "5xx error rate reached 8.2%",
            TriggerValue = 8.2m,
            ThresholdSnapshot = 5m,
            ComparisonOperatorSnapshot = ">=",
            LastObservedAtUtc = nowUtc,
            LastObservedValue = 8.2m,
            SampleCount = 60,
            CorrelationTraceId = "trace-alert-99",
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            RowVersion = Guid.NewGuid()
        });
        await harness.Db.SaveChangesAsync();

        var opsReaderId = await harness.SeedUserAsync("ops.reader", [MonitoringModule.Read, AgentsModule.Chat]);
        var ordinaryUserId = await harness.SeedUserAsync("ordinary.user", [AgentsModule.Chat]);

        // Automatic trigger from CAP event + deduplication
        var diagId = await harness.Diagnoses.EnqueueAutomaticAsync(alertId, "trace-alert-99", CancellationToken.None);
        Assert.NotNull(diagId);
        var dupDiagId = await harness.Diagnoses.EnqueueAutomaticAsync(alertId, "trace-alert-99", CancellationToken.None);
        Assert.Null(dupDiagId);

        // Execute background read-only structured diagnosis
        var result = await harness.Diagnoses.ExecuteDiagnosisAsync(diagId!.Value, CancellationToken.None);
        Assert.NotNull(result);
        Assert.Equal(AgentAlertDiagnosisStatus.Succeeded, result!.Status);
        Assert.Equal("High", result.Confidence);
        Assert.Contains("8.2%", result.Summary, StringComparison.Ordinal);
        Assert.Equal(2, result.EvidenceItems.Count);
        Assert.Equal(2, result.RecommendedActions.Count);
        Assert.Equal(340, result.InputTokens);
        Assert.Equal(150, result.OutputTokens);

        // Only monitoring.read user receives inbox notification, not ordinary user
        var notifications = await harness.Db.Notifications.AsNoTracking().ToListAsync();
        Assert.Single(notifications);
        Assert.Equal(opsReaderId, notifications[0].RecipientId);
        Assert.DoesNotContain(notifications, n => n.RecipientId == ordinaryUserId);
        Assert.Contains("agent.alert_diagnosis.completed", notifications[0].MessageJson ?? string.Empty, StringComparison.Ordinal);

        // Reader can query diagnosis history via API service
        var history = await harness.Diagnoses.ListForAlertAsync(opsReaderId, alertId, CancellationToken.None);
        Assert.Single(history);
        Assert.Equal(diagId.Value, history[0].Id);
    }

    [Fact]
    public async Task SensitiveDataRedactingChatClient_MasksSecretsAcrossStreamingChunks()
    {
        var hitTypes = new List<string>();
        var inner = new ScriptedChatClient(_ =>
            [
                new ChatResponseUpdate(ChatRole.Assistant, "Authorization: Bearer abcDEF"),
                new ChatResponseUpdate(ChatRole.Assistant, "12345678901234567890 "),
                new ChatResponseUpdate(ChatRole.Assistant, "Key=sk-1234567890abcdef1234 "),
                new ChatResponseUpdate(ChatRole.Assistant, "Pwd=SuperSecretPass; "),
                new ChatResponseUpdate(ChatRole.Assistant, "Phone 13812345678 done.")
            ]);

        using var redacting = new SensitiveDataRedactingChatClient(inner, (type, _) => hitTypes.Add(type));
        var output = new System.Text.StringBuilder();
        await foreach (var update in redacting.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "test")]))
        {
            output.Append(update.Text);
        }

        var final = output.ToString();
        Assert.DoesNotContain("abcDEF12345678901234567890", final, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-1234567890abcdef1234", final, StringComparison.Ordinal);
        Assert.DoesNotContain("SuperSecretPass", final, StringComparison.Ordinal);
        Assert.DoesNotContain("13812345678", final, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:BEARER_TOKEN]", final, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:API_KEY]", final, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:CONN_SECRET]", final, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:PHONE]", final, StringComparison.Ordinal);
        Assert.NotEmpty(hitTypes);
    }

    [Fact]
    public async Task AgentSkillsAndTokenBudget_EnforcePermissionsAndBlockOverQuota()
    {
        var chatClient = new ScriptedChatClient(_ =>
            [
                new ChatResponseUpdate(ChatRole.Assistant, "ok"),
                new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 400, OutputTokenCount = 100 })])
            ]);

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var managerId = await harness.SeedUserAsync("skill.mgr", [AgentsModule.Chat, AgentsModule.Manage, MonitoringModule.Read]);
        var viewerId = await harness.SeedUserAsync("skill.viewer", [AgentsModule.Chat]);

        var publicSkill = await harness.Skills.CreateAsync(
            managerId,
            new CreateAgentSkillRequest("基础排查手册", "basic-sop", "operations", "通用步骤", "# Basic SOP"),
            "trace-skill-1",
            CancellationToken.None);
        await harness.Skills.CreateAsync(
            managerId,
            new CreateAgentSkillRequest("监控排障手册", "mon-sop", "monitoring", "告警步骤", "# Monitoring SOP", MonitoringModule.Read),
            "trace-skill-2",
            CancellationToken.None);

        var managerCtx = new EnterpriseAgentUserContext(await harness.AuthScope.GetCurrentUserContextAsync(managerId, CancellationToken.None), "t1");
        var viewerCtx = new EnterpriseAgentUserContext(await harness.AuthScope.GetCurrentUserContextAsync(viewerId, CancellationToken.None), "t2");

        var managerRunbooks = await harness.Skills.LoadPermittedRunbooksAsync(managerCtx, CancellationToken.None);
        var viewerRunbooks = await harness.Skills.LoadPermittedRunbooksAsync(viewerCtx, CancellationToken.None);
        Assert.Equal(2, managerRunbooks.Count);
        Assert.Single(viewerRunbooks);
        Assert.Equal(publicSkill.Slug, viewerRunbooks[0].Slug);

        harness.Db.SystemSettings.Add(new SystemSetting
        {
            Key = AgentsModule.SettingDailyUserTokenBudget,
            Value = "500",
            Description = "Daily user cap",
            UpdatedAtUtc = harness.Clock.GetUtcNow().UtcDateTime,
            RowVersion = Guid.NewGuid()
        });
        await harness.Db.SaveChangesAsync();

        var session = await harness.Runtime.CreateSessionAsync(viewerId, new CreateAgentSessionRequest(), "t-b-0", CancellationToken.None);
        var prepared = await harness.Runtime.PrepareMessageRunAsync(viewerId, session.Id, new SendAgentMessageRequest("hello", session.RowVersion), CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared, "t-b-1", CancellationToken.None))
        {
        }

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Runtime.PrepareMessageRunAsync(viewerId, session.Id, new SendAgentMessageRequest("second"), CancellationToken.None));
        Assert.Equal(429, ex.StatusCode);
        Assert.Equal("AGENT_TOKEN_BUDGET_EXCEEDED", ex.Code);
    }

    [Fact]
    public async Task AgentOpsDigestWorkflow_RunsThreeStagesAndNotifiesMonitoringUsers()
    {
        var callCount = 0;
        var chatClient = new ScriptedChatClient(_ =>
        {
            callCount++;
            var text = callCount switch
            {
                1 => "采集完成：数据库健康，活跃告警 0，失败任务 0。",
                2 => "## 总体健康评级\n健康\n## 关键指标与告警分析\n系统运行平稳。",
                _ => "## 总体健康评级\n健康\n## 关键指标与告警分析\n系统运行平稳。\n## 信息缺口与审校说明\n核验通过。"
            };
            return
            [
                new ChatResponseUpdate(ChatRole.Assistant, text),
                new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 100, OutputTokenCount = 40 })])
            ];
        });

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var adminId = await harness.SeedUserAsync("digest.admin", [AgentsModule.Manage, MonitoringModule.Read]);
        var plainUserId = await harness.SeedUserAsync("digest.plain", [AgentsModule.Chat]);

        var trigger = await harness.Digests.TriggerManualAsync(adminId, "trace-digest-1", CancellationToken.None);
        Assert.False(trigger.Deduplicated);
        var dup = await harness.Digests.TriggerManualAsync(adminId, "trace-digest-2", CancellationToken.None);
        Assert.True(dup.Deduplicated);

        var detail = await harness.Digests.ExecuteDigestAsync(trigger.DigestId, CancellationToken.None);
        Assert.NotNull(detail);
        Assert.Equal(AgentOpsDigestStatus.Succeeded, detail!.Status);
        Assert.Equal(3, detail.Stages.Count);
        Assert.Contains("核验通过", detail.ReportMarkdown, StringComparison.Ordinal);
        Assert.Equal(300, detail.InputTokens);
        Assert.Equal(120, detail.OutputTokens);

        var notifications = await harness.Db.Notifications.AsNoTracking().ToListAsync();
        Assert.Single(notifications);
        Assert.Equal(adminId, notifications[0].RecipientId);
        Assert.DoesNotContain(notifications, n => n.RecipientId == plainUserId);
        Assert.Contains("agent.ops_digest.completed", notifications[0].MessageJson ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MultiRoleCatalog_IsolatesAuditAnalystAndWrapsNewWriteToolsWithHitl()
    {
        var chatClient = new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]);
        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var powerUserId = await harness.SeedUserAsync("ops.power", [
            AgentsModule.Chat,
            MonitoringModule.Read,
            MonitoringModule.AlertsHandle,
            LoggingModule.Read,
            PermissionsModule.RolesRead,
            OrganizationModule.UsersRead,
            SystemModule.CacheManage,
            JobsModule.RecurringManage,
            AnnouncementsModule.Manage
        ]);

        var catalog = await harness.Runtime.GetCatalogAsync(powerUserId, "trace-roles", CancellationToken.None);
        Assert.Equal(2, catalog.Agents.Count);

        var opsAgent = catalog.Agents.Single(a => a.Name == AgentsModule.OpsTroubleshooterAgentName);
        var auditAgent = catalog.Agents.Single(a => a.Name == AgentsModule.AuditComplianceAgentName);

        Assert.Contains(opsAgent.AvailableTools, t => t.Name == "evict_cache_target" && t.RequiresApproval);
        Assert.Contains(opsAgent.AvailableTools, t => t.Name == "trigger_recurring_task" && t.RequiresApproval);
        Assert.Contains(opsAgent.AvailableTools, t => t.Name == "create_announcement_draft" && t.RequiresApproval);

        Assert.All(auditAgent.AvailableTools, t => Assert.False(t.RequiresApproval));
        Assert.Contains(auditAgent.AvailableTools, t => t.Name == "list_roles_summary");
        Assert.Contains(auditAgent.AvailableTools, t => t.Name == "list_users_compliance_summary");
        Assert.DoesNotContain(auditAgent.AvailableTools, t => t.Name == "acknowledge_alert");
    }

    [Fact]
    public async Task AgentRegistry_SupportsExternalModuleRegistrationWithoutModifyingRuntime()
    {
        var chatClient = new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]);
        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var userId = await harness.SeedUserAsync("ext.user", [AgentsModule.Chat]);

        var customServices = new ServiceCollection();
        customServices.AddEnterpriseAgent(
            new AgentDefinition(
                Name: "custom-finance-copilot",
                DisplayName: "费用业务助手",
                Description: "External module agent",
                SystemInstructions: "Answer finance questions.",
                SkillSubdirectory: null,
                SuggestedPrompts: ["查询报销进度"]),
            new AgentCapabilities(AllowMcpTools: false, AllowHistoricalKnowledgeRag: false, AllowDatabaseSkills: false),
            ownerModuleKey: "expenses");
        using var sp = customServices.BuildServiceProvider();
        var registrations = sp.GetServices<AgentRegistration>().ToList();
        Assert.Single(registrations);
        Assert.Equal("custom-finance-copilot", registrations[0].Definition.Name);
        Assert.Equal("expenses", registrations[0].OwnerModuleKey);
        Assert.False(registrations[0].Capabilities.AllowMcpTools);

        var customRuntime = new AgentRuntimeService(
            harness.Db,
            harness.AuthScope,
            harness.Providers,
            harness.McpServers,
            registrations,
            [],
            harness.SettingsReader,
            new StaticOptionsMonitor<AgentProviderOptions>(new AgentProviderOptions { Enabled = true }),
            NullLoggerFactory.Instance,
            sp,
            harness.Clock);

        var catalog = await customRuntime.GetCatalogAsync(userId, "trace-ext", CancellationToken.None);
        Assert.Single(catalog.Agents);
        Assert.Equal("custom-finance-copilot", catalog.Agents[0].Name);
    }

    [Fact]
    public void AgentCompactionFactory_ResolveEffectiveTokenBudget_ScalesByContextWindowAndFallsBackToGlobal()
    {
        // Null falls back to global setting (clamped to [2000, 2_000_000]).
        Assert.Equal(12000, AgentCompactionFactory.ResolveEffectiveTokenBudget(12000, null, 2048));
        Assert.Equal(2000, AgentCompactionFactory.ResolveEffectiveTokenBudget(500, null, 2048));
        Assert.Equal(200000, AgentCompactionFactory.ResolveEffectiveTokenBudget(200000, null, 2048));
        Assert.Equal(2_000_000, AgentCompactionFactory.ResolveEffectiveTokenBudget(3_000_000, null, 2048));

        // Matches ContextWindowCompactionStrategy: InputBudget = MaxContextWindowTokens - MaxOutputTokens
        // 8K window: 8192 - 2048 = 6144
        Assert.Equal(6144, AgentCompactionFactory.ResolveEffectiveTokenBudget(12000, 8192, 2048));
        // Tiny usable headroom clamps to floor 2000 (4096 - 3000 = 1096 -> 2000)
        Assert.Equal(2000, AgentCompactionFactory.ResolveEffectiveTokenBudget(12000, 4096, 3000));
        // 128K window: 128000 - 4096 = 123904
        Assert.Equal(123904, AgentCompactionFactory.ResolveEffectiveTokenBudget(12000, 128000, 4096));
        // 1M window is NOT capped at 128000: 1000000 - 4096 = 995904
        Assert.Equal(995904, AgentCompactionFactory.ResolveEffectiveTokenBudget(12000, 1000000, 4096));
    }

    [Fact]
    public async Task AgentProviders_ContextWindowTokens_PersistsAndScalesSessionCompactionBudget()
    {
        await using var harness = await AgentTestHarness.CreateAsync(
            new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]));
        var adminId = await harness.SeedUserAsync("ops.ctxwin", [AgentsModule.Chat, AgentsModule.Manage]);

        // Reject out-of-range contextWindowTokens
        var invalidEx = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Providers.CreateAsync(
                adminId,
                new CreateAgentProviderRequest(
                    Name: "Invalid Window",
                    ProviderType: AgentProviders.OpenAICompatible,
                    Endpoint: "http://localhost:11434/v1",
                    ApiKey: null,
                    OrganizationId: null,
                    Models: ["qwen2.5:7b"],
                    DefaultModel: "qwen2.5:7b",
                    ContextWindowTokens: 1024),
                "trace-cw-invalid",
                CancellationToken.None));
        Assert.Equal("VALIDATION_ERROR", invalidEx.Code);

        var created = await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "Long Context Provider",
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "http://localhost:11434/v1",
                ApiKey: null,
                OrganizationId: null,
                Models: ["qwen2.5:14b"],
                DefaultModel: "qwen2.5:14b",
                MaxOutputTokens: 4096,
                ContextWindowTokens: 64000,
                IsEnabled: true,
                IsDefault: true),
            "trace-cw-create",
            CancellationToken.None);

        Assert.Equal(64000, created.ContextWindowTokens);

        var session = await harness.Runtime.CreateSessionAsync(
            adminId,
            new CreateAgentSessionRequest(ProviderId: created.Id, Model: "qwen2.5:14b"),
            "trace-cw-session",
            CancellationToken.None);

        // 64000 - 4096 = 59904 (matches ContextWindowCompactionStrategy.InputBudgetTokens)
        Assert.Equal(64000, session.ContextWindowTokens);
        Assert.Equal(59904, session.EffectiveCompactionTokenBudget);

        var run = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            session.Id,
            new SendAgentMessageRequest("检查上下文预算", session.RowVersion),
            CancellationToken.None);
        Assert.Equal(59904, run.CompactionTokenBudget);

        // Clearing contextWindowTokens falls back to global setting (24000 in AgentTestHarness default or 12000)
        var updated = await harness.Providers.UpdateAsync(
            adminId,
            created.Id,
            new UpdateAgentProviderRequest(
                Name: created.Name,
                ProviderType: created.ProviderType,
                Endpoint: created.Endpoint,
                ApiKey: null,
                ClearApiKey: false,
                OrganizationId: null,
                Models: created.Models,
                DefaultModel: created.DefaultModel,
                RequestTimeoutSeconds: null,
                Temperature: null,
                MaxOutputTokens: 4096,
                ContextWindowTokens: null,
                IsEnabled: true,
                IsDefault: true,
                SortOrder: 0,
                RowVersion: created.RowVersion),
            "trace-cw-clear",
            CancellationToken.None);
        Assert.Null(updated.ContextWindowTokens);

        var detailAfterClear = await harness.Runtime.GetSessionDetailAsync(adminId, session.Id, CancellationToken.None);
        Assert.Null(detailAfterClear.ContextWindowTokens);
        Assert.Equal(12000, detailAfterClear.EffectiveCompactionTokenBudget);
    }

    [Fact]
    public async Task AgentProviders_DiscoverModels_HandlesCompatibleAzureStoredKeyAndErrors()
    {
        var requests = new List<(Uri Uri, string? AuthScheme, string? AuthParam, string? AzureKey)>();
        HttpResponseMessage Responder(HttpRequestMessage req)
        {
            var azureKey = req.Headers.TryGetValues("api-key", out var values) ? values.FirstOrDefault() : null;
            requests.Add((req.RequestUri!, req.Headers.Authorization?.Scheme, req.Headers.Authorization?.Parameter, azureKey));

            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"data":[{"id":"qwen-max"},{"id":"deepseek-chat"},{"id":"qwen-max"},{"id":""}]}""",
                    System.Text.Encoding.UTF8,
                    "application/json")
            };
        }

        await using var harness = await AgentTestHarness.CreateAsync(
            new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]),
            httpResponder: Responder);
        var adminId = await harness.SeedUserAsync("ops.discover", [AgentsModule.Chat, AgentsModule.Manage]);

        // OpenAI-compatible (without trailing slash) preserves /v1/models and sends Bearer token
        var compat = await harness.Providers.DiscoverModelsAsync(
            adminId,
            new DiscoverAgentProviderModelsRequest(
                ProviderId: null,
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "http://127.0.0.1:11434/v1",
                ApiKey: "unit-bearer-123"),
            "trace-disc-1",
            CancellationToken.None);

        Assert.True(compat.Succeeded);
        Assert.Equal(["deepseek-chat", "qwen-max"], compat.Models);
        Assert.Equal("http://127.0.0.1:11434/v1/models", requests[0].Uri.AbsoluteUri);
        Assert.Equal("Bearer", requests[0].AuthScheme);
        Assert.Equal("unit-bearer-123", requests[0].AuthParam);

        // Stored encrypted key reuse when editing an existing Azure OpenAI provider
        var stored = await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "Azure Disc",
                ProviderType: AgentProviders.AzureOpenAI,
                Endpoint: "https://127.0.0.1:8443",
                ApiKey: "unit-azure-secret",
                OrganizationId: null,
                Models: ["gpt-4.1-mini"],
                DefaultModel: "gpt-4.1-mini"),
            "trace-disc-seed",
            CancellationToken.None);

        var azure = await harness.Providers.DiscoverModelsAsync(
            adminId,
            new DiscoverAgentProviderModelsRequest(
                ProviderId: stored.Id,
                ProviderType: AgentProviders.AzureOpenAI,
                Endpoint: stored.Endpoint,
                ApiKey: null),
            "trace-disc-2",
            CancellationToken.None);

        Assert.True(azure.Succeeded);
        Assert.Equal("https://127.0.0.1:8443/openai/v1/models", requests[1].Uri.AbsoluteUri);
        Assert.Equal("unit-azure-secret", requests[1].AzureKey);

        // Cloud metadata SSRF target is blocked before making any HTTP call
        var blocked = await harness.Providers.DiscoverModelsAsync(
            adminId,
            new DiscoverAgentProviderModelsRequest(
                ProviderId: null,
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "http://169.254.169.254/latest/meta-data/v1",
                ApiKey: null),
            "trace-disc-ssrf",
            CancellationToken.None);

        Assert.False(blocked.Succeeded);
        Assert.Equal("AGENT_ENDPOINT_BLOCKED", blocked.ErrorCode);
        Assert.Equal(2, requests.Count);

        var missingKey = await harness.Providers.DiscoverModelsAsync(
            adminId,
            new DiscoverAgentProviderModelsRequest(
                ProviderId: null,
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "https://8.8.8.8/v1",
                ApiKey: null),
            "trace-disc-nokey",
            CancellationToken.None);
        Assert.False(missingKey.Succeeded);
        Assert.Equal("AGENT_API_KEY_MISSING", missingKey.ErrorCode);
    }

    [Fact]
    public async Task AgentProviders_DiscoverModels_Maps401And404Properly()
    {
        await using var harness = await AgentTestHarness.CreateAsync(
            new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]),
            httpResponder: req => new HttpResponseMessage(
                req.RequestUri!.Port == 9401
                    ? System.Net.HttpStatusCode.Unauthorized
                    : System.Net.HttpStatusCode.NotFound));
        var adminId = await harness.SeedUserAsync("ops.discover.err", [AgentsModule.Chat, AgentsModule.Manage]);

        var res401 = await harness.Providers.DiscoverModelsAsync(
            adminId,
            new DiscoverAgentProviderModelsRequest(null, AgentProviders.OpenAICompatible, "http://127.0.0.1:9401/v1", "bad"),
            "trace-401",
            CancellationToken.None);
        Assert.False(res401.Succeeded);
        Assert.Equal("AGENT_PROVIDER_AUTH_FAILED", res401.ErrorCode);

        var res404 = await harness.Providers.DiscoverModelsAsync(
            adminId,
            new DiscoverAgentProviderModelsRequest(null, AgentProviders.OpenAICompatible, "http://127.0.0.1:9404/v1", null),
            "trace-404",
            CancellationToken.None);
        Assert.False(res404.Succeeded);
        Assert.Equal("AGENT_PROVIDER_MODELS_NOT_SUPPORTED", res404.ErrorCode);
    }

    [Fact]
    public void AgentRequestDtos_HaveValidMvcRecordMetadataWithoutPropertyTargetedValidationAttributes()
    {
        var dtoTypes = typeof(CreateAgentProviderRequest).Assembly
            .GetTypes()
            .Where(t => t.Namespace == typeof(CreateAgentProviderRequest).Namespace && t.Name.EndsWith("Request", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(dtoTypes);

        foreach (var type in dtoTypes)
        {
            var ctorParams = type.GetConstructors()
                .OrderByDescending(c => c.GetParameters().Length)
                .FirstOrDefault()
                ?.GetParameters()
                .Select(p => p.Name)
                .ToHashSet(StringComparer.Ordinal) ?? [];

            foreach (var prop in type.GetProperties().Where(p => ctorParams.Contains(p.Name)))
            {
                var propertyLevelValidationAttrs = prop
                    .GetCustomAttributes(typeof(System.ComponentModel.DataAnnotations.ValidationAttribute), inherit: false);
                Assert.Empty(propertyLevelValidationAttrs);
            }
        }
    }

    [Fact]
    public async Task AgentRuntime_StreamingRun_ForwardsRedactedReasoningDeltaEvents()
    {
        var chatClient = new ScriptedChatClient(_ =>
        [
            new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent("先检查数据库状态，密钥 sk-1234567890abcdefghij")]),
            new ChatResponseUpdate(ChatRole.Assistant, "一切正常。")
        ]);

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var userId = await harness.SeedUserAsync("ops.reasoning", [AgentsModule.Chat]);
        var session = await harness.Runtime.CreateSessionAsync(userId, new CreateAgentSessionRequest(), "trace-reason-1", CancellationToken.None);
        var prepared = await harness.Runtime.PrepareMessageRunAsync(
            userId,
            session.Id,
            new SendAgentMessageRequest("检查状态", session.RowVersion),
            CancellationToken.None);

        var events = new List<AgentStreamEvent>();
        await foreach (var evt in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared, "trace-reason-2", CancellationToken.None))
        {
            events.Add(evt);
        }

        var reasoningEvents = events.Where(e => e.EventType == "reasoning_delta").ToList();
        Assert.Single(reasoningEvents);
        var payloadElement = System.Text.Json.JsonSerializer.SerializeToElement(reasoningEvents[0].Payload);
        var delta = payloadElement.GetProperty("delta").GetString();
        Assert.NotNull(delta);
        Assert.Contains("先检查数据库状态", delta, StringComparison.Ordinal);
        Assert.Contains("[REDACTED:API_KEY]", delta, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-1234567890abcdefghij", delta, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AgentRuntime_StreamingRunWithAttachments_PersistsFilesAndServesOwnerOnly()
    {
        var chatClient = new ScriptedChatClient(_ =>
        [
            new ChatResponseUpdate(ChatRole.Assistant, "已分析日志和截图。")
        ]);

        var fakeStorage = new InMemoryFileStorage();
        await using var harness = await AgentTestHarness.CreateAsync(chatClient, fileStorage: fakeStorage);
        var ownerId = await harness.SeedUserAsync("ops.att.owner", [AgentsModule.Chat]);
        var otherUserId = await harness.SeedUserAsync("ops.att.other", [AgentsModule.Chat]);

        var session = await harness.Runtime.CreateSessionAsync(ownerId, new CreateAgentSessionRequest(), "trace-att-1", CancellationToken.None);
        var logBytes = Encoding.UTF8.GetBytes("2026-12-19 ERROR connection refused");
        var imgBytes = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        var prepared = await harness.Runtime.PrepareMessageRunWithAttachmentsAsync(
            ownerId,
            session.Id,
            new SendAgentMessageRequest("请帮我看这两个附件", session.RowVersion),
            [
                new AgentRuntimeService.AgentAttachmentInput("error.log", "text/plain; charset=utf-8", logBytes.Length, "text", "aabbccddeeff", logBytes, "2026-12-19 ERROR connection refused"),
                new AgentRuntimeService.AgentAttachmentInput("shot.png", "image/png", imgBytes.Length, "image", "112233445566", imgBytes, null)
            ],
            CancellationToken.None);

        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared, "trace-att-2", CancellationToken.None))
        {
        }

        var detail = await harness.Runtime.GetSessionDetailAsync(ownerId, session.Id, CancellationToken.None);
        var userMsg = Assert.Single(detail.Messages, m => m.Role == "user");
        Assert.Equal(2, userMsg.Attachments.Count);
        var logMeta = Assert.Single(userMsg.Attachments, a => a.FileName == "error.log");
        var imgMeta = Assert.Single(userMsg.Attachments, a => a.FileName == "shot.png");
        Assert.NotNull(logMeta.FileId);
        Assert.NotNull(imgMeta.FileId);

        var openedLog = await harness.Runtime.OpenSessionAttachmentAsync(ownerId, session.Id, logMeta.FileId!.Value, CancellationToken.None);
        using (var reader = new StreamReader(openedLog.Stream, Encoding.UTF8))
        {
            Assert.Equal("2026-12-19 ERROR connection refused", await reader.ReadToEndAsync());
        }

        var forbidden = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Runtime.OpenSessionAttachmentAsync(otherUserId, session.Id, logMeta.FileId!.Value, CancellationToken.None));
        Assert.Equal("AGENT_SESSION_NOT_FOUND", forbidden.Code);

        await harness.Runtime.DeleteSessionAsync(ownerId, session.Id, "trace-att-3", CancellationToken.None);
        var remainingLinks = await harness.Db.FileLinks
            .Where(l => l.ResourceType == AgentsModule.AttachmentResourceType && l.ResourceId == session.Id.ToString("D"))
            .CountAsync();
        Assert.Equal(0, remainingLinks);
        var expiredFile = await harness.Db.Files.SingleAsync(f => f.Id == logMeta.FileId!.Value);
        Assert.NotNull(expiredFile.ExpiresAtUtc);
    }

    [Fact]
    public async Task AgentRuntime_MultiTurnAfterPostgresJsonbKeyReordering_Succeeds()
    {
        var seenTurnMessages = new List<string>();
        var chatClient = new ScriptedChatClient(messages =>
        {
            var list = messages.ToList();
            seenTurnMessages.Add(string.Join(" | ", list.Select(m => $"{m.Role}:{m.Text}")));
            return [new ChatResponseUpdate(ChatRole.Assistant, $"第 {seenTurnMessages.Count} 轮回复正常")];
        });

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var userId = await harness.SeedUserAsync("ops.jsonb", [AgentsModule.Chat]);
        var session = await harness.Runtime.CreateSessionAsync(userId, new CreateAgentSessionRequest(), "trace-jsonb-1", CancellationToken.None);

        // Turn 1
        var turn1 = await harness.Runtime.PrepareMessageRunAsync(
            userId,
            session.Id,
            new SendAgentMessageRequest("第一轮排查问题", session.RowVersion),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(turn1, "trace-jsonb-2", CancellationToken.None))
        {
        }

        // Simulate PostgreSQL jsonb key reordering (sort by key length ascending, then ordinal)
        // which moves "$type" (len 5) after shorter keys such as "text" (len 4) or "role" (len 4).
        var stored = await harness.Db.AgentSessions.SingleAsync(s => s.Id == session.Id);
        Assert.False(string.IsNullOrWhiteSpace(stored.SessionStateJson));
        stored.SessionStateJson = ReorderKeysLikePostgresJsonb(stored.SessionStateJson!);
        Assert.Contains("\"text\":", stored.SessionStateJson, StringComparison.Ordinal);
        await harness.Db.SaveChangesAsync();

        // Turn 2 must deserialize cleanly despite jsonb key reordering
        var turn2 = await harness.Runtime.PrepareMessageRunAsync(
            userId,
            session.Id,
            new SendAgentMessageRequest("第二轮继续追问", stored.RowVersion.ToString("D")),
            CancellationToken.None);
        var turn2Events = new List<AgentStreamEvent>();
        await foreach (var evt in harness.Runtime.ExecutePreparedRunStreamingAsync(turn2, "trace-jsonb-3", CancellationToken.None))
        {
            turn2Events.Add(evt);
        }

        Assert.Contains(turn2Events, e => e.EventType == "run_completed");
        Assert.Equal(2, seenTurnMessages.Count);
        Assert.Contains("第一轮排查问题", seenTurnMessages[1], StringComparison.Ordinal);
        Assert.Contains("第 1 轮回复正常", seenTurnMessages[1], StringComparison.Ordinal);
        Assert.Contains("第二轮继续追问", seenTurnMessages[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task AgentRuntime_PostgresChatHistory_PersistsPerServiceCall_AndMigratesLegacySessionState()
    {
        var callNumber = 0;
        var seenPrompts = new List<string>();
        var chatClient = new ScriptedChatClient(messages =>
        {
            callNumber++;
            seenPrompts.Add(string.Join(" | ", messages.Select(m => $"{m.Role}:{m.Text}")));
            if (callNumber == 1)
            {
                return [new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent("call-hist-1", "list_module_states")])];
            }

            if (callNumber == 2)
            {
                return [new ChatResponseUpdate(ChatRole.Assistant, "已完成模块状态核查。")];
            }

            return [new ChatResponseUpdate(ChatRole.Assistant, "已基于迁移历史继续分析。")];
        });

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var userId = await harness.SeedUserAsync("ops.pghist", [AgentsModule.Chat, SystemModule.ModulesRead]);
        var session = await harness.Runtime.CreateSessionAsync(userId, new CreateAgentSessionRequest(), "trace-pghist-1", CancellationToken.None);

        var prepared = await harness.Runtime.PrepareMessageRunAsync(
            userId,
            session.Id,
            new SendAgentMessageRequest("检查一次模块状态", session.RowVersion),
            CancellationToken.None);

        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared, "trace-pghist-2", CancellationToken.None))
        {
        }

        // Verify per-service-call persistence stored user + assistant(tool call) + tool(result) + assistant(final) in agent_session_history_items
        var historyRows = await harness.Db.AgentSessionHistoryItems
            .Where(x => x.SessionId == session.Id)
            .OrderBy(x => x.Sequence)
            .ToListAsync();
        Assert.True(historyRows.Count >= 4, $"Expected >= 4 history rows across tool loop, got {historyRows.Count}");
        Assert.Equal("user", historyRows[0].Role);
        Assert.Contains("tool", historyRows.Select(r => r.Role));

        var storedSession = await harness.Db.AgentSessions.SingleAsync(s => s.Id == session.Id);
        Assert.Contains(PostgresChatHistoryProvider.ProviderStateKey, storedSession.SessionStateJson ?? string.Empty, StringComparison.Ordinal);
        Assert.DoesNotContain("InMemoryChatHistoryProvider", storedSession.SessionStateJson ?? string.Empty, StringComparison.Ordinal);

        // Now verify transparent legacy InMemoryChatHistoryProvider migration on an older session
        var legacySession = await harness.Runtime.CreateSessionAsync(userId, new CreateAgentSessionRequest(), "trace-legacy-1", CancellationToken.None);
        var legacyRecord = await harness.Db.AgentSessions.SingleAsync(s => s.Id == legacySession.Id);
        var legacyMessagesJson = System.Text.Json.JsonSerializer.Serialize(
            new List<ChatMessage>
            {
                new(ChatRole.User, "旧会话历史提问：Redis 连接数偏高"),
                new(ChatRole.Assistant, "旧会话历史答复：建议检查连接池泄露")
            },
            AIJsonUtilities.DefaultOptions);
        legacyRecord.SessionStateJson = $"{{\"stateBag\":{{\"InMemoryChatHistoryProvider\":{{\"messages\":{legacyMessagesJson}}}}}}}";
        await harness.Db.SaveChangesAsync();

        var legacyTurn = await harness.Runtime.PrepareMessageRunAsync(
            userId,
            legacySession.Id,
            new SendAgentMessageRequest("继续排查 Redis 连接池", legacyRecord.RowVersion.ToString("D")),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(legacyTurn, "trace-legacy-2", CancellationToken.None))
        {
        }

        Assert.Contains("Redis 连接数偏高", seenPrompts[^1], StringComparison.Ordinal);
        Assert.Contains("连接池泄露", seenPrompts[^1], StringComparison.Ordinal);

        var migratedRows = await harness.Db.AgentSessionHistoryItems
            .Where(x => x.SessionId == legacySession.Id)
            .OrderBy(x => x.Sequence)
            .ToListAsync();
        Assert.True(migratedRows.Count >= 4);

        var updatedLegacyRecord = await harness.Db.AgentSessions.SingleAsync(s => s.Id == legacySession.Id);
        Assert.DoesNotContain("InMemoryChatHistoryProvider", updatedLegacyRecord.SessionStateJson ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AgentRuntime_PlanMode_PersistsViaAgentModeProvider_AndFiltersWriteTools()
    {
        var capturedToolSets = new List<List<string>>();
        var capturedInstructions = new List<string>();
        var chatClient = new ToolInspectingChatClient((options) =>
        {
            capturedToolSets.Add((options?.Tools ?? []).Select(t => t.Name).ToList());
            capturedInstructions.Add(options?.Instructions ?? string.Empty);
            return [new ChatResponseUpdate(ChatRole.Assistant, "模式测试回复正常。")];
        });

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var userId = await harness.SeedUserAsync("ops.mode", [AgentsModule.Chat, MonitoringModule.Read, MonitoringModule.AlertsHandle, JobsModule.RecurringManage, SystemModule.CacheManage]);
        var session = await harness.Runtime.CreateSessionAsync(userId, new CreateAgentSessionRequest(), "trace-mode-1", CancellationToken.None);
        Assert.Equal("execute", session.AgentMode);

        // Switch session to plan mode
        var switchedToPlan = await harness.Runtime.SwitchSessionModeAsync(
            userId,
            session.Id,
            new SwitchAgentSessionModeRequest("plan", session.RowVersion),
            "trace-mode-2",
            CancellationToken.None);
        Assert.Equal("plan", switchedToPlan.AgentMode);

        var planRun = await harness.Runtime.PrepareMessageRunAsync(
            userId,
            session.Id,
            new SendAgentMessageRequest("帮我规划缓存清理和任务触发步骤", switchedToPlan.RowVersion),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(planRun, "trace-mode-3", CancellationToken.None))
        {
        }

        Assert.Single(capturedToolSets);
        Assert.Contains("plan", capturedInstructions[0], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("trigger_recurring_task", capturedToolSets[0]);
        Assert.DoesNotContain("evict_cache_target", capturedToolSets[0]);
        Assert.DoesNotContain("acknowledge_alert", capturedToolSets[0]);

        // Reload detail and verify mode persisted, then switch back to execute
        var detailAfterPlan = await harness.Runtime.GetSessionDetailAsync(userId, session.Id, CancellationToken.None);
        Assert.Equal("plan", detailAfterPlan.AgentMode);

        var switchedToExecute = await harness.Runtime.SwitchSessionModeAsync(
            userId,
            session.Id,
            new SwitchAgentSessionModeRequest("execute", detailAfterPlan.RowVersion),
            "trace-mode-4",
            CancellationToken.None);
        Assert.Equal("execute", switchedToExecute.AgentMode);

        var execRun = await harness.Runtime.PrepareMessageRunAsync(
            userId,
            session.Id,
            new SendAgentMessageRequest("现在开始执行", switchedToExecute.RowVersion),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(execRun, "trace-mode-5", CancellationToken.None))
        {
        }

        Assert.Equal(2, capturedToolSets.Count);
        Assert.Contains("execute", capturedInstructions[1], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("trigger_recurring_task", capturedToolSets[1]);
        Assert.Contains("evict_cache_target", capturedToolSets[1]);
    }

    [Fact]
    public async Task AgentRuntime_ConcurrentWriteApprovals_SupportsBatchDecisionsWithoutAutoRejectingPeers()
    {
        var callNumber = 0;
        var seenToolResults = new List<string>();
        var chatClient = new ScriptedChatClient(messages =>
        {
            callNumber++;
            foreach (var msg in messages)
            {
                foreach (var res in msg.Contents.OfType<FunctionResultContent>())
                {
                    seenToolResults.Add($"{res.CallId}:{res.Result}");
                }
            }

            if (callNumber == 1)
            {
                return
                [
                    new ChatResponseUpdate(ChatRole.Assistant, [
                        new FunctionCallContent("call-batch-1", "evict_cache_target", new Dictionary<string, object?> { ["region"] = "settings" }),
                        new FunctionCallContent("call-batch-2", "trigger_recurring_task", new Dictionary<string, object?> { ["jobId"] = "nonexistent-job" })
                    ])
                ];
            }

            return [new ChatResponseUpdate(ChatRole.Assistant, "已根据批量审批结果处理完毕。")];
        });

        await using var harness = await AgentTestHarness.CreateAsync(
            chatClient,
            skillsDirectory: Path.Combine(Path.GetTempPath(), $"no-skills-{Guid.NewGuid():N}"));
        var userId = await harness.SeedUserAsync("ops.batchhitl", [
            AgentsModule.Chat,
            SystemModule.CacheManage,
            JobsModule.RecurringManage
        ]);
        var session = await harness.Runtime.CreateSessionAsync(userId, new CreateAgentSessionRequest(), "trace-bh-1", CancellationToken.None);

        var run1 = await harness.Runtime.PrepareMessageRunAsync(
            userId,
            session.Id,
            new SendAgentMessageRequest("清理缓存并触发任务", session.RowVersion),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(run1, "trace-bh-2", CancellationToken.None))
        {
        }

        var detail = await harness.Runtime.GetSessionDetailAsync(userId, session.Id, CancellationToken.None);
        Assert.Equal(2, detail.PendingApprovals.Count);
        var cacheApproval = detail.PendingApprovals.Single(a => a.ToolName == "evict_cache_target");
        var jobApproval = detail.PendingApprovals.Single(a => a.ToolName == "trigger_recurring_task");

        // Submit batch decisions together: approve cache eviction, reject job trigger
        var run2 = await harness.Runtime.PrepareApprovalRunAsync(
            userId,
            session.Id,
            new SubmitAgentApprovalRequest(
                RowVersion: detail.RowVersion,
                Decisions:
                [
                    new AgentApprovalDecisionItem(cacheApproval.RequestId, Approved: true),
                    new AgentApprovalDecisionItem(jobApproval.RequestId, Approved: false, Reason: "暂不触发定时任务")
                ]),
            CancellationToken.None);

        var run2Events = new List<AgentStreamEvent>();
        await foreach (var evt in harness.Runtime.ExecutePreparedRunStreamingAsync(run2, "trace-bh-3", CancellationToken.None))
        {
            run2Events.Add(evt);
        }

        Assert.Contains(run2Events, e => e.EventType == "run_completed");
        var afterDetail = await harness.Runtime.GetSessionDetailAsync(userId, session.Id, CancellationToken.None);
        Assert.Empty(afterDetail.PendingApprovals);
        Assert.Contains(seenToolResults, r => r.StartsWith("call-batch-2:", StringComparison.Ordinal) && r.Contains("暂不触发定时任务", StringComparison.Ordinal));
        Assert.Contains(seenToolResults, r => r.StartsWith("call-batch-1:", StringComparison.Ordinal) && !r.Contains("rejected", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AgentRuntime_StreamingCancellation_PersistsPartialAssistantMessageInHistoryProvider()
    {
        using var cts = new CancellationTokenSource();
        var chatClient = new CancellableStreamingChatClient(cts);

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var userId = await harness.SeedUserAsync("ops.cancel", [AgentsModule.Chat]);
        var session = await harness.Runtime.CreateSessionAsync(userId, new CreateAgentSessionRequest(), "trace-cancel-1", CancellationToken.None);

        var prepared = await harness.Runtime.PrepareMessageRunAsync(
            userId,
            session.Id,
            new SendAgentMessageRequest("请长篇输出诊断报告", session.RowVersion),
            CancellationToken.None);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared, "trace-cancel-2", cts.Token))
            {
            }
        });

        var persistedHistory = await harness.Db.AgentSessionHistoryItems
            .Where(x => x.SessionId == session.Id)
            .OrderBy(x => x.Sequence)
            .ToListAsync();

        Assert.True(persistedHistory.Count >= 2, $"Expected user + partial assistant message persisted on cancellation, got {persistedHistory.Count}");
        Assert.Contains(persistedHistory, h => h.Role == "assistant" && h.SerializedMessageJson.Contains("第一段诊断输出", StringComparison.Ordinal));
    }

    private sealed class CancellableStreamingChatClient(CancellationTokenSource cts) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "full")));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            // Emit > 120 chars so SensitiveDataRedactingChatClient flushes an initial chunk (> 96 char holdback) before cancellation occurs.
            yield return new ChatResponseUpdate(
                ChatRole.Assistant,
                "第一段诊断输出已完成：监控指标显示数据库连接池在过去 15 分钟内存在短暂排队尖峰，建议优先核查慢查询日志与长事务连接占用情况，随后继续排查缓存命中率变化、后台队列积压状态以及上游网关超时重试率是否同步抬升，并在确认根因后按优先级逐项执行只读核验。");
            yield return new ChatResponseUpdate(ChatRole.Assistant, "第二段即将开始。");
            cts.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class ToolInspectingChatClient(Func<ChatOptions?, IReadOnlyList<ChatResponseUpdate>> responder) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Concat(responder(options).Select(u => u.Text)))));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var u in responder(options))
            {
                await Task.Yield();
                yield return u;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    [Fact]
    public async Task AgentRuntime_MultiToolLoopTurn_TracksLastContextTokensSeparatelyFromBilledTotal()
    {
        var callNumber = 0;
        var chatClient = new ScriptedChatClient(_ =>
        {
            callNumber++;
            if (callNumber == 1)
            {
                return
                [
                    new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent("call-1", "list_module_states")]),
                    new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 3000, OutputTokenCount = 80 })])
                ];
            }

            if (callNumber == 2)
            {
                return
                [
                    new ChatResponseUpdate(ChatRole.Assistant, [new FunctionCallContent("call-2", "list_module_states")]),
                    new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 4200, OutputTokenCount = 90 })])
                ];
            }

            return
            [
                new ChatResponseUpdate(ChatRole.Assistant, "模块状态全部正常。"),
                new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 5100, OutputTokenCount = 150 })])
            ];
        });

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var userId = await harness.SeedUserAsync("ops.ctxmeter", [AgentsModule.Chat, SystemModule.ModulesRead]);
        var session = await harness.Runtime.CreateSessionAsync(userId, new CreateAgentSessionRequest(), "trace-meter-1", CancellationToken.None);

        var prepared = await harness.Runtime.PrepareMessageRunAsync(
            userId,
            session.Id,
            new SendAgentMessageRequest("检查模块运行状态", session.RowVersion),
            CancellationToken.None);

        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared, "trace-meter-2", CancellationToken.None))
        {
        }

        var detail = await harness.Runtime.GetSessionDetailAsync(userId, session.Id, CancellationToken.None);
        var assistantMsg = Assert.Single(detail.Messages, m => m.Role == "assistant");

        // Billed turn totals accumulate across all 3 LLM calls in the tool loop: 3000 + 4200 + 5100 = 12300
        Assert.Equal(12300, assistantMsg.InputTokens);
        Assert.Equal(320, assistantMsg.OutputTokens);
        // True context occupancy reflects only the most recent single LLM call (UsageMeter.LastContextTokens = 5100)
        Assert.Equal(5100, detail.LastContextTokens);
    }

    [Fact]
    public async Task AgentRuntime_SwitchSessionModel_PreservesHistoryUpdatesBudgetAndTracksPerMessageUsage()
    {
        var seenTurnMessages = new List<string>();
        var chatClient = new ScriptedChatClient(messages =>
        {
            var list = messages.ToList();
            seenTurnMessages.Add(string.Join(" | ", list.Select(m => $"{m.Role}:{m.Text}")));
            return
            [
                new ChatResponseUpdate(ChatRole.Assistant, $"模型回复第 {seenTurnMessages.Count} 轮"),
                new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails { InputTokenCount = 1000 * seenTurnMessages.Count, OutputTokenCount = 120 })])
            ];
        });

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var adminId = await harness.SeedUserAsync("ops.switch", [AgentsModule.Chat, AgentsModule.Manage]);

        var deepSeek = await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "DeepSeek Prod",
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "https://api.deepseek.com/v1",
                ApiKey: "unit-placeholder-ds-switch",
                OrganizationId: null,
                Models: ["deepseek-chat", "deepseek-reasoner"],
                DefaultModel: "deepseek-chat",
                MaxOutputTokens: 4096,
                ContextWindowTokens: 64000,
                IsEnabled: true,
                IsDefault: true,
                SortOrder: 1),
            "trace-sw-1",
            CancellationToken.None);

        var qwen = await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "Qwen Gateway",
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "https://dashscope.aliyuncs.com/compatible-mode/v1",
                ApiKey: "unit-placeholder-qw-switch",
                OrganizationId: null,
                Models: ["qwen-plus", "qwen-max"],
                DefaultModel: "qwen-plus",
                MaxOutputTokens: 8192,
                ContextWindowTokens: 128000,
                IsEnabled: true,
                IsDefault: false,
                SortOrder: 2),
            "trace-sw-2",
            CancellationToken.None);

        var session = await harness.Runtime.CreateSessionAsync(
            adminId,
            new CreateAgentSessionRequest(ProviderId: deepSeek.Id, Model: "deepseek-chat"),
            "trace-sw-3",
            CancellationToken.None);
        Assert.Equal(59904, session.EffectiveCompactionTokenBudget);

        // Turn 1 with DeepSeek / deepseek-chat
        var turn1 = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            session.Id,
            new SendAgentMessageRequest("第一轮检查网关", session.RowVersion),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(turn1, "trace-sw-4", CancellationToken.None))
        {
        }

        var afterTurn1 = await harness.Runtime.GetSessionDetailAsync(adminId, session.Id, CancellationToken.None);
        var msg1 = Assert.Single(afterTurn1.Messages, m => m.Role == "assistant");
        Assert.Equal("DeepSeek Prod", msg1.ProviderNameSnapshot);
        Assert.Equal("deepseek-chat", msg1.ModelSnapshot);

        // Reject switching to a model outside Qwen's allowlist
        var badSwitch = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Runtime.SwitchSessionModelAsync(
                adminId,
                session.Id,
                new SwitchAgentSessionModelRequest(qwen.Id, "deepseek-chat", afterTurn1.RowVersion),
                "trace-sw-bad",
                CancellationToken.None));
        Assert.Equal("AGENT_MODEL_NOT_ALLOWED", badSwitch.Code);

        // Switch mid-conversation to Qwen Gateway / qwen-max
        var switched = await harness.Runtime.SwitchSessionModelAsync(
            adminId,
            session.Id,
            new SwitchAgentSessionModelRequest(qwen.Id, "qwen-max", afterTurn1.RowVersion),
            "trace-sw-5",
            CancellationToken.None);

        Assert.Equal(qwen.Id, switched.ProviderId);
        Assert.Equal("Qwen Gateway", switched.ProviderNameSnapshot);
        Assert.Equal("qwen-max", switched.ModelSnapshot);
        Assert.True(switched.IsProviderAvailable);
        Assert.Equal(128000, switched.ContextWindowTokens);
        Assert.Equal(119808, switched.EffectiveCompactionTokenBudget);

        // Turn 2 with Qwen / qwen-max must carry Turn 1 history and stamp Qwen on the new message
        harness.Clock.Advance(TimeSpan.FromSeconds(5));
        var turn2 = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            session.Id,
            new SendAgentMessageRequest("第二轮继续深度排查", switched.RowVersion),
            CancellationToken.None);
        Assert.Equal("qwen-max", turn2.ClientResolution.Model);
        Assert.Equal("https://dashscope.aliyuncs.com/compatible-mode/v1", harness.ChatFactory.ResolvedDescriptors[^1].Endpoint);

        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(turn2, "trace-sw-6", CancellationToken.None))
        {
        }

        Assert.Equal(2, seenTurnMessages.Count);
        Assert.Contains("第一轮检查网关", seenTurnMessages[1], StringComparison.Ordinal);
        Assert.Contains("模型回复第 1 轮", seenTurnMessages[1], StringComparison.Ordinal);
        Assert.Contains("第二轮继续深度排查", seenTurnMessages[1], StringComparison.Ordinal);

        var afterTurn2 = await harness.Runtime.GetSessionDetailAsync(adminId, session.Id, CancellationToken.None);
        var assistantMsgs = afterTurn2.Messages.Where(m => m.Role == "assistant").ToList();
        Assert.Equal(2, assistantMsgs.Count);
        Assert.Equal("deepseek-chat", assistantMsgs[0].ModelSnapshot);
        Assert.Equal("qwen-max", assistantMsgs[1].ModelSnapshot);

        // Usage summary attributes each turn to the model that actually ran it
        var usage = await harness.Usage.GetUsageSummaryAsync(adminId, 7, "mine", CancellationToken.None);
        var dsRow = Assert.Single(usage.ByProviderModel, x => x.ProviderName == "DeepSeek Prod" && x.Model == "deepseek-chat");
        var qwRow = Assert.Single(usage.ByProviderModel, x => x.ProviderName == "Qwen Gateway" && x.Model == "qwen-max");
        Assert.Equal(1000, dsRow.InputTokens);
        Assert.Equal(2000, qwRow.InputTokens);

        // Disabling Qwen marks session unavailable, and switching back to DeepSeek recovers the same session!
        await harness.Providers.UpdateAsync(
            adminId,
            qwen.Id,
            new UpdateAgentProviderRequest(
                Name: qwen.Name,
                ProviderType: qwen.ProviderType,
                Endpoint: qwen.Endpoint,
                ApiKey: null,
                ClearApiKey: false,
                OrganizationId: null,
                Models: qwen.Models,
                DefaultModel: qwen.DefaultModel,
                RequestTimeoutSeconds: null,
                Temperature: null,
                MaxOutputTokens: qwen.MaxOutputTokens,
                ContextWindowTokens: qwen.ContextWindowTokens,
                IsEnabled: false,
                IsDefault: false,
                SortOrder: 2,
                RowVersion: qwen.RowVersion),
            "trace-sw-7",
            CancellationToken.None);

        var disabledSession = await harness.Runtime.GetSessionDetailAsync(adminId, session.Id, CancellationToken.None);
        Assert.False(disabledSession.IsProviderAvailable);
        Assert.Equal("AGENT_SESSION_PROVIDER_DISABLED", disabledSession.ProviderUnavailableCode);

        var recovered = await harness.Runtime.SwitchSessionModelAsync(
            adminId,
            session.Id,
            new SwitchAgentSessionModelRequest(deepSeek.Id, "deepseek-reasoner", disabledSession.RowVersion),
            "trace-sw-8",
            CancellationToken.None);
        Assert.True(recovered.IsProviderAvailable);
        Assert.Null(recovered.ProviderUnavailableCode);
        Assert.Equal("deepseek-reasoner", recovered.ModelSnapshot);
    }

    [Fact]
    public async Task AgentRuntime_SwitchSessionModel_BlockedWhilePendingApprovalExists()
    {
        await using var harness = await AgentTestHarness.CreateAsync(
            new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]));
        var adminId = await harness.SeedUserAsync("ops.switch.hitl", [AgentsModule.Chat, AgentsModule.Manage]);

        var p1 = await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "Provider A",
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "https://api.deepseek.com/v1",
                ApiKey: "unit-placeholder-pa",
                OrganizationId: null,
                Models: ["model-a", "model-b"],
                DefaultModel: "model-a",
                IsEnabled: true,
                IsDefault: true,
                SortOrder: 1),
            "trace-hitl-sw-1",
            CancellationToken.None);

        var session = await harness.Runtime.CreateSessionAsync(
            adminId,
            new CreateAgentSessionRequest(ProviderId: p1.Id, Model: "model-a"),
            "trace-hitl-sw-2",
            CancellationToken.None);

        var entity = await harness.Db.AgentSessions.SingleAsync(s => s.Id == session.Id);
        entity.PendingApprovalsJson = """[{"requestId":"req-1","callId":"c-1","toolName":"acknowledge_alert","argumentsJson":"{}","createdAtUtc":"2026-12-18T12:00:00Z"}]""";
        await harness.Db.SaveChangesAsync();

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Runtime.SwitchSessionModelAsync(
                adminId,
                session.Id,
                new SwitchAgentSessionModelRequest(p1.Id, "model-b", entity.RowVersion.ToString("D")),
                "trace-hitl-sw-3",
                CancellationToken.None));
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("AGENT_SESSION_SWITCH_BLOCKED_BY_APPROVAL", ex.Code);
    }

    [Fact]
    public void AgentRuntime_SanitizeSessionStateForModelSwitch_StripsConversationIdAndProtectedData()
    {
        const string input = """{"conversationId":"resp_123","stateBag":{"InMemoryChatHistoryProvider":{"messages":[{"role":"user","contents":[{"$type":"text","text":"hello"}]},{"role":"assistant","contents":[{"$type":"textReasoning","text":"thought","protectedData":"enc_blob_xyz"},{"$type":"text","text":"world"}]}]}}}""";
        var sanitized = AgentRuntimeService.SanitizeSessionStateForModelSwitch(input);

        Assert.DoesNotContain("conversationId", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("protectedData", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("enc_blob_xyz", sanitized, StringComparison.Ordinal);
        Assert.Contains("hello", sanitized, StringComparison.Ordinal);
        Assert.Contains("world", sanitized, StringComparison.Ordinal);
        Assert.Contains("thought", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AgentRuntime_ReasoningEffort_AppliesChatOptionsAndOmitsTemperatureWhenActive()
    {
        var scripted = new ScriptedChatClient(_ =>
        [
            new ChatResponseUpdate(ChatRole.Assistant, "done")
        ]);
        await using var harness = await AgentTestHarness.CreateAsync(scripted);
        var adminId = await harness.SeedUserAsync("ops.reasoning.effort", [AgentsModule.Chat, AgentsModule.Manage]);

        var session = await harness.Runtime.CreateSessionAsync(
            adminId,
            new CreateAgentSessionRequest(),
            "trace-re-1",
            CancellationToken.None);

        // 1) Auto (null): preserves Temperature (0.2) and does not send ReasoningOptions
        var turnAuto = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            session.Id,
            new SendAgentMessageRequest("检查状态", session.RowVersion, ReasoningEffort: null),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(turnAuto, "trace-re-2", CancellationToken.None))
        {
        }
        var afterAuto = await harness.Runtime.GetSessionDetailAsync(adminId, session.Id, CancellationToken.None);
        var optAuto = scripted.CapturedOptions[^1];
        Assert.NotNull(optAuto);
        Assert.Null(optAuto.Reasoning);
        Assert.Equal(0.2f, optAuto.Temperature);

        // 2) Active effort ("high"): sets Effort=High, Output=Full, and automatically omits Temperature
        var turnHigh = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            session.Id,
            new SendAgentMessageRequest("深度根因分析", afterAuto.RowVersion, ReasoningEffort: "high"),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(turnHigh, "trace-re-3", CancellationToken.None))
        {
        }
        var afterHigh = await harness.Runtime.GetSessionDetailAsync(adminId, session.Id, CancellationToken.None);
        var optHigh = scripted.CapturedOptions[^1];
        Assert.NotNull(optHigh);
        Assert.NotNull(optHigh.Reasoning);
        Assert.Equal(ReasoningEffort.High, optHigh.Reasoning.Effort);
        Assert.Equal(ReasoningOutput.Full, optHigh.Reasoning.Output);
        Assert.Null(optHigh.Temperature);

        // 3) Explicitly disabled ("none"): sets Effort=None, Output=None, and keeps Temperature (0.2)
        var turnNone = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            session.Id,
            new SendAgentMessageRequest("简短汇总", afterHigh.RowVersion, ReasoningEffort: "none"),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(turnNone, "trace-re-4", CancellationToken.None))
        {
        }
        var optNone = scripted.CapturedOptions[^1];
        Assert.NotNull(optNone);
        Assert.NotNull(optNone.Reasoning);
        Assert.Equal(ReasoningEffort.None, optNone.Reasoning.Effort);
        Assert.Equal(ReasoningOutput.None, optNone.Reasoning.Output);
        Assert.Equal(0.2f, optNone.Temperature);
    }

    [Fact]
    public void AgentRuntime_ParseReasoningEffort_ValidatesKnownAndRejectsInvalidValues()
    {
        Assert.Null(AgentRuntimeService.ParseReasoningEffort(null));
        Assert.Null(AgentRuntimeService.ParseReasoningEffort(""));
        Assert.Null(AgentRuntimeService.ParseReasoningEffort("auto"));
        Assert.Equal(ReasoningEffort.None, AgentRuntimeService.ParseReasoningEffort("none"));
        Assert.Equal(ReasoningEffort.Low, AgentRuntimeService.ParseReasoningEffort("LOW"));
        Assert.Equal(ReasoningEffort.Medium, AgentRuntimeService.ParseReasoningEffort("medium"));
        Assert.Equal(ReasoningEffort.High, AgentRuntimeService.ParseReasoningEffort("high"));
        Assert.Equal(ReasoningEffort.ExtraHigh, AgentRuntimeService.ParseReasoningEffort("xhigh"));
        Assert.Equal(ReasoningEffort.ExtraHigh, AgentRuntimeService.ParseReasoningEffort("extra_high"));

        var ex = Assert.Throws<ApiException>(() => AgentRuntimeService.ParseReasoningEffort("turbo"));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("VALIDATION_ERROR", ex.Code);
    }

    [Fact]
    public async Task AgentDefinitionPlatform_CreateRunWhitelistZeroPrivilegeEscalationAndDecommissionReadOnly()
    {
        var scripted = new ScriptedChatClient(_ =>
        [
            new ChatResponseUpdate(ChatRole.Assistant, "custom-agent-reply")
        ]);
        await using var harness = await AgentTestHarness.CreateAsync(scripted);
        var adminId = await harness.SeedUserAsync("ops.def.admin", [AgentsModule.Chat, AgentsModule.Manage, MonitoringModule.Read, LoggingModule.Read, MonitoringModule.AlertsHandle]);
        var basicUserId = await harness.SeedUserAsync("ops.def.basic", [AgentsModule.Chat, MonitoringModule.Read]);

        // Tooling catalog exposes decoupled built-in tools across providers
        var toolingCatalog = await harness.Definitions.GetToolingCatalogAsync(adminId, CancellationToken.None);
        Assert.Contains(toolingCatalog.BuiltinTools, t => t.Name == "get_operational_overview");
        Assert.Contains(toolingCatalog.BuiltinTools, t => t.Name == "list_roles_summary");
        Assert.Contains(toolingCatalog.BuiltinTools, t => t.Name == "acknowledge_alert" && t.IsWriteOperation);

        // Create a custom agent with selected built-in tools, template variables, and ForceApproval=false
        var created = await harness.Definitions.CreateAsync(
            adminId,
            new CreateAgentDefinitionRequest(
                Slug: "cache-specialist",
                DisplayName: "缓存与监控专项助手",
                Description: "专注监控概况与告警确认的自定义助手",
                SystemInstructions: "你好 {{user_display_name}}，当前日期 {{current_date}}。",
                Icon: "DatabaseOutlined",
                Category: "operations",
                SuggestedPrompts: ["检查监控概况"],
                BuiltinToolMode: AgentToolBindingModes.Selected,
                AllowedBuiltinTools: ["get_operational_overview", "acknowledge_alert"],
                McpBindingMode: AgentToolBindingModes.None,
                SkillBindingMode: AgentToolBindingModes.None,
                ForceApprovalForWriteTools: false,
                DefaultReasoningEffort: "medium"),
            "trace-def-1",
            CancellationToken.None);

        Assert.False(created.IsBuiltIn);
        Assert.Equal(1, created.CurrentVersion);
        Assert.Equal("cache-specialist", created.Slug);

        // Zero privilege escalation: basicUser lacks alerts.handle, so acknowledge_alert is filtered out of catalog
        var basicCatalog = await harness.Runtime.GetCatalogAsync(basicUserId, "trace-def-2", CancellationToken.None);
        var basicCustom = Assert.Single(basicCatalog.Agents, a => a.Name == "cache-specialist");
        Assert.Single(basicCustom.AvailableTools);
        Assert.Equal("get_operational_overview", basicCustom.AvailableTools[0].Name);

        // Monotonic HITL safety: admin has alerts.handle and global requireApproval=true, so acknowledge_alert still requires approval
        var adminCatalog = await harness.Runtime.GetCatalogAsync(adminId, "trace-def-3", CancellationToken.None);
        var adminCustom = Assert.Single(adminCatalog.Agents, a => a.Name == "cache-specialist");
        Assert.Equal(2, adminCustom.AvailableTools.Count);
        Assert.True(adminCustom.AvailableTools.Single(t => t.Name == "acknowledge_alert").RequiresApproval);

        // Run the custom agent and verify rendered prompt variables + default reasoning effort
        var session = await harness.Runtime.CreateSessionAsync(
            adminId,
            new CreateAgentSessionRequest(AgentName: "cache-specialist"),
            "trace-def-4",
            CancellationToken.None);

        var prepared = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            session.Id,
            new SendAgentMessageRequest("请检查概况", session.RowVersion),
            CancellationToken.None);
        Assert.Equal(ReasoningEffort.Medium, prepared.ReasoningEffort);
        Assert.True(prepared.RequireApprovalForWriteTools);

        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared, "trace-def-5", CancellationToken.None))
        {
        }

        var captured = scripted.CapturedOptions[^1];
        Assert.NotNull(captured);
        Assert.Contains("ops.def.admin", captured.Instructions, StringComparison.Ordinal);
        Assert.Contains("2026-12-18", captured.Instructions, StringComparison.Ordinal);
        Assert.Equal(ReasoningEffort.Medium, captured.Reasoning?.Effort);
        Assert.Null(captured.Temperature);

        // Deleting custom agent preserves history session but marks it unavailable/read-only
        await harness.Definitions.DeleteAsync(adminId, created.Id, "trace-def-6", CancellationToken.None);
        var detailAfterDelete = await harness.Runtime.GetSessionDetailAsync(adminId, session.Id, CancellationToken.None);
        Assert.False(detailAfterDelete.IsAgentAvailable);
        Assert.Equal("AGENT_DEFINITION_DELETED", detailAfterDelete.AgentUnavailableCode);

        var blockedEx = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Runtime.PrepareMessageRunAsync(
                adminId,
                session.Id,
                new SendAgentMessageRequest("继续提问", detailAfterDelete.RowVersion),
                CancellationToken.None));
        Assert.Equal(409, blockedEx.StatusCode);
        Assert.Equal("AGENT_DEFINITION_DELETED", blockedEx.Code);
    }

    [Fact]
    public async Task AgentDefinitionPlatform_RevisionsRollbackBuiltInResetSubAgentCycleAndImportExport()
    {
        var scripted = new ScriptedChatClient(_ =>
        [
            new ChatResponseUpdate(ChatRole.Assistant, "ok")
        ]);
        await using var harness = await AgentTestHarness.CreateAsync(scripted);
        var adminId = await harness.SeedUserAsync("ops.def.phaseb", [AgentsModule.Chat, AgentsModule.Manage, MonitoringModule.Read, LoggingModule.Read]);

        // Ensure built-in templates are seeded and protected from deletion
        var defs = await harness.Definitions.ListAsync(adminId, CancellationToken.None);
        var opsBuiltIn = Assert.Single(defs, d => d.Slug == AgentsModule.OpsTroubleshooterAgentName);
        Assert.True(opsBuiltIn.IsBuiltIn);

        var delEx = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Definitions.DeleteAsync(adminId, opsBuiltIn.Id, "trace-pb-1", CancellationToken.None));
        Assert.Equal(409, delEx.StatusCode);
        Assert.Equal("AGENT_DEFINITION_BUILTIN_PROTECTED", delEx.Code);

        // Edit built-in prompt (v2), inspect revisions, rollback to v1 (v3), then reset built-in (v4)
        var opsDetail = await harness.Definitions.GetByIdAsync(adminId, opsBuiltIn.Id, CancellationToken.None);
        var updatedV2 = await harness.Definitions.UpdateAsync(
            adminId,
            opsBuiltIn.Id,
            new UpdateAgentDefinitionRequest(
                DisplayName: opsDetail.DisplayName,
                Description: opsDetail.Description,
                SystemInstructions: "Custom v2 instructions for testing",
                Icon: opsDetail.Icon,
                Category: opsDetail.Category,
                RequiredPermission: opsDetail.RequiredPermission,
                SuggestedPrompts: opsDetail.SuggestedPrompts,
                DefaultProviderId: null,
                DefaultModel: null,
                DefaultReasoningEffort: "high",
                TemperatureOverride: null,
                MaxOutputTokensOverride: null,
                MaxToolRoundsOverride: 10,
                BuiltinToolMode: opsDetail.BuiltinToolMode,
                AllowedBuiltinTools: opsDetail.AllowedBuiltinTools,
                McpBindingMode: opsDetail.McpBindingMode,
                AllowedMcpServerIds: opsDetail.AllowedMcpServerIds,
                SkillBindingMode: opsDetail.SkillBindingMode,
                AllowedSkillIds: opsDetail.AllowedSkillIds,
                SubAgentSlugs: [AgentsModule.AuditComplianceAgentName],
                AllowHistoricalKnowledgeRag: opsDetail.AllowHistoricalKnowledgeRag,
                AllowTodoTracking: opsDetail.AllowTodoTracking,
                AllowContextCompaction: opsDetail.AllowContextCompaction,
                ForceApprovalForWriteTools: true,
                IsEnabled: true,
                SortOrder: opsDetail.SortOrder,
                RowVersion: opsDetail.RowVersion,
                ChangeSummary: "挂载审计子智能体并调整 Prompt"),
            "trace-pb-2",
            CancellationToken.None);

        Assert.Equal(2, updatedV2.CurrentVersion);
        Assert.Single(updatedV2.SubAgentSlugs, AgentsModule.AuditComplianceAgentName);

        // Cycle prevention: audit-compliance-analyst cannot delegate back to ops-troubleshooter
        var auditBuiltIn = Assert.Single(defs, d => d.Slug == AgentsModule.AuditComplianceAgentName);
        var auditDetail = await harness.Definitions.GetByIdAsync(adminId, auditBuiltIn.Id, CancellationToken.None);
        var cycleEx = await Assert.ThrowsAsync<ApiException>(() =>
            harness.Definitions.UpdateAsync(
                adminId,
                auditDetail.Id,
                new UpdateAgentDefinitionRequest(
                    DisplayName: auditDetail.DisplayName,
                    Description: auditDetail.Description,
                    SystemInstructions: auditDetail.SystemInstructions,
                    Icon: auditDetail.Icon,
                    Category: auditDetail.Category,
                    RequiredPermission: auditDetail.RequiredPermission,
                    SuggestedPrompts: auditDetail.SuggestedPrompts,
                    DefaultProviderId: null,
                    DefaultModel: null,
                    DefaultReasoningEffort: null,
                    TemperatureOverride: null,
                    MaxOutputTokensOverride: null,
                    MaxToolRoundsOverride: null,
                    BuiltinToolMode: auditDetail.BuiltinToolMode,
                    AllowedBuiltinTools: auditDetail.AllowedBuiltinTools,
                    McpBindingMode: auditDetail.McpBindingMode,
                    AllowedMcpServerIds: auditDetail.AllowedMcpServerIds,
                    SkillBindingMode: auditDetail.SkillBindingMode,
                    AllowedSkillIds: auditDetail.AllowedSkillIds,
                    SubAgentSlugs: [AgentsModule.OpsTroubleshooterAgentName],
                    AllowHistoricalKnowledgeRag: auditDetail.AllowHistoricalKnowledgeRag,
                    AllowTodoTracking: auditDetail.AllowTodoTracking,
                    AllowContextCompaction: auditDetail.AllowContextCompaction,
                    ForceApprovalForWriteTools: false,
                    IsEnabled: true,
                    SortOrder: auditDetail.SortOrder,
                    RowVersion: auditDetail.RowVersion),
                "trace-pb-3",
                CancellationToken.None));
        Assert.Equal(409, cycleEx.StatusCode);
        Assert.Equal("AGENT_DEFINITION_SUBAGENT_CYCLE", cycleEx.Code);

        // Sub-agent delegation registers delegate_audit_compliance_analyst as a tool at runtime
        var subSession = await harness.Runtime.CreateSessionAsync(
            adminId,
            new CreateAgentSessionRequest(AgentName: AgentsModule.OpsTroubleshooterAgentName),
            "trace-pb-4",
            CancellationToken.None);
        var subPrepared = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            subSession.Id,
            new SendAgentMessageRequest("检查合规风险", subSession.RowVersion),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(subPrepared, "trace-pb-5", CancellationToken.None))
        {
        }
        var subCaptured = scripted.CapturedOptions[^1];
        Assert.NotNull(subCaptured?.Tools);
        Assert.Contains(subCaptured.Tools, t => string.Equals(t.Name, "delegate_audit_compliance_analyst", StringComparison.Ordinal));

        // Rollback v2 -> v1 produces v3 with original instructions
        var rolledBack = await harness.Definitions.RollbackAsync(
            adminId,
            opsBuiltIn.Id,
            targetVersion: 1,
            new RollbackAgentDefinitionRequest(updatedV2.RowVersion),
            "trace-pb-6",
            CancellationToken.None);
        Assert.Equal(3, rolledBack.CurrentVersion);
        Assert.Equal(opsDetail.SystemInstructions, rolledBack.SystemInstructions);
        Assert.Empty(rolledBack.SubAgentSlugs);

        var revisions = await harness.Definitions.ListRevisionsAsync(adminId, opsBuiltIn.Id, CancellationToken.None);
        Assert.Equal([3, 2, 1], revisions.Select(r => r.Version).ToArray());

        // Export JSON and re-import as a brand new cloned definition with portable slug resolution
        var exported = await harness.Definitions.ExportAsync(adminId, auditDetail.Id, CancellationToken.None);
        Assert.Equal(AgentDefinitionService.ExportSchemaVersion, exported.SchemaVersion);

        var imported = await harness.Definitions.ImportAsync(
            adminId,
            new ImportAgentDefinitionRequest(
                Definition: exported with
                {
                    AllowedBuiltinTools = [.. exported.AllowedBuiltinTools, "nonexistent_future_tool"]
                },
                Mode: "create",
                OverrideSlug: "imported-compliance-bot",
                OverrideDisplayName: "导入的合规助手"),
            "trace-pb-7",
            CancellationToken.None);

        Assert.False(imported.Overwritten);
        Assert.Equal("imported-compliance-bot", imported.Definition.Slug);
        Assert.Single(imported.Warnings);
        Assert.Contains("nonexistent_future_tool", imported.Warnings[0], StringComparison.Ordinal);

        // Reset built-in succeeds and increments version
        var reset = await harness.Definitions.ResetBuiltInAsync(
            adminId,
            opsBuiltIn.Id,
            new ResetAgentDefinitionRequest(rolledBack.RowVersion),
            "trace-pb-8",
            CancellationToken.None);
        Assert.Equal(4, reset.CurrentVersion);
    }

    [Fact]
    public async Task ModuleAgentPolicy_FourLayerFunnel_FiltersF14DisabledModuleWriteToggleAndToolKillSwitch()
    {
        await using var harness = await AgentTestHarness.CreateAsync(
            new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]));

        var adminId = await harness.SeedUserAsync(
            "policy.admin",
            [AgentsModule.Chat, AgentsModule.Manage, SystemModule.ModulesRead, SystemModule.ModulesManage, MonitoringModule.Read, MonitoringModule.AlertsHandle, LoggingModule.Read]);

        // Baseline: monitoring read + write tools are present
        var baseline = await harness.Runtime.GetCatalogAsync(adminId, "trace-base", CancellationToken.None);
        var opsTools = baseline.Agents.Single(a => a.Name == AgentsModule.OpsTroubleshooterAgentName).AvailableTools;
        Assert.Contains(opsTools, t => t.Name == "get_alert_detail");
        Assert.Contains(opsTools, t => t.Name == "acknowledge_alert" && t.RequiresApproval);
        Assert.True(baseline.ModulePolicies!["monitoring"].EnableCopilotEntry);
        Assert.Contains(baseline.QuickActions!, a => a.ModuleKey == "monitoring");

        // L2: Disable write tools & kill-switch get_alert_detail on monitoring module via ModuleAgentPolicyService
        var updatedPolicy = await harness.ModuleAgentPolicies.UpdateAsync(
            adminId,
            MonitoringModule.ModuleKey,
            new UpdateModuleAgentPolicyRequest(
                IsAiEnabled: true,
                AllowReadTools: true,
                AllowWriteTools: false,
                ForceApprovalForWriteTools: true,
                EnableCopilotEntry: true,
                DefaultAgentSlug: AgentsModule.OpsTroubleshooterAgentName,
                DisabledToolNames: ["get_alert_detail"],
                RowVersion: null),
            "trace-policy-1",
            CancellationToken.None);
        Assert.False(updatedPolicy.AllowWriteTools);
        Assert.Contains("get_alert_detail", updatedPolicy.DisabledToolNames);

        // Regression: HybridCache serializes & deserializes IReadOnlyDictionary<string, ModuleAgentPolicySnapshot> via System.Text.Json
        var allSnapshots = await harness.ModuleAgentPolicyProvider.GetAllPoliciesAsync(CancellationToken.None);
        var serializedSnapshots = System.Text.Json.JsonSerializer.Serialize(allSnapshots);
        var roundTripped = System.Text.Json.JsonSerializer.Deserialize<IReadOnlyDictionary<string, ModuleAgentPolicySnapshot>>(serializedSnapshots);
        Assert.NotNull(roundTripped);
        Assert.Contains("get_alert_detail", roundTripped[MonitoringModule.ModuleKey].DisabledToolNames);

        var afterPolicy = await harness.Runtime.GetCatalogAsync(adminId, "trace-after-policy", CancellationToken.None);
        var toolsAfterPolicy = afterPolicy.Agents.Single(a => a.Name == AgentsModule.OpsTroubleshooterAgentName).AvailableTools;
        Assert.Contains(toolsAfterPolicy, t => t.Name == "list_alerts");
        Assert.DoesNotContain(toolsAfterPolicy, t => t.Name == "get_alert_detail");
        Assert.DoesNotContain(toolsAfterPolicy, t => t.Name == "acknowledge_alert");

        // L2: Turn off module AI entirely -> all monitoring tools & quick actions vanish, Copilot entry disabled
        await harness.ModuleAgentPolicies.UpdateAsync(
            adminId,
            MonitoringModule.ModuleKey,
            new UpdateModuleAgentPolicyRequest(
                IsAiEnabled: false,
                AllowReadTools: true,
                AllowWriteTools: true,
                ForceApprovalForWriteTools: false,
                EnableCopilotEntry: true,
                DefaultAgentSlug: null,
                DisabledToolNames: [],
                RowVersion: updatedPolicy.RowVersion),
            "trace-policy-2",
            CancellationToken.None);

        var afterAiOff = await harness.Runtime.GetCatalogAsync(adminId, "trace-ai-off", CancellationToken.None);
        var toolsAfterAiOff = afterAiOff.Agents.Single(a => a.Name == AgentsModule.OpsTroubleshooterAgentName).AvailableTools;
        Assert.DoesNotContain(toolsAfterAiOff, t => t.Name == "list_alerts");
        Assert.DoesNotContain(toolsAfterAiOff, t => t.Name == "get_operational_overview");
        Assert.False(afterAiOff.ModulePolicies!["monitoring"].EnableCopilotEntry);
        Assert.DoesNotContain(afterAiOff.QuickActions!, a => a.ModuleKey == "monitoring");

        // Re-enable module AI, then test L1: F14 runtime disable of monitoring module
        var reEnabled = await harness.ModuleAgentPolicies.GetAsync(adminId, MonitoringModule.ModuleKey, CancellationToken.None);
        await harness.ModuleAgentPolicies.UpdateAsync(
            adminId,
            MonitoringModule.ModuleKey,
            new UpdateModuleAgentPolicyRequest(true, true, true, false, true, null, [], reEnabled.RowVersion),
            "trace-policy-3",
            CancellationToken.None);

        harness.ModuleStates.SetStatus(MonitoringModule.ModuleKey, ModuleRuntimeStatus.Disabled);
        var afterF14Off = await harness.Runtime.GetCatalogAsync(adminId, "trace-f14-off", CancellationToken.None);
        var toolsAfterF14Off = afterF14Off.Agents.Single(a => a.Name == AgentsModule.OpsTroubleshooterAgentName).AvailableTools;
        Assert.DoesNotContain(toolsAfterF14Off, t => t.Name == "get_operational_overview");
        Assert.False(afterF14Off.ModulePolicies!["monitoring"].IsAiEnabled);
    }

    [Fact]
    public async Task AgentRuntime_PageContextEnricher_InjectsServerVerifiedEntityAndRejectsUnauthorizedCaller()
    {
        var chatClient = new ScriptedChatClient(_ =>
            [new ChatResponseUpdate(ChatRole.Assistant, "收到上下文并完成分析。")]);

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var opsUserId = await harness.SeedUserAsync("ctx.ops", [AgentsModule.Chat, MonitoringModule.Read]);
        var noMonUserId = await harness.SeedUserAsync("ctx.nomon", [AgentsModule.Chat]);

        var alertId = Guid.CreateVersion7();
        var ruleId = Guid.CreateVersion7();
        var nowUtc = harness.Clock.GetUtcNow().UtcDateTime;
        harness.Db.AlertRules.Add(new AlertRule
        {
            Id = ruleId,
            RuleKey = "api.5xx.rate",
            Name = "API 5xx 异常飙升",
            MetricKey = "http.5xx_rate",
            Scope = "api",
            ComparisonOperator = ">=",
            Threshold = 5m,
            Unit = "%",
            Severity = "Critical",
            IsEnabled = true,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            RowVersion = Guid.NewGuid()
        });
        harness.Db.AlertIncidents.Add(new AlertIncident
        {
            Id = alertId,
            RuleId = ruleId,
            RuleKey = "api.5xx.rate",
            RuleName = "API 5xx 异常飙升",
            MetricKey = "http.5xx_rate",
            Scope = "api",
            Unit = "%",
            ComparisonOperatorSnapshot = ">=",
            ThresholdSnapshot = 5m,
            Severity = "Critical",
            Status = AlertIncidentStatus.Active,
            DataSource = "in-process:api-window",
            TriggerReason = "5xx 错误率达到 12.5%",
            TriggerValue = 12.5m,
            TriggeredAtUtc = nowUtc,
            LastObservedAtUtc = nowUtc,
            LastObservedValue = 12.5m,
            LastSampleAtUtc = nowUtc,
            RowVersion = Guid.NewGuid()
        });
        await harness.Db.SaveChangesAsync();

        var pageCtx = new AgentPageContextDto(
            ModuleKey: MonitoringModule.ModuleKey,
            RoutePath: "/operations/alerts",
            EntityType: "AlertIncident",
            EntityId: alertId.ToString("D"),
            TitleHint: "fake untrusted title");

        // Authorized user gets server-verified alert context injected
        var opsSession = await harness.Runtime.CreateSessionAsync(opsUserId, new CreateAgentSessionRequest(AgentsModule.OpsTroubleshooterAgentName), "t-ctx-1", CancellationToken.None);
        var preparedOps = await harness.Runtime.PrepareMessageRunAsync(opsUserId, opsSession.Id, new SendAgentMessageRequest("分析当前告警", opsSession.RowVersion, PageContext: pageCtx), CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(preparedOps, "t-ctx-1", CancellationToken.None)) { }

        Assert.Single(chatClient.CapturedOptions);
        var opsInstructions = chatClient.CapturedOptions[0]?.Instructions ?? string.Empty;
        Assert.Contains("<page_context trust=\"server_verified_readonly\">", opsInstructions, StringComparison.Ordinal);
        Assert.Contains("API 5xx 异常飙升", opsInstructions, StringComparison.Ordinal);
        Assert.DoesNotContain("fake untrusted title", opsInstructions, StringComparison.Ordinal);

        // Unauthorized user (missing monitoring.read) must NOT receive alert details in system prompt
        var noMonSession = await harness.Runtime.CreateSessionAsync(noMonUserId, new CreateAgentSessionRequest(AgentsModule.OpsTroubleshooterAgentName), "t-ctx-2", CancellationToken.None);
        var preparedNoMon = await harness.Runtime.PrepareMessageRunAsync(noMonUserId, noMonSession.Id, new SendAgentMessageRequest("分析当前告警", noMonSession.RowVersion, PageContext: pageCtx), CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(preparedNoMon, "t-ctx-2", CancellationToken.None)) { }

        Assert.Equal(2, chatClient.CapturedOptions.Count);
        var noMonInstructions = chatClient.CapturedOptions[1]?.Instructions ?? string.Empty;
        Assert.DoesNotContain("<page_context", noMonInstructions, StringComparison.Ordinal);
        Assert.DoesNotContain("API 5xx 异常飙升", noMonInstructions, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AgentBackgroundRunner_EnforcesModulePolicyBudgetAndAuditsReadOnlyRun()
    {
        var chatClient = new ScriptedChatClient(_ =>
            [new ChatResponseUpdate(ChatRole.Assistant, "合规要点：请核对发票与审批链路，token=sk-secret12345678901234567890")]);

        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var adminId = await harness.SeedUserAsync("bg.admin", [SystemModule.ModulesRead, SystemModule.ModulesManage, AgentsModule.Manage]);

        // Seed enabled default DB provider
        await harness.Providers.CreateAsync(
            adminId,
            new CreateAgentProviderRequest(
                Name: "BgProvider",
                ProviderType: AgentProviders.OpenAICompatible,
                Endpoint: "http://localhost:11434/v1",
                ApiKey: null,
                OrganizationId: null,
                Models: ["qwen-plus"],
                DefaultModel: "qwen-plus",
                IsEnabled: true,
                IsDefault: true),
            "t-bg-prov",
            CancellationToken.None);

        var okResult = await harness.BackgroundRunner.RunReadOnlyAsync(
            new AgentBackgroundRunRequest(
                OwnerModuleKey: MonitoringModule.ModuleKey,
                Purpose: "unit-test-bg-check",
                Instructions: "你是只读后台分析助手。",
                Prompt: "请输出检查结论",
                AllowedToolNames: [],
                TraceId: "t-bg-ok"),
            CancellationToken.None);

        Assert.True(okResult.Succeeded);
        Assert.Contains("[REDACTED", okResult.OutputText, StringComparison.Ordinal);
        Assert.DoesNotContain("sk-secret1234567890", okResult.OutputText, StringComparison.Ordinal);

        // Disable monitoring module AI -> runner must fail closed with MODULE_AI_DISABLED
        await harness.ModuleAgentPolicies.UpdateAsync(
            adminId,
            MonitoringModule.ModuleKey,
            new UpdateModuleAgentPolicyRequest(false, true, false, false, false, null, [], null),
            "t-bg-off",
            CancellationToken.None);

        var blocked = await harness.BackgroundRunner.RunReadOnlyAsync(
            new AgentBackgroundRunRequest(
                OwnerModuleKey: MonitoringModule.ModuleKey,
                Purpose: "unit-test-bg-blocked",
                Instructions: "test",
                Prompt: "test"),
            CancellationToken.None);

        Assert.False(blocked.Succeeded);
        Assert.Equal("MODULE_AI_DISABLED", blocked.FailureCode);
    }

#if INCLUDE_EXAMPLE_MODULES
    [Fact]
    public async Task FullEdition_ExpensesAndAssetsAgentTools_EnforceScopeAndDefaultWriteOff()
    {
        await using var harness = await AgentTestHarness.CreateAsync(
            new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]));

        var deptId = Guid.CreateVersion7();
        var nowUtc = harness.Clock.GetUtcNow().UtcDateTime;
        harness.Db.Departments.Add(new Department
        {
            Id = deptId,
            Code = "DEPT-FIN",
            Name = "财务部",
            IsActive = true,
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        });
        await harness.Db.SaveChangesAsync();

        var userId = await harness.SeedUserAsync(
            "biz.agent.user",
            [AgentsModule.Chat, ExpensesModule.Read, ExpensesModule.Approve, AssetsModule.Read, AssetsModule.Manage, SystemModule.ModulesRead, SystemModule.ModulesManage]);

        var expenseId = Guid.CreateVersion7();
        harness.Db.ExpenseRequests.Add(new ExpenseRequest
        {
            Id = expenseId,
            ApplicantId = userId,
            DepartmentIdSnapshot = deptId,
            Amount = 1280.50m,
            Currency = "CNY",
            Reason = "云主机年度扩容费用",
            Status = ExpenseStatus.PendingApproval,
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            SubmittedAtUtc = nowUtc
        });
        var assetId = Guid.CreateVersion7();
        harness.Db.Assets.Add(new AssetItem
        {
            Id = assetId,
            AssetCode = "AST-2026-001",
            Name = "核心数据库服务器",
            Category = "Server",
            DepartmentId = deptId,
            OwnerUserId = userId,
            IsActive = true,
            RowVersion = Guid.NewGuid(),
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        });
        await harness.Db.SaveChangesAsync();

        // By default AllowWriteToolsByDefault = false for Expenses and Assets -> only read tools exposed
        var catalog = await harness.Runtime.GetCatalogAsync(userId, "t-biz-cat", CancellationToken.None);
        var expenseAgent = catalog.Agents.Single(a => a.Name == ExpensesAgentToolProvider.AssistantAgentSlug);
        var assetAgent = catalog.Agents.Single(a => a.Name == AssetsAgentToolProvider.AssistantAgentSlug);

        Assert.Contains(expenseAgent.AvailableTools, t => t.Name == "list_expenses");
        Assert.Contains(expenseAgent.AvailableTools, t => t.Name == "get_expense_detail");
        Assert.DoesNotContain(expenseAgent.AvailableTools, t => t.Name == "approve_expense");
        Assert.Contains(assetAgent.AvailableTools, t => t.Name == "list_assets");
        Assert.DoesNotContain(assetAgent.AvailableTools, t => t.Name == "deactivate_asset");

        // Enable write tools for expenses via ModuleAgentPolicyService -> approve_expense appears with HITL required
        await harness.ModuleAgentPolicies.UpdateAsync(
            userId,
            ExpensesAgentToolProvider.ModuleKey,
            new UpdateModuleAgentPolicyRequest(true, true, true, false, true, ExpensesAgentToolProvider.AssistantAgentSlug, [], null),
            "t-biz-write-on",
            CancellationToken.None);

        var catalogAfter = await harness.Runtime.GetCatalogAsync(userId, "t-biz-cat-2", CancellationToken.None);
        var expenseAgentAfter = catalogAfter.Agents.Single(a => a.Name == ExpensesAgentToolProvider.AssistantAgentSlug);
        Assert.Contains(expenseAgentAfter.AvailableTools, t => t.Name == "approve_expense" && t.RequiresApproval);

        // Verify enrichers resolve real entities with live auth
        var authCtx = await harness.AuthScope.GetCurrentUserContextAsync(userId, CancellationToken.None);
        var agentUser = new EnterpriseAgentUserContext(authCtx, "t-biz-enrich");
        var expEnricher = new ExpensesAgentContextEnricher(harness.AuthScope, new ExpenseQueries(harness.Db, harness.AuthScope));
        var expSnippet = await expEnricher.EnrichAsync(new AgentPageContext("expenses", $"/expenses/{expenseId:D}", "ExpenseRequest", expenseId.ToString("D")), agentUser, CancellationToken.None);
        Assert.NotNull(expSnippet);
        Assert.Contains("云主机年度扩容费用", expSnippet!.SummaryMarkdown, StringComparison.Ordinal);

        var astEnricher = new AssetsAgentContextEnricher(harness.AuthScope, new AssetService(harness.Db, harness.AuthScope, new EfDepartmentDirectoryReader(harness.Db), harness.Clock));
        var astSnippet = await astEnricher.EnrichAsync(new AgentPageContext("assets", "/assets", "AssetItem", assetId.ToString("D")), agentUser, CancellationToken.None);
        Assert.NotNull(astSnippet);
        Assert.Contains("AST-2026-001", astSnippet!.SummaryMarkdown, StringComparison.Ordinal);
    }
#endif

    [Fact]
    public async Task ModulePromptConfiguration_SupportsDefaultFallbackOverrideModesAndRuntimeInjection()
    {
        var chatClient = new ScriptedChatClient(_ =>
            [new ChatResponseUpdate(ChatRole.Assistant, "已按模块规范完成响应。")]);
        await using var harness = await AgentTestHarness.CreateAsync(chatClient);
        var adminId = await harness.SeedUserAsync(
            "prompt-admin",
            [AgentsModule.Chat, SystemModule.ModulesRead, SystemModule.ModulesManage, MonitoringModule.Read]);

        var session = await harness.Runtime.CreateSessionAsync(
            adminId,
            new CreateAgentSessionRequest(AgentsModule.OpsTroubleshooterAgentName, "模块提示词测试"),
            "t-prompt-create",
            CancellationToken.None);

        // 1. DefaultPromptGuidance from MonitoringModule.Manifest is injected automatically when monitoring tools are loaded
        var prepared1 = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            session.Id,
            new SendAgentMessageRequest("检查系统状态", RowVersion: session.RowVersion),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared1, "t-prompt-1", CancellationToken.None))
        {
        }

        var instructions1 = chatClient.CapturedOptions[0]?.Instructions ?? string.Empty;
        Assert.Contains("<module_business_rules>", instructions1, StringComparison.Ordinal);
        Assert.Contains("<module_guidance module=\"monitoring\"", instructions1, StringComparison.Ordinal);
        Assert.Contains("监控与告警业务规范", instructions1, StringComparison.Ordinal);

        // 2. Custom PromptInstructions override with template variable rendering
        var customPolicy = await harness.ModuleAgentPolicies.UpdateAsync(
            adminId,
            MonitoringModule.ModuleKey,
            new UpdateModuleAgentPolicyRequest(
                IsAiEnabled: true,
                AllowReadTools: true,
                AllowWriteTools: true,
                ForceApprovalForWriteTools: false,
                EnableCopilotEntry: true,
                DefaultAgentSlug: AgentsModule.OpsTroubleshooterAgentName,
                DisabledToolNames: [],
                RowVersion: null,
                PromptInstructions: "【自定义规范】当前值班人 {{user_name}}，P1 告警必须先输出止损步骤。",
                PromptInjectionMode: ModuleAgentPromptInjectionModes.ActiveContextAndTools),
            "t-prompt-update-1",
            CancellationToken.None);

        Assert.Equal("【自定义规范】当前值班人 {{user_name}}，P1 告警必须先输出止损步骤。", customPolicy.PromptInstructions);
        Assert.Equal(ModuleAgentPromptInjectionModes.ActiveContextAndTools, customPolicy.PromptInjectionMode);
        Assert.NotNull(customPolicy.DefaultPromptGuidance);

        var detail1 = await harness.Runtime.GetSessionDetailAsync(adminId, session.Id, CancellationToken.None);
        var prepared2 = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            session.Id,
            new SendAgentMessageRequest("再查一次", RowVersion: detail1.RowVersion),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared2, "t-prompt-2", CancellationToken.None))
        {
        }

        var instructions2 = chatClient.CapturedOptions[1]?.Instructions ?? string.Empty;
        Assert.Contains("【自定义规范】当前值班人 prompt-admin", instructions2, StringComparison.Ordinal);
        Assert.DoesNotContain("监控与告警业务规范", instructions2, StringComparison.Ordinal);

        // 3. PageContextOnly mode: omitted on unrelated page, injected when PageContext.ModuleKey == "monitoring"
        var pageOnlyPolicy = await harness.ModuleAgentPolicies.UpdateAsync(
            adminId,
            MonitoringModule.ModuleKey,
            new UpdateModuleAgentPolicyRequest(
                true, true, true, false, true, AgentsModule.OpsTroubleshooterAgentName, [],
                RowVersion: customPolicy.RowVersion,
                PromptInstructions: "【仅监控页生效】请输出告警 SLA 倒计时。",
                PromptInjectionMode: ModuleAgentPromptInjectionModes.PageContextOnly),
            "t-prompt-update-2",
            CancellationToken.None);

        var detail2 = await harness.Runtime.GetSessionDetailAsync(adminId, session.Id, CancellationToken.None);
        var prepared3 = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            session.Id,
            new SendAgentMessageRequest(
                "在审计页提问",
                RowVersion: detail2.RowVersion,
                PageContext: new AgentPageContextDto(ModuleKey: "audit", RoutePath: "/audit")),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared3, "t-prompt-3", CancellationToken.None))
        {
        }

        var instructions3 = chatClient.CapturedOptions[2]?.Instructions ?? string.Empty;
        Assert.DoesNotContain("【仅监控页生效】", instructions3, StringComparison.Ordinal);

        var detail3 = await harness.Runtime.GetSessionDetailAsync(adminId, session.Id, CancellationToken.None);
        var prepared4 = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            session.Id,
            new SendAgentMessageRequest(
                "在监控页提问",
                RowVersion: detail3.RowVersion,
                PageContext: new AgentPageContextDto(ModuleKey: "monitoring", RoutePath: "/operations/monitoring")),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared4, "t-prompt-4", CancellationToken.None))
        {
        }

        var instructions4 = chatClient.CapturedOptions[3]?.Instructions ?? string.Empty;
        Assert.Contains("【仅监控页生效】", instructions4, StringComparison.Ordinal);

        // 4. Disabled mode suppresses injection while preserving draft text in DB
        var disabledPolicy = await harness.ModuleAgentPolicies.UpdateAsync(
            adminId,
            MonitoringModule.ModuleKey,
            new UpdateModuleAgentPolicyRequest(
                true, true, true, false, true, AgentsModule.OpsTroubleshooterAgentName, [],
                RowVersion: pageOnlyPolicy.RowVersion,
                PromptInstructions: "【仅监控页生效】请输出告警 SLA 倒计时。",
                PromptInjectionMode: ModuleAgentPromptInjectionModes.Disabled),
            "t-prompt-update-3",
            CancellationToken.None);
        Assert.Equal("【仅监控页生效】请输出告警 SLA 倒计时。", disabledPolicy.PromptInstructions);

        var detail4 = await harness.Runtime.GetSessionDetailAsync(adminId, session.Id, CancellationToken.None);
        var prepared5 = await harness.Runtime.PrepareMessageRunAsync(
            adminId,
            session.Id,
            new SendAgentMessageRequest(
                "禁用后再次在监控页提问",
                RowVersion: detail4.RowVersion,
                PageContext: new AgentPageContextDto(ModuleKey: "monitoring", RoutePath: "/operations/monitoring")),
            CancellationToken.None);
        await foreach (var _ in harness.Runtime.ExecutePreparedRunStreamingAsync(prepared5, "t-prompt-5", CancellationToken.None))
        {
        }

        var instructions5 = chatClient.CapturedOptions[4]?.Instructions ?? string.Empty;
        Assert.DoesNotContain("【仅监控页生效】", instructions5, StringComparison.Ordinal);

        // 5. Validation rejects unsupported injection mode
        await Assert.ThrowsAsync<ApiException>(() => harness.ModuleAgentPolicies.UpdateAsync(
            adminId,
            MonitoringModule.ModuleKey,
            new UpdateModuleAgentPolicyRequest(
                true, true, true, false, true, null, [],
                RowVersion: disabledPolicy.RowVersion,
                PromptInstructions: "test",
                PromptInjectionMode: "InvalidMode"),
            "t-prompt-invalid",
            CancellationToken.None));
    }

    private sealed class FakeModuleStateProvider : IModuleStateProvider
    {
        private readonly Dictionary<string, ModuleRuntimeStatus> _statuses =
            ModuleCatalog.All.ToDictionary(m => m.Key, _ => ModuleRuntimeStatus.Enabled, StringComparer.Ordinal);

        public void SetStatus(string moduleKey, ModuleRuntimeStatus status) => _statuses[moduleKey] = status;

        public Task<ModuleRuntimeStatus> GetStatusAsync(string moduleKey, CancellationToken ct) =>
            Task.FromResult(_statuses.TryGetValue(moduleKey, out var status) ? status : ModuleRuntimeStatus.Disabled);

        public Task<IReadOnlyDictionary<string, ModuleRuntimeStatus>> GetAllStatusesAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, ModuleRuntimeStatus>>(new Dictionary<string, ModuleRuntimeStatus>(_statuses, StringComparer.Ordinal));

        public Task<IReadOnlyDictionary<string, ModuleRuntimeSnapshot>> GetAllRuntimeSnapshotsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, ModuleRuntimeSnapshot>>(
                _statuses.ToDictionary(kv => kv.Key, kv => new ModuleRuntimeSnapshot(kv.Value, kv.Value), StringComparer.Ordinal));

        public Task<bool> IsEnabledAsync(string moduleKey, CancellationToken ct) =>
            Task.FromResult(_statuses.TryGetValue(moduleKey, out var status) && status == ModuleRuntimeStatus.Enabled);
    }

    private sealed class InMemoryDbModuleAgentPolicyProvider(AppDbContext db) : IModuleAgentPolicyProvider
    {
        private static readonly Dictionary<string, ModuleManifest> ManifestsByKey =
            ModuleCatalog.All.ToDictionary(m => m.Key, StringComparer.Ordinal);

        public async Task<ModuleAgentPolicySnapshot> GetPolicyAsync(string moduleKey, CancellationToken ct)
        {
            var all = await GetAllPoliciesAsync(ct);
            return all.TryGetValue(moduleKey, out var snapshot)
                ? snapshot
                : ModuleAgentPolicyProvider.BuildDefaultSnapshot(moduleKey, ManifestsByKey.GetValueOrDefault(moduleKey));
        }

        public async Task<IReadOnlyDictionary<string, ModuleAgentPolicySnapshot>> GetAllPoliciesAsync(CancellationToken ct)
        {
            var rows = await db.ModuleAgentPolicies.AsNoTracking()
                .ToDictionaryAsync(x => x.ModuleKey, StringComparer.Ordinal, ct);

            var result = new Dictionary<string, ModuleAgentPolicySnapshot>(ModuleCatalog.All.Count, StringComparer.Ordinal);
            foreach (var manifest in ModuleCatalog.All)
            {
                if (rows.TryGetValue(manifest.Key, out var row))
                {
                    result[manifest.Key] = new ModuleAgentPolicySnapshot(
                        row.ModuleKey,
                        row.IsAiEnabled,
                        row.AllowReadTools,
                        row.AllowWriteTools,
                        row.ForceApprovalForWriteTools,
                        row.EnableCopilotEntry,
                        string.IsNullOrWhiteSpace(row.DefaultAgentSlug) ? null : row.DefaultAgentSlug.Trim(),
                        ModuleAgentPolicyProvider.ParseDisabledToolNames(row.DisabledToolNamesJson),
                        true,
                        row.UpdatedByName,
                        row.UpdatedAtUtc,
                        row.RowVersion.ToString("D"),
                        string.IsNullOrWhiteSpace(row.PromptInstructions) ? null : row.PromptInstructions.Trim(),
                        ModuleAgentPolicyProvider.NormalizeInjectionMode(row.PromptInjectionMode));
                }
                else
                {
                    result[manifest.Key] = ModuleAgentPolicyProvider.BuildDefaultSnapshot(manifest.Key, manifest);
                }
            }

            return result;
        }

        public async Task<ModuleAgentToolDecision> EvaluateToolAccessAsync(string moduleKey, string toolName, bool isWriteOperation, CancellationToken ct)
        {
            var policy = await GetPolicyAsync(moduleKey, ct);
            return ModuleAgentPolicyProvider.EvaluateToolAccess(policy, toolName, isWriteOperation);
        }
    }

    private static string ReorderKeysLikePostgresJsonb(string json)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var buffer = new System.Buffers.ArrayBufferWriter<byte>();
        using (var writer = new System.Text.Json.Utf8JsonWriter(buffer))
        {
            WriteJsonbOrder(doc.RootElement, writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteJsonbOrder(System.Text.Json.JsonElement element, System.Text.Json.Utf8JsonWriter writer)
    {
        switch (element.ValueKind)
        {
            case System.Text.Json.JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var prop in element.EnumerateObject()
                             .OrderBy(p => p.Name.Length)
                             .ThenBy(p => p.Name, StringComparer.Ordinal))
                {
                    writer.WritePropertyName(prop.Name);
                    WriteJsonbOrder(prop.Value, writer);
                }

                writer.WriteEndObject();
                break;

            case System.Text.Json.JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteJsonbOrder(item, writer);
                }

                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    private sealed class InMemoryFileStorage : IFileStorage
    {
        private readonly Dictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);
        public long MaxUploadSizeBytes => 10 * 1024 * 1024;
        public string CreateKey(string extension) => $"mem/{Guid.CreateVersion7():N}{extension}";
        public async Task WriteAsync(string storageKey, Stream content, CancellationToken ct)
        {
            using var ms = new MemoryStream();
            await content.CopyToAsync(ms, ct);
            _blobs[storageKey] = ms.ToArray();
        }
        public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct) =>
            Task.FromResult<Stream?>(_blobs.TryGetValue(storageKey, out var data) ? new MemoryStream(data, writable: false) : null);
        public Task DeleteAsync(string storageKey, CancellationToken ct)
        {
            _blobs.Remove(storageKey);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeBackgroundJobClient : Hangfire.IBackgroundJobClient
    {
        public string Create(Hangfire.Common.Job job, Hangfire.States.IState state) => Guid.NewGuid().ToString("N");
        public bool ChangeState(string jobId, Hangfire.States.IState state, string expectedState) => true;
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class FakeMcpClientConnector(IReadOnlyList<AIFunction>? tools = null) : IMcpClientConnector
    {
        public Task<McpServerConnection> ConnectAndListToolsAsync(McpServerConnectionSpec spec, CancellationToken ct) =>
            Task.FromResult(new McpServerConnection(null, null, tools ?? []));
    }

    private sealed class StubHttpClientFactory(Func<HttpRequestMessage, HttpResponseMessage>? responder) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(new StubHttpMessageHandler(responder ?? (_ => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound))));
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(responder(request));
    }

    private sealed class FakeChatClientFactory(IChatClient client) : IAgentChatClientFactory
    {
        public List<AgentClientDescriptor> ResolvedDescriptors { get; } = [];

        public AgentClientResolution Resolve(string? modelOverride = null) =>
            new(true, AgentProviders.OpenAICompatible, modelOverride ?? "fake-model", "localhost", null, client);

        public AgentClientResolution Resolve(AgentClientDescriptor descriptor)
        {
            ResolvedDescriptors.Add(descriptor);
            var host = Uri.TryCreate(descriptor.Endpoint, UriKind.Absolute, out var uri)
                ? uri.Host
                : "api.openai.com";
            return new(true, descriptor.Provider, descriptor.Model, host, null, client);
        }
    }

    private sealed class FakeHealthCheckService : HealthCheckService
    {
        public override Task<HealthReport> CheckHealthAsync(
            Func<HealthCheckRegistration, bool>? predicate,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new HealthReport(new Dictionary<string, HealthReportEntry>(), HealthStatus.Healthy, TimeSpan.FromMilliseconds(1)));
    }

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Development;
        public string ApplicationName { get; set; } = "EnterpriseAdmin.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }

    private sealed class FakeCacheBackendDiagnostics : ICacheBackendDiagnostics
    {
        public CacheBackendStats GetStats() =>
            new("InMemory", false, 128, 5, 0, 0, 10, 2, 1, 0);

        public ValueTask CompactAsync(CancellationToken ct = default) => ValueTask.CompletedTask;
    }

    private sealed class FakeAppCache : IAppCache
    {
        public ValueTask<T> GetOrCreateAsync<T>(
            string regionKey,
            string key,
            Func<CancellationToken, ValueTask<T>> factory,
            IReadOnlyCollection<string>? tags = null,
            TimeSpan? expiration = null,
            CancellationToken ct = default) =>
            factory(ct);

        public ValueTask RemoveAsync(string regionKey, string key, CancellationToken ct = default) =>
            ValueTask.CompletedTask;

        public ValueTask RemoveByTagAsync(string regionKey, string tag, CancellationToken ct = default) =>
            ValueTask.CompletedTask;

        public ValueTask RemoveByTagsAsync(string regionKey, IReadOnlyCollection<string> tags, CancellationToken ct = default) =>
            ValueTask.CompletedTask;

        public TimeSpan ResolveExpiration(string regionKey, TimeSpan? overrideExpiration = null) =>
            overrideExpiration ?? TimeSpan.FromMinutes(5);
    }

    private sealed class ScriptedChatClient(Func<IReadOnlyList<ChatMessage>, IReadOnlyList<ChatResponseUpdate>> responder) : IChatClient
    {
        public ChatClientMetadata Metadata { get; } = new("Scripted");

        public List<ChatOptions?> CapturedOptions { get; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            CapturedOptions.Add(options?.Clone());
            var updates = responder(messages.ToList());
            return Task.FromResult(updates.ToChatResponse());
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            CapturedOptions.Add(options?.Clone());
            foreach (var update in responder(messages.ToList()))
            {
                await Task.Yield();
                yield return update;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

        public void Dispose()
        {
        }
    }

    private sealed class AgentTestHarness : IAsyncDisposable
    {
        public required AppDbContext Db { get; init; }
        public required ServiceProvider Provider { get; init; }
        public required AppMetrics Metrics { get; init; }
        public required SystemSettingValidator Settings { get; init; }
        public required ISystemSettingsReader SettingsReader { get; init; }
        public required FakeTimeProvider Clock { get; init; }
        public required AuthorizationScopeService AuthScope { get; init; }
        public required FakeChatClientFactory ChatFactory { get; init; }
        public required AgentProviderService Providers { get; init; }
        public required AgentMcpServerService McpServers { get; init; }
        public required AgentSkillService Skills { get; init; }
        public required AgentDefinitionService Definitions { get; init; }
        public required AgentUsageService Usage { get; init; }
        public required AgentAlertDiagnosisService Diagnoses { get; init; }
        public required AgentOpsDigestService Digests { get; init; }
        public required MonitoringAgentTools MonitoringTools { get; init; }
        public required LoggingAgentTools AuditTools { get; init; }
        public required SystemAgentTools SystemTools { get; init; }
        public required FakeModuleStateProvider ModuleStates { get; init; }
        public required ModuleAgentPolicyService ModuleAgentPolicies { get; init; }
        public required InMemoryDbModuleAgentPolicyProvider ModuleAgentPolicyProvider { get; init; }
        public required AgentBackgroundRunner BackgroundRunner { get; init; }
        public required AgentRuntimeService Runtime { get; init; }

        public static Task<AgentTestHarness> CreateAsync(
            IChatClient chatClient,
            IMcpClientConnector? mcpConnector = null,
            Func<HttpRequestMessage, HttpResponseMessage>? httpResponder = null,
            IFileStorage? fileStorage = null,
            string? skillsDirectory = null)
        {
            var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
            var dbName = $"AgentsUnitTest_{Guid.NewGuid():N}";
            var dbOptions = new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(dbName)
                .Options;
            var db = new AppDbContext(dbOptions);

            var services = new ServiceCollection();
            var settingsValidator = new SystemSettingValidator(
            [
                new SettingDefinition(
                    AgentsModule.SettingMaxToolRounds,
                    "8",
                    "integer",
                    "Max rounds",
                    v => v,
                    "Invalid",
                    AgentsModule.SettingGroup,
                    ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(
                    AgentsModule.SettingRequireApprovalForWriteTools,
                    "true",
                    "boolean",
                    "Require HITL",
                    v => v,
                    "Invalid",
                    AgentsModule.SettingGroup,
                    ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(
                    AgentsModule.SettingContextCompactionEnabled,
                    "true",
                    "boolean",
                    "Compaction",
                    v => v,
                    "Invalid",
                    AgentsModule.SettingGroup,
                    ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(
                    AgentsModule.SettingCompactionTokenBudget,
                    "12000",
                    "integer",
                    "Budget",
                    v => v,
                    "Invalid",
                    AgentsModule.SettingGroup,
                    ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(
                    AgentsModule.SettingAutoDiagnoseAlerts,
                    "true",
                    "boolean",
                    "Auto diag",
                    v => v,
                    "Invalid",
                    AgentsModule.SettingGroup,
                    ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(
                    AgentsModule.SettingOutputRedactionEnabled,
                    "true",
                    "boolean",
                    "Output redaction",
                    v => v,
                    "Invalid",
                    AgentsModule.SettingGroup,
                    ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(
                    AgentsModule.SettingDailyUserTokenBudget,
                    "0",
                    "integer",
                    "Daily user token budget",
                    v => v,
                    "Invalid",
                    AgentsModule.SettingGroup,
                    ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(
                    AgentsModule.SettingDailyGlobalTokenBudget,
                    "0",
                    "integer",
                    "Daily global token budget",
                    v => v,
                    "Invalid",
                    AgentsModule.SettingGroup,
                    ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(
                    MonitoringModule.SettingSampleStaleSeconds,
                    "180",
                    "integer",
                    "Stale",
                    v => v,
                    "Invalid",
                    MonitoringModule.SettingGroup,
                    ModuleKey: MonitoringModule.ModuleKey),
                new SettingDefinition(
                    MonitoringModule.SettingHttpWindowSeconds,
                    "300",
                    "integer",
                    "Window",
                    v => v,
                    "Invalid",
                    MonitoringModule.SettingGroup,
                    ModuleKey: MonitoringModule.ModuleKey),
                new SettingDefinition(
                    MonitoringModule.SettingLowTrafficMinSamples,
                    "20",
                    "integer",
                    "MinSamples",
                    v => v,
                    "Invalid",
                    MonitoringModule.SettingGroup,
                    ModuleKey: MonitoringModule.ModuleKey),
            ]);

            var sp = services.BuildServiceProvider();
            var settingsReader = new EfSystemSettingsReader(db, settingsValidator);
            var authScope = new AuthorizationScopeService(db);
            var snapshotStore = new MonitoringSnapshotStore();
            var runtimeHttpStore = new RuntimeHttpMetricsStore(clock);
            var appMetrics = new AppMetrics();
            var hostEnvironment = new FakeHostEnvironment();
            var alertEvaluator = new MonitoringAlertEvaluator(
                db,
                snapshotStore,
                runtimeHttpStore,
                NullLogger<MonitoringAlertEvaluator>.Instance);
            var sampler = new MonitoringSamplerService(
                db,
                new FakeHealthCheckService(),
                runtimeHttpStore,
                snapshotStore,
                settingsReader,
                appMetrics,
                Options.Create(new StorageOptions()),
                Options.Create(new HangfireOptions { EnableServer = false }),
                hostEnvironment,
                clock,
                NullLogger<MonitoringSamplerService>.Instance,
                alertEvaluator,
                new EfFileStorageStatisticsReader(db));
            var monitoring = new MonitoringQueryAndAlertService(
                db,
                new FakeHealthCheckService(),
                snapshotStore,
                sampler,
                settingsReader,
                new EfUserDirectoryReader(db),
                Options.Create(new ObservabilityOptions()),
                Options.Create(new StorageOptions()),
                Options.Create(new HangfireOptions { EnableServer = false }),
                hostEnvironment,
                clock);
            var correlationService = new LogCorrelationService(db, authScope, [], clock);
            var cacheService = new CacheManagementService(
                authScope,
                new CacheRegionRegistry([]),
                new FakeCacheBackendDiagnostics(),
                new CacheTelemetryTracker(),
                new FakeAppCache(),
                sp,
                clock);
            var moduleStates = new FakeModuleStateProvider();
            var moduleAgentPolicyProvider = new InMemoryDbModuleAgentPolicyProvider(db);
            var moduleStateService = new ModuleStateService(
                db,
                authScope,
                Options.Create(new ModulesOptions()),
                timeProvider: clock,
                agentPolicyProvider: moduleAgentPolicyProvider);

            var monitoringTools = new MonitoringAgentTools(authScope, monitoring);
            var auditTools = new LoggingAgentTools(db, authScope, correlationService, clock);
            var systemTools = new SystemAgentTools(authScope, cacheService, moduleStateService);
            var jobsTools = new JobsAgentTools(db, authScope);
            var announcementsTools = new AnnouncementsAgentTools(authScope);
            var permissionsTools = new PermissionsAgentTools(db, authScope);
            var organizationTools = new OrganizationAgentTools(db, authScope);

            var catalogProviders = new List<IAgentToolCatalogProvider>
            {
                new MonitoringAgentToolProvider(monitoringTools),
                new LoggingAgentToolProvider(auditTools),
                new SystemAgentToolProvider(systemTools),
                new JobsAgentToolProvider(jobsTools),
                new AnnouncementsAgentToolProvider(announcementsTools),
                new PermissionsAgentToolProvider(permissionsTools),
                new OrganizationAgentToolProvider(organizationTools)
            };
            var contextEnrichers = new List<IAgentContextEnricher>
            {
                new MonitoringAgentContextEnricher(authScope, monitoring),
                new LoggingAgentContextEnricher(db, authScope)
            };

            var agentRegistrations = new List<AgentRegistration>
            {
                new(
                    new AgentDefinition(
                        AgentsModule.OpsTroubleshooterAgentName,
                        "系统运维排查助手",
                        "Ops agent",
                        "You are an ops troubleshooter.",
                        null,
                        ["Check health"],
                        Icon: "RobotOutlined",
                        Category: "operations",
                        DefaultAllowedTools:
                        [
                            "get_operational_overview",
                            "list_alerts",
                            "get_alert_detail",
                            "search_audit_events",
                            "lookup_audit_trace",
                            "get_cache_overview",
                            "preview_cache_region",
                            "list_module_states",
                            "list_recent_jobs",
                            "list_recurring_tasks",
                            "acknowledge_alert",
                            "evict_cache_target",
                            "trigger_recurring_task",
                            "create_announcement_draft"
                        ]),
                    new AgentCapabilities(
                        AllowMcpTools: true,
                        AllowHistoricalKnowledgeRag: true,
                        AllowDatabaseSkills: true,
                        AllowTodoTracking: true,
                        AllowContextCompaction: true),
                    AgentsModule.ModuleKey),
                new(
                    new AgentDefinition(
                        AgentsModule.AuditComplianceAgentName,
                        "审计合规分析助手",
                        "Audit analyst",
                        "You are an audit compliance analyst.",
                        null,
                        ["Check audit logs"],
                        Icon: "SafetyCertificateOutlined",
                        Category: "compliance",
                        DefaultAllowedTools:
                        [
                            "search_audit_events",
                            "lookup_audit_trace",
                            "list_roles_summary",
                            "list_users_compliance_summary"
                        ]),
                    new AgentCapabilities(
                        AllowMcpTools: false,
                        AllowHistoricalKnowledgeRag: false,
                        AllowDatabaseSkills: true,
                        AllowTodoTracking: true,
                        AllowContextCompaction: true),
                    AgentsModule.ModuleKey)
            };

#if INCLUDE_EXAMPLE_MODULES
            var expenseQueries = new ExpenseQueries(db, authScope);
            var expenseService = new ExpenseService(db, authScope, new NotificationWriter(db, []), new StubIntegrationEventBus(), clock);
            var expensesTools = new ExpensesAgentTools(authScope, expenseQueries, expenseService);
            var assetService = new AssetService(db, authScope, new EfDepartmentDirectoryReader(db), clock);
            var assetsTools = new AssetsAgentTools(authScope, assetService);
            catalogProviders.Add(new ExpensesAgentToolProvider(expensesTools));
            catalogProviders.Add(new AssetsAgentToolProvider(assetsTools));
            contextEnrichers.Add(new ExpensesAgentContextEnricher(authScope, expenseQueries));
            contextEnrichers.Add(new AssetsAgentContextEnricher(authScope, assetService));
            agentRegistrations.Add(new AgentRegistration(
                new AgentDefinition(
                    ExpensesAgentToolProvider.AssistantAgentSlug,
                    "费用合规与审批助手",
                    "Expenses assistant",
                    "You are an expense assistant.",
                    null,
                    ["Check expenses"],
                    Icon: "FileTextOutlined",
                    Category: "expenses",
                    RequiredPermission: ExpensesModule.Read,
                    DefaultAllowedTools: ["list_expenses", "get_expense_detail", "approve_expense"]),
                new AgentCapabilities(AllowMcpTools: false, AllowHistoricalKnowledgeRag: false),
                ExpensesAgentToolProvider.ModuleKey));
            agentRegistrations.Add(new AgentRegistration(
                new AgentDefinition(
                    AssetsAgentToolProvider.AssistantAgentSlug,
                    "资产台账盘点助手",
                    "Assets assistant",
                    "You are an asset assistant.",
                    null,
                    ["Check assets"],
                    Icon: "DatabaseOutlined",
                    Category: "assets",
                    RequiredPermission: AssetsModule.Read,
                    DefaultAllowedTools: ["list_assets", "get_asset_detail", "deactivate_asset"]),
                new AgentCapabilities(AllowMcpTools: false, AllowHistoricalKnowledgeRag: false),
                AssetsAgentToolProvider.ModuleKey));
#endif

            var moduleAgentPolicyService = new ModuleAgentPolicyService(
                db,
                authScope,
                moduleStates,
                agentRegistrations,
                clock);
            var agentOptions = new StaticOptionsMonitor<AgentProviderOptions>(new AgentProviderOptions
            {
                Enabled = true,
                RequireApprovalForWriteTools = true,
                MaxToolRounds = 6,
                SkillsDirectory = skillsDirectory
            });
            var dataProtection = new EphemeralDataProtectionProvider();
            var chatFactory = new FakeChatClientFactory(chatClient);
            var providerService = new AgentProviderService(
                db,
                authScope,
                chatFactory,
                new StubHttpClientFactory(httpResponder),
                dataProtection,
                agentOptions,
                NullLogger<AgentProviderService>.Instance,
                clock);
            var mcpService = new AgentMcpServerService(
                db,
                authScope,
                mcpConnector ?? new FakeMcpClientConnector(),
                dataProtection,
                agentOptions,
                NullLogger<AgentMcpServerService>.Instance,
                clock);
            var skillService = new AgentSkillService(db, authScope, clock);
            var usageService = new AgentUsageService(db, authScope, clock, settingsReader, agentOptions);
            var inbox = new NotificationWriter(db, []);
            var fakeJobs = new FakeBackgroundJobClient();
            var diagnosisService = new AgentAlertDiagnosisService(
                db,
                authScope,
                inbox,
                monitoring,
                providerService,
                settingsReader,
                agentOptions,
                NullLoggerFactory.Instance,
                sp,
                clock,
                hangfire: fakeJobs,
                moduleStates: moduleStates,
                skillService: skillService,
                usageService: usageService,
                opsLogReader: auditTools);
            var digestService = new AgentOpsDigestService(
                db,
                authScope,
                inbox,
                providerService,
                usageService,
                monitoring,
                fakeJobs,
                settingsReader,
                agentOptions,
                NullLoggerFactory.Instance,
                sp,
                clock,
                moduleStates: moduleStates,
                opsLogReader: auditTools);
            var definitionService = new AgentDefinitionService(
                db,
                authScope,
                providerService,
                agentRegistrations,
                catalogProviders,
                clock,
                moduleStates: moduleStates,
                moduleAgentPolicies: moduleAgentPolicyProvider);
            var backgroundRunner = new AgentBackgroundRunner(
                authScope,
                providerService,
                usageService,
                catalogProviders,
                settingsReader,
                agentOptions,
                NullLoggerFactory.Instance,
                sp,
                clock,
                moduleStates: moduleStates,
                moduleAgentPolicies: moduleAgentPolicyProvider);
            var runtime = new AgentRuntimeService(
                db,
                authScope,
                providerService,
                mcpService,
                agentRegistrations,
                [],
                settingsReader,
                agentOptions,
                NullLoggerFactory.Instance,
                sp,
                clock,
                skillService: skillService,
                usageService: usageService,
                moduleStates: moduleStates,
                fileStorage: fileStorage,
                definitionService: definitionService,
                toolCatalogProviders: catalogProviders,
                moduleAgentPolicies: moduleAgentPolicyProvider,
                contextEnrichers: contextEnrichers);

            return Task.FromResult(new AgentTestHarness
            {
                Db = db,
                Provider = sp,
                Metrics = appMetrics,
                Settings = settingsValidator,
                SettingsReader = settingsReader,
                Clock = clock,
                AuthScope = authScope,
                ChatFactory = chatFactory,
                Providers = providerService,
                McpServers = mcpService,
                Skills = skillService,
                Definitions = definitionService,
                Usage = usageService,
                Diagnoses = diagnosisService,
                Digests = digestService,
                MonitoringTools = monitoringTools,
                AuditTools = auditTools,
                SystemTools = systemTools,
                ModuleStates = moduleStates,
                ModuleAgentPolicies = moduleAgentPolicyService,
                ModuleAgentPolicyProvider = moduleAgentPolicyProvider,
                BackgroundRunner = backgroundRunner,
                Runtime = runtime
            });
        }

        public async Task<Guid> SeedUserAsync(string userName, IReadOnlyList<string> permissions)
        {
            var roleId = Guid.CreateVersion7();
            var userId = Guid.CreateVersion7();
            var roleName = $"Role_{userName}";

            Db.Roles.Add(new ApplicationRole
            {
                Id = roleId,
                Name = roleName,
                NormalizedName = roleName.ToUpperInvariant(),
                PermissionGrants = permissions.Select(p => new RolePermissionGrant
                {
                    Id = Guid.CreateVersion7(),
                    RoleId = roleId,
                    PermissionCode = p,
                    ScopeType = DataScopeType.Company
                }).ToList()
            });

            Db.Users.Add(new ApplicationUser
            {
                Id = userId,
                UserName = userName,
                NormalizedUserName = userName.ToUpperInvariant(),
                Email = $"{userName}@example.local",
                NormalizedEmail = $"{userName}@example.local".ToUpperInvariant(),
                DisplayName = userName,
                IsActive = true,
                SecurityStamp = Guid.NewGuid().ToString("N")
            });

            Db.UserRoles.Add(new IdentityUserRole<Guid>
            {
                UserId = userId,
                RoleId = roleId
            });

            await Db.SaveChangesAsync();
            return userId;
        }

        public async ValueTask DisposeAsync()
        {
            Metrics.Dispose();
            await Db.DisposeAsync();
            await Provider.DisposeAsync();
        }
    }
}
