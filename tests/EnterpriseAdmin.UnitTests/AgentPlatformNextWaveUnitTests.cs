using System.Runtime.CompilerServices;
using EnterpriseAdmin.Agents.Clients;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Context;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Agents.Tools;
using EnterpriseAdmin.Agents.Workflows;
using EnterpriseAdmin.Api.Modules.Agents.Services;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Workflows;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.UnitTests;

public sealed class AgentPlatformNextWaveUnitTests
{
    [Fact]
    public void MultiProtocolClientFactory_ResolvesAnthropicAndGoogleGemini_AndEmbeddings()
    {
        var opts = new StaticOptionsMonitor<AgentProviderOptions>(new AgentProviderOptions
        {
            Enabled = true,
            Provider = AgentProviders.OpenAI,
            Model = "gpt-4.1-mini",
            ApiKey = "sk-test-123"
        });
        var config = new ConfigurationBuilder().Build();
        var factory = new OpenAICompatibleAgentChatClientFactory(opts, config);

        // Anthropic native protocol
        var anthropic = factory.Resolve(new AgentClientDescriptor(
            Provider: AgentProviders.Anthropic,
            Model: "claude-sonnet-4-5",
            Endpoint: "https://api.anthropic.com",
            ApiKey: "sk-ant-test"));
        Assert.True(anthropic.IsReady);
        Assert.Equal(AgentProviders.Anthropic, anthropic.Provider);
        Assert.NotNull(anthropic.ChatClient);

        // Anthropic does not expose native embeddings -> returns clean unconfigured reason
        var anthropicEmb = factory.ResolveEmbedding(new AgentClientDescriptor(
            Provider: AgentProviders.Anthropic,
            Model: "claude-sonnet-4-5",
            Endpoint: "https://api.anthropic.com",
            ApiKey: "sk-ant-test"));
        Assert.False(anthropicEmb.IsReady);
        Assert.Equal("AGENT_EMBEDDING_NOT_SUPPORTED", anthropicEmb.UnconfiguredReason);

        // Google Gemini native chat + native embedding
        var gemini = factory.Resolve(new AgentClientDescriptor(
            Provider: AgentProviders.GoogleGemini,
            Model: "gemini-2.5-flash",
            Endpoint: null,
            ApiKey: "AIza-test-key"));
        Assert.True(gemini.IsReady);
        Assert.Equal(AgentProviders.GoogleGemini, gemini.Provider);
        Assert.NotNull(gemini.ChatClient);

        var geminiEmb = factory.ResolveEmbedding(new AgentClientDescriptor(
            Provider: AgentProviders.GoogleGemini,
            Model: "gemini-embedding-001",
            Endpoint: null,
            ApiKey: "AIza-test-key"), dimensions: 768);
        Assert.True(geminiEmb.IsReady);
        Assert.Equal(AgentProviders.GoogleGemini, geminiEmb.Provider);
        Assert.NotNull(geminiEmb.EmbeddingGenerator);
    }

    [Fact]
    public async Task PostgresVectorKnowledgeStore_RejectsSameDatabaseAsMainAppDb()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Port=5432;Database=enterprise_admin_dev;Username=postgres;Password=postgres",
                ["ConnectionStrings:AgentVectorDb"] = "Host=localhost;Port=5432;Database=enterprise_admin_dev;Username=postgres;Password=postgres"
            })
            .Build();

        await using var store = new PostgresVectorKnowledgeStore(
            config,
            new StubHostEnvironment("Development"),
            NullLogger<PostgresVectorKnowledgeStore>.Instance);

        var status = await store.GetStatusAsync(forceRefresh: true, CancellationToken.None);
        Assert.True(status.IsConfigured);
        Assert.False(status.IsPhysicallyIsolated);
        Assert.False(status.IsConnected);
        Assert.Equal("AGENT_KB_VECTOR_DB_NOT_ISOLATED", status.ErrorCode);
    }

    [Fact]
    public async Task InMemoryVectorKnowledgeStore_HybridRrfAndChunking_RanksBestMatchFirst()
    {
        var longText = string.Join("\n\n", Enumerable.Range(1, 8).Select(i =>
            $"Paragraph {i}: PostgreSQL connection pool exhaustion remediation runbook step {i} with detailed latency metrics."));
        var chunks = AgentKnowledgeService.ChunkText(longText, chunkSize: 180, chunkOverlap: 30);
        Assert.True(chunks.Count >= 3);

        var store = new InMemoryVectorKnowledgeStore();
        var colId = Guid.NewGuid();
        var now = DateTime.UtcNow;
        await store.CreateCollectionAsync(new VectorKnowledgeCollectionRecord(
            Id: colId,
            Slug: "ops-runbooks",
            Name: "Ops Runbooks",
            Description: "Operations runbooks",
            EmbeddingProviderId: null,
            EmbeddingModel: "text-embedding-3-small",
            VectorDimensions: 3,
            ChunkSize: 800,
            ChunkOverlap: 120,
            RequiredPermission: null,
            DocumentCount: 0,
            ChunkCount: 0,
            IsEnabled: true,
            CreatedAtUtc: now,
            UpdatedAtUtc: now), CancellationToken.None);

        var docId = Guid.NewGuid();
        await store.UpsertDocumentWithChunksAsync(
            new VectorKnowledgeDocumentRecord(
                Id: docId,
                CollectionId: colId,
                Title: "Redis Cache Eviction SOP",
                SourceType: "markdown",
                SourceUri: "sop://redis-eviction",
                ContentHash: "hash-1",
                Status: "Ready",
                ChunkCount: 2,
                ErrorMessage: null,
                CreatedAtUtc: now,
                UpdatedAtUtc: now),
            [
                new VectorKnowledgeChunkRecord(
                    Id: Guid.NewGuid(),
                    CollectionId: colId,
                    DocumentId: docId,
                    ChunkIndex: 0,
                    Content: "Redis auth cache eviction requires checking active session volume first.",
                    TokenCount: 16,
                    MetadataJson: "{}",
                    EmbeddingValues: [1.0f, 0.0f, 0.0f]),
                new VectorKnowledgeChunkRecord(
                    Id: Guid.NewGuid(),
                    CollectionId: colId,
                    DocumentId: docId,
                    ChunkIndex: 1,
                    Content: "Unrelated quarterly finance invoice archiving policy.",
                    TokenCount: 12,
                    MetadataJson: "{}",
                    EmbeddingValues: [0.0f, 1.0f, 0.0f])
            ],
            CancellationToken.None);

        var hits = await store.HybridSearchAsync(
            [colId],
            queryText: "Redis auth cache eviction",
            queryEmbedding: [0.98f, 0.02f, 0.0f],
            topK: 5,
            CancellationToken.None);

        Assert.NotEmpty(hits);
        Assert.Contains("Redis auth cache eviction", hits[0].Content, StringComparison.Ordinal);
        Assert.NotNull(hits[0].VectorSimilarity);
        Assert.NotNull(hits[0].KeywordScore);
        Assert.True(hits[0].RrfScore > 0);
    }

    [Fact]
    public async Task EnterpriseGuardrailEvaluator_EvaluatesJsonAssertions_ShadowAudit_AndTextRedaction()
    {
        var recordedHits = new List<GuardrailHitEvent>();
        var rules = new List<GuardrailRuleSpec>
        {
            new(
                Id: Guid.NewGuid(),
                Name: "Shadow observe high amount",
                Phase: "PreToolCall",
                TargetAgentSlug: null,
                ToolNamePattern: "approve_*",
                Condition: new GuardrailConditionSpec(
                    MatchMode: "all",
                    TextRegex: null,
                    Keywords: [],
                    ArgumentAssertions: [new GuardrailArgumentAssertionSpec("amount", ">", "5000")]),
                Verdict: "Deny",
                EnforcementMode: "AuditOnly",
                MessageTemplate: "Shadow hit",
                Priority: 10),
            new(
                Id: Guid.NewGuid(),
                Name: "Auto approve safe cache region",
                Phase: "PreToolCall",
                TargetAgentSlug: "ops-troubleshooter",
                ToolNamePattern: "evict_cache_region",
                Condition: new GuardrailConditionSpec(
                    MatchMode: "all",
                    TextRegex: null,
                    Keywords: [],
                    ArgumentAssertions: [new GuardrailArgumentAssertionSpec("region", "==", "dashboard")]),
                Verdict: "AutoApprove",
                EnforcementMode: "Enforce",
                MessageTemplate: null,
                Priority: 20),
            new(
                Id: Guid.NewGuid(),
                Name: "Deny destructive DDL",
                Phase: "PreModelCall",
                TargetAgentSlug: null,
                ToolNamePattern: null,
                Condition: new GuardrailConditionSpec(
                    MatchMode: "any",
                    TextRegex: "(?i)drop\\s+database",
                    Keywords: ["truncate table"],
                    ArgumentAssertions: []),
                Verdict: "Deny",
                EnforcementMode: "Enforce",
                MessageTemplate: "Blocked destructive SQL",
                Priority: 5),
            new(
                Id: Guid.NewGuid(),
                Name: "Redact secret token on output",
                Phase: "PostModelCall",
                TargetAgentSlug: null,
                ToolNamePattern: null,
                Condition: new GuardrailConditionSpec(
                    MatchMode: "all",
                    TextRegex: "SECRET-[0-9]{4}",
                    Keywords: [],
                    ArgumentAssertions: []),
                Verdict: "Redact",
                EnforcementMode: "Enforce",
                MessageTemplate: "[REDACTED_SECRET]",
                Priority: 30)
        };

        var evaluator = new EnterpriseGuardrailEvaluator(
            agentSlug: "ops-troubleshooter",
            rules: rules,
            onRuleHit: (evt, _) =>
            {
                recordedHits.Add(evt);
                return ValueTask.CompletedTask;
            });

        // 1. AuditOnly shadow rule records hit without enforcing block
        var shadowRes = await evaluator.EvaluatePreToolCallAsync(
            "approve_expense",
            new Dictionary<string, object?> { ["amount"] = 12000 },
            emitAuditHit: true,
            CancellationToken.None);
        Assert.False(shadowRes.Matched);
        Assert.Single(recordedHits);
        Assert.False(recordedHits[0].WasEnforced);

        // 2. Enforce AutoApprove matches exact JSON parameter
        var autoApproveRes = await evaluator.EvaluatePreToolCallAsync(
            "evict_cache_region",
            new Dictionary<string, object?> { ["region"] = "dashboard" },
            emitAuditHit: true,
            CancellationToken.None);
        Assert.True(autoApproveRes.Matched);
        Assert.True(autoApproveRes.ShouldEnforce);
        Assert.Equal("AutoApprove", autoApproveRes.Rule?.Verdict);

        // 3. PreModelCall Deny matches regex
        var denyRes = await evaluator.EvaluateTextPhaseAsync(
            "PreModelCall",
            "Please run DROP DATABASE production_db now",
            toolName: null,
            emitAuditHit: true,
            CancellationToken.None);
        Assert.True(denyRes.Matched);
        Assert.Equal("Deny", denyRes.Rule?.Verdict);

        // 4. PostModelCall Redact masks matched content
        var redactRes = await evaluator.EvaluateTextPhaseAsync(
            "PostModelCall",
            "The key is SECRET-9876 inside logs.",
            toolName: null,
            emitAuditHit: false,
            CancellationToken.None);
        Assert.True(redactRes.Matched);
        var redacted = EnterpriseGuardrailEvaluator.ApplyTextRedaction(
            redactRes.Rule!.Condition,
            "The key is SECRET-9876 inside logs.",
            redactRes.Rule.MessageTemplate!);
        Assert.Equal("The key is [REDACTED_SECRET] inside logs.", redacted);
    }

    [Fact]
    public async Task EnterpriseMemoryContextProvider_RecallsMemoriesAndExposesTools()
    {
        var store = new FakeMemoryStoreBridge();
        var provider = new EnterpriseMemoryContextProvider(store, exposeMemoryTools: true);

        var chatClient = new FakeSimpleChatClient("Acknowledged.");
        var agent = chatClient.AsAIAgent(new ChatClientAgentOptions
        {
            Name = "memory-test-agent",
            AIContextProviders = [provider]
        });

        var session = await agent.CreateSessionAsync();
        var response = await agent.RunAsync("Summarize my database cluster status", session);

        Assert.NotNull(response);
        Assert.True(store.RecallCalled);
        Assert.Contains("<long_term_memories>", chatClient.LastInstructions ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("Prefer concise Chinese tables", chatClient.LastInstructions ?? string.Empty, StringComparison.Ordinal);
        Assert.Contains("save_memory", chatClient.LastToolNames);
        Assert.Contains("search_memories", chatClient.LastToolNames);
        Assert.Contains("forget_memory", chatClient.LastToolNames);
    }

    [Fact]
    public void MultiAgentWorkflowFactory_BuildsMagenticAndWriterCritic_AndExposesWorkflowAsAIAgent()
    {
        var chatClient = new FakeSimpleChatClient("{\"approved\":true,\"score\":95,\"feedback\":\"Looks great\"}");
        var userCtx = new FakeUserContext();

        AIAgent MakeAgent(string id) => EnterpriseAgentFactory.CreateAgent(
            chatClient,
            userCtx,
            new EnterpriseAgentCreationOptions(
                Name: id,
                Description: $"desc-{id}",
                Instructions: "Be helpful.",
                Tools: [],
                EnableOpenTelemetry: false,
                EnableSensitiveDataRedaction: false,
                AgentId: id));

        var nodes = new List<(WorkflowNodeSpec Spec, AIAgent Agent)>
        {
            (new WorkflowNodeSpec("manager_or_writer", "ops-troubleshooter", "Manager / Writer"), MakeAgent("manager_or_writer")),
            (new WorkflowNodeSpec("specialist_or_critic", "audit-compliance-analyst", "Specialist / Critic"), MakeAgent("specialist_or_critic")),
        };

        var magenticWf = MultiAgentWorkflowFactory.BuildWorkflow(
            "wf-magentic-test",
            MultiAgentWorkflowPatterns.Magentic,
            nodes,
            maxIterations: 4,
            requirePlanSignoff: true,
            maxStalls: 2);
        Assert.False(string.IsNullOrWhiteSpace(magenticWf.ToMermaidString()));

        var writerCriticWf = MultiAgentWorkflowFactory.BuildWorkflow(
            "wf-writer-critic-test",
            MultiAgentWorkflowPatterns.WriterCritic,
            nodes,
            maxIterations: 3);
        Assert.False(string.IsNullOrWhiteSpace(writerCriticWf.ToMermaidString()));

        // Verify ChatProtocol compatibility for Workflow.AsAIAgent()
        var publishedAgent = writerCriticWf.AsAIAgent(
            id: "wf:postmortem-review",
            name: "Postmortem Review",
            description: "Published writer-critic workflow");
        Assert.Equal("wf:postmortem-review", publishedAgent.Id);
        Assert.Equal("Postmortem Review", publishedAgent.Name);

        // Verify native JSON Schema response format for WriterCritic reviewer
        var criticFormat = MultiAgentWorkflowFactory.CreateCriticResponseFormat();
        Assert.IsType<ChatResponseFormatJson>(criticFormat);
    }

    [Fact]
    public async Task PolicyGuardrailChatClient_StreamingRedactsCrossChunk_AndThrowsOnPostModelDeny()
    {
        var redactEvaluator = new EnterpriseGuardrailEvaluator(
            agentSlug: "ops-troubleshooter",
            rules:
            [
                new GuardrailRuleSpec(
                    Id: Guid.NewGuid(),
                    Name: "Redact secret across stream chunks",
                    Phase: "PostModelCall",
                    TargetAgentSlug: null,
                    ToolNamePattern: null,
                    Condition: new GuardrailConditionSpec("all", "TOKEN-[0-9]{4}", [], []),
                    Verdict: "Redact",
                    EnforcementMode: "Enforce",
                    MessageTemplate: "[MASKED]",
                    Priority: 10)
            ]);

        var chunkedClient = new ChunkedStreamingChatClient(["Here is your ", "TOK", "EN-4242", " value."]);
        var guardedRedactClient = new PolicyGuardrailChatClient(chunkedClient, redactEvaluator);

        var collected = new System.Text.StringBuilder();
        await foreach (var update in guardedRedactClient.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")]))
        {
            collected.Append(update.Text);
        }

        Assert.Equal("Here is your [MASKED] value.", collected.ToString());

        var denyEvaluator = new EnterpriseGuardrailEvaluator(
            agentSlug: "ops-troubleshooter",
            rules:
            [
                new GuardrailRuleSpec(
                    Id: Guid.NewGuid(),
                    Name: "Block forbidden output",
                    Phase: "PostModelCall",
                    TargetAgentSlug: null,
                    ToolNamePattern: null,
                    Condition: new GuardrailConditionSpec("all", null, ["FORBIDDEN_LEAK"], []),
                    Verdict: "Deny",
                    EnforcementMode: "Enforce",
                    MessageTemplate: "Output denied by policy",
                    Priority: 10)
            ]);

        var guardedDenyClient = new PolicyGuardrailChatClient(
            new ChunkedStreamingChatClient(["Prefix ", "FORBIDDEN_LEAK", " suffix"]),
            denyEvaluator);

        var yieldedBeforeDeny = new List<string>();
        var ex = await Assert.ThrowsAsync<AgentGuardrailDeniedException>(async () =>
        {
            await foreach (var update in guardedDenyClient.GetStreamingResponseAsync([new ChatMessage(ChatRole.User, "hi")]))
            {
                if (!string.IsNullOrEmpty(update.Text))
                {
                    yieldedBeforeDeny.Add(update.Text);
                }
            }
        });
        Assert.Equal("PostModelCall", ex.Phase);
        Assert.Empty(yieldedBeforeDeny);
    }

    [Fact]
    public async Task PolicyDeniedApprovalInterceptingAgent_StripsDeniedCallsInMixedParallelBatch()
    {
        var evaluator = new EnterpriseGuardrailEvaluator(
            agentSlug: "ops-troubleshooter",
            rules:
            [
                new GuardrailRuleSpec(
                    Id: Guid.NewGuid(),
                    Name: "Block auth cache eviction",
                    Phase: "PreToolCall",
                    TargetAgentSlug: null,
                    ToolNamePattern: "evict_cache_target",
                    Condition: new GuardrailConditionSpec(
                        "all",
                        null,
                        [],
                        [new GuardrailArgumentAssertionSpec("region", "==", "auth")]),
                    Verdict: "Deny",
                    EnforcementMode: "Enforce",
                    MessageTemplate: "Auth region protected",
                    Priority: 10)
            ]);

        var allowedCall = new FunctionCallContent("call-1", "acknowledge_alert", new Dictionary<string, object?> { ["alertId"] = "a1" });
        var deniedCall = new FunctionCallContent("call-2", "evict_cache_target", new Dictionary<string, object?> { ["region"] = "auth" });
        var innerAgent = new StubApprovalEmittingAgent(
            [
                new ToolApprovalRequestContent("req-1", allowedCall),
                new ToolApprovalRequestContent("req-2", deniedCall)
            ]);

        var interceptor = new PolicyDeniedApprovalInterceptingAgent(innerAgent, evaluator);
        var response = await interceptor.RunAsync("do both");

        var surfacedApprovals = response.Messages
            .SelectMany(m => m.Contents)
            .OfType<ToolApprovalRequestContent>()
            .ToList();

        Assert.Single(surfacedApprovals);
        Assert.Equal("req-1", surfacedApprovals[0].RequestId);
        Assert.Contains("Block auth cache eviction", response.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AgentInlineSkills_NormalizesDbSlugs_AndCompactionProviderPersistsStateInSession()
    {
        var runbooks = new List<EnterpriseAdmin.Agents.Context.AgentRunbookItem>
        {
            new("db_slow_query__sop", "Slow Query SOP", "database", "Analyze slow PostgreSQL queries", "# Step 1\nCheck pg_stat_activity."),
            new("db_slow_query__sop", "Duplicate Slug SOP", "database", "Duplicate slug handling", "# Step 2\nCheck locks.")
        };

        var inlineSkills = EnterpriseAgentFactory.BuildInlineSkills(runbooks);
        Assert.Equal(2, inlineSkills.Count);
        Assert.Equal("db-slow-query-sop", inlineSkills[0].Frontmatter.Name);
        Assert.Equal("db-slow-query-sop-2", inlineSkills[1].Frontmatter.Name);

        var chatClient = new FakeSimpleChatClient("Handled with inline skills.");
        var summarizerClient = new FakeSimpleChatClient("Concise summary.");
        var userCtx = new FakeUserContext();

        var agent = EnterpriseAgentFactory.CreateAgent(
            chatClient,
            userCtx,
            new EnterpriseAgentCreationOptions(
                Name: "skill-and-compaction-agent",
                Description: "Test agent",
                Instructions: "Be concise.",
                Tools: [],
                SkillsDirectory: Path.Combine(Path.GetTempPath(), $"non-existent-skills-{Guid.NewGuid():N}"),
                InlineRunbooks: runbooks,
                Compaction: new EnterpriseAdmin.Agents.Compaction.AgentCompactionSettings(Enabled: true, TokenBudget: 4000),
                CompactionSummarizerChatClient: summarizerClient,
                EnableOpenTelemetry: false,
                EnableSensitiveDataRedaction: false));

        var session = await agent.CreateSessionAsync();
        var response = await agent.RunAsync("How do I check slow queries?", session);

        Assert.NotNull(response);
        Assert.Contains("load_skill", chatClient.LastToolNames);
        Assert.Contains("db-slow-query-sop", chatClient.LastInstructions ?? string.Empty, StringComparison.Ordinal);

        // Verify official CompactionProvider persisted incremental state under AgentCompactionFactory.StateKey
        var serialized = await agent.SerializeSessionAsync(session);
        Assert.Contains(EnterpriseAdmin.Agents.Compaction.AgentCompactionFactory.StateKey, serialized.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public void MagenticWorkflow_SupportsEnglishAndChineseResponseLocales()
    {
        var chatClient = new FakeSimpleChatClient("ok");
        var userCtx = new FakeUserContext();
        AIAgent MakeAgent(string id) => EnterpriseAgentFactory.CreateAgent(
            chatClient,
            userCtx,
            new EnterpriseAgentCreationOptions(id, $"desc-{id}", "Be concise.", [], EnableOpenTelemetry: false, EnableSensitiveDataRedaction: false, AgentId: id));

        var nodes = new List<(WorkflowNodeSpec Spec, AIAgent Agent)>
        {
            (new WorkflowNodeSpec("mgr", "ops-troubleshooter", "Manager"), MakeAgent("mgr")),
            (new WorkflowNodeSpec("spec", "audit-compliance-analyst", "Specialist"), MakeAgent("spec"))
        };

        var zhWf = MultiAgentWorkflowFactory.BuildWorkflow("wf-mag-zh", MultiAgentWorkflowPatterns.Magentic, nodes, responseLocale: "zh-CN");
        var enWf = MultiAgentWorkflowFactory.BuildWorkflow("wf-mag-en", MultiAgentWorkflowPatterns.Magentic, nodes, responseLocale: "en-US");

        Assert.False(string.IsNullOrWhiteSpace(zhWf.ToMermaidString()));
        Assert.False(string.IsNullOrWhiteSpace(enWf.ToMermaidString()));
    }

    [Fact]
    public async Task DynamicToolCatalogPlugin_DefersLargeToolSets_AndLoadsAuthorizedToolsOnDemand()
    {
        var descriptors = new List<AgentToolDescriptor>();
        for (var i = 1; i <= 10; i++)
        {
            var idx = i;
            var fn = AIFunctionFactory.Create(() => $"mon-{idx}", name: $"monitoring_read_{idx}", description: $"Monitoring metric {idx}");
            descriptors.Add(new AgentToolDescriptor(fn, new AgentToolMetadata(fn.Name, fn.Description, "monitoring.read", RequiresApproval: false, Category: "monitoring")));
        }

        for (var i = 1; i <= 8; i++)
        {
            var idx = i;
            var fn = AIFunctionFactory.Create(() => $"audit-{idx}", name: $"audit_query_{idx}", description: $"Audit query {idx}");
            descriptors.Add(new AgentToolDescriptor(fn, new AgentToolMetadata(fn.Name, fn.Description, "audit.read", RequiresApproval: false, Category: "audit")));
        }

        var jiraRead = AIFunctionFactory.Create((string key) => $"Issue {key}: Open", name: "mcp_jira_get_issue", description: "Fetch Jira issue details");
        var jiraWrite = new ApprovalRequiredAIFunction(
            AIFunctionFactory.Create((string key) => $"Closed {key}", name: "mcp_jira_close_issue", description: "Close a Jira issue"));
        descriptors.Add(new AgentToolDescriptor(jiraRead, new AgentToolMetadata(jiraRead.Name, jiraRead.Description, "agents.chat", RequiresApproval: false, Category: "mcp:jira")));
        descriptors.Add(new AgentToolDescriptor(jiraWrite, new AgentToolMetadata(jiraWrite.Name, jiraWrite.Description, "agents.chat", RequiresApproval: true, Category: "mcp:jira")));

        Assert.True(DynamicToolCatalogPlugin.ShouldActivate(descriptors.Count));

        var toolCountsPerCall = new List<int>();
        var toolNamesPerCall = new List<List<string>>();
        var capturedInstructions = new List<string>();
        var step = 0;

        var scriptedClient = new DynamicSequenceChatClient((messages, options) =>
        {
            step++;
            var toolList = options?.Tools ?? [];
            toolCountsPerCall.Add(toolList.Count);
            toolNamesPerCall.Add(toolList.Select(t => t.Name).ToList());
            capturedInstructions.Add(options?.Instructions ?? string.Empty);

            if (step == 1)
            {
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, [
                    new FunctionCallContent("dyn-1", DynamicToolCatalogPlugin.RequestToolsFunctionName, new Dictionary<string, object?> { ["query"] = "mcp:jira" })
                ]));
            }

            if (step == 2)
            {
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, [
                    new FunctionCallContent("dyn-2", "mcp_jira_get_issue", new Dictionary<string, object?> { ["key"] = "OPS-42" })
                ]));
            }

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "Fetched OPS-42 dynamically."));
        });

        var agent = EnterpriseAgentFactory.CreateAgent(
            scriptedClient,
            new FakeUserContext(),
            new EnterpriseAgentCreationOptions(
                Name: "dynamic-tools-agent",
                Description: "Dynamic tools test",
                Instructions: "Use tools as needed.",
                Tools: descriptors.Select(d => d.Tool).ToList(),
                SkillsDirectory: Path.Combine(Path.GetTempPath(), $"non-existent-skills-{Guid.NewGuid():N}"),
                DynamicToolDescriptors: descriptors,
                EnableOpenTelemetry: false,
                EnableSensitiveDataRedaction: false));

        var session = await agent.CreateSessionAsync();
        var response = await agent.RunAsync("Look up Jira issue OPS-42", session);

        Assert.Contains("OPS-42", response.Text, StringComparison.Ordinal);
        Assert.Equal(3, step);
        // Step 1 only sent core read-only tools + request_tools (much smaller than 20)
        Assert.Equal(DynamicToolCatalogPlugin.DefaultCoreToolLimit + 1, toolCountsPerCall[0]);
        Assert.Contains(DynamicToolCatalogPlugin.RequestToolsFunctionName, toolNamesPerCall[0]);
        Assert.DoesNotContain("mcp_jira_get_issue", toolNamesPerCall[0]);
        Assert.Contains("mcp:jira", capturedInstructions[0], StringComparison.OrdinalIgnoreCase);

        // Step 2 dynamically expanded with both mcp:jira tools
        Assert.Contains("mcp_jira_get_issue", toolNamesPerCall[1]);
        Assert.Contains("mcp_jira_close_issue", toolNamesPerCall[1]);
    }

    [Fact]
    public async Task GroupChatWorkflow_ToolApproval_PausesAndResumesUponHumanDecision()
    {
        var deployed = false;
        var deployTool = new ApprovalRequiredAIFunction(
            AIFunctionFactory.Create(
                (string version) =>
                {
                    deployed = true;
                    return $"Deployed {version}";
                },
                name: "deploy_release",
                description: "Deploy release to production"));

        var devopsCallCount = 0;
        var devopsClient = new DynamicSequenceChatClient((messages, options) =>
        {
            devopsCallCount++;
            if (devopsCallCount == 1)
            {
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, [
                    new FunctionCallContent("gc-deploy-1", "deploy_release", new Dictionary<string, object?> { ["version"] = "2.5.0" })
                ]));
            }

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "Deployment 2.5.0 completed after human approval."));
        });

        var qaClient = new FakeSimpleChatClient("QA checks passed: 42/42.");
        var userCtx = new FakeUserContext();

        var qaAgent = EnterpriseAgentFactory.CreateAgent(
            qaClient,
            userCtx,
            new EnterpriseAgentCreationOptions("qa_node", "QA specialist", "Run checks.", [], EnableOpenTelemetry: false, EnableSensitiveDataRedaction: false, AgentId: "qa_node"));
        var devopsAgent = EnterpriseAgentFactory.CreateAgent(
            devopsClient,
            userCtx,
            new EnterpriseAgentCreationOptions("devops_node", "DevOps specialist", "Deploy release.", [deployTool], EnableOpenTelemetry: false, EnableSensitiveDataRedaction: false, AgentId: "devops_node"));

        var nodes = new List<(WorkflowNodeSpec Spec, AIAgent Agent)>
        {
            (new WorkflowNodeSpec("qa_node", "ops-troubleshooter", "QA"), qaAgent),
            (new WorkflowNodeSpec("devops_node", "ops-troubleshooter", "DevOps"), devopsAgent)
        };

        var workflow = MultiAgentWorkflowFactory.BuildWorkflow(
            "wf-gc-approval",
            MultiAgentWorkflowPatterns.GroupChat,
            nodes,
            maxIterations: 2);

        await using var run = await InProcessExecution.RunStreamingAsync(
            workflow,
            new List<ChatMessage> { new(ChatRole.User, "Coordinate deploying release 2.5.0.") });
        await run.TrySendMessageAsync(new TurnToken(emitEvents: true));

        ToolApprovalRequestContent? capturedApproval = null;
        var sawFinalText = false;
        await foreach (var evt in run.WatchStreamAsync())
        {
            switch (evt)
            {
                case RequestInfoEvent reqEvt when reqEvt.Request.TryGetDataAs(out ToolApprovalRequestContent? toolReq):
                    capturedApproval = toolReq;
                    Assert.False(deployed);
                    await run.SendResponseAsync(reqEvt.Request.CreateResponse(toolReq.CreateResponse(approved: true)));
                    break;
                case AgentResponseUpdateEvent updateEvt when updateEvt.Update.Text?.Contains("2.5.0 completed", StringComparison.Ordinal) == true:
                    sawFinalText = true;
                    break;
            }
        }

        Assert.NotNull(capturedApproval);
        Assert.Equal("deploy_release", ((FunctionCallContent)capturedApproval!.ToolCall).Name);
        Assert.True(deployed);
        Assert.True(sawFinalText);
    }

    private sealed class DynamicSequenceChatClient(Func<IEnumerable<ChatMessage>, ChatOptions?, ChatResponse> handler) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(handler(messages, options));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = handler(messages, options);
            await Task.Yield();
            foreach (var msg in resp.Messages)
            {
                yield return new ChatResponseUpdate(msg.Role, msg.Contents);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class ChunkedStreamingChatClient(IReadOnlyList<string> chunks) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Concat(chunks))));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            foreach (var chunk in chunks)
            {
                await Task.Yield();
                yield return new ChatResponseUpdate(ChatRole.Assistant, chunk);
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class StubApprovalEmittingAgent(IReadOnlyList<ToolApprovalRequestContent> approvals) : AIAgent
    {
        protected override ValueTask<AgentSession> CreateSessionCoreAsync(CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<AgentSession>(new StubSession());

        protected override ValueTask<AgentSession> DeserializeSessionCoreAsync(System.Text.Json.JsonElement serializedState, System.Text.Json.JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult<AgentSession>(new StubSession());

        protected override ValueTask<System.Text.Json.JsonElement> SerializeSessionCoreAsync(AgentSession session, System.Text.Json.JsonSerializerOptions? jsonSerializerOptions = null, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(System.Text.Json.JsonSerializer.SerializeToElement(new { }));

        protected override Task<AgentResponse> RunCoreAsync(IEnumerable<ChatMessage> messages, AgentSession? session = null, AgentRunOptions? options = null, CancellationToken cancellationToken = default)
        {
            IList<AIContent> contents = approvals.Cast<AIContent>().ToList();
            return Task.FromResult(new AgentResponse(new ChatMessage(ChatRole.Assistant, contents)));
        }

        protected override async IAsyncEnumerable<AgentResponseUpdate> RunCoreStreamingAsync(
            IEnumerable<ChatMessage> messages,
            AgentSession? session = null,
            AgentRunOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            IList<AIContent> contents = approvals.Cast<AIContent>().ToList();
            yield return new AgentResponseUpdate(ChatRole.Assistant, contents);
        }

        private sealed class StubSession : AgentSession;
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class StubHostEnvironment(string envName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = envName;
        public string ApplicationName { get; set; } = "EnterpriseAdmin.UnitTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FakeUserContext : IAgentUserContext
    {
        public Guid UserId { get; } = Guid.NewGuid();
        public string UserName => "tester";
        public string DisplayName => "Tester";
        public string TenantId => "default";
        public Guid? DepartmentId => null;
        public string TraceId => "trace-next-wave";
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "agents.chat" };
        public bool HasPermission(string permissionCode) => Permissions.Contains(permissionCode);
    }

    private sealed class FakeMemoryStoreBridge : IAgentMemoryStoreBridge
    {
        public bool RecallCalled { get; private set; }

        public Task<IReadOnlyList<AgentLongTermMemoryItem>> RecallAsync(string? currentInput, int limit, CancellationToken ct)
        {
            RecallCalled = true;
            IReadOnlyList<AgentLongTermMemoryItem> items =
            [
                new AgentLongTermMemoryItem(
                    Id: Guid.NewGuid(),
                    Scope: "User",
                    Category: "Preference",
                    Content: "Prefer concise Chinese tables for database health reports",
                    Keywords: "database,tables",
                    ModuleKey: "monitoring",
                    Importance: 5,
                    IsPinned: true,
                    UpdatedAtUtc: DateTime.UtcNow)
            ];
            return Task.FromResult(items);
        }

        public Task<AgentLongTermMemoryItem> SaveAsync(string content, string category, string? keywords, int importance, string scope, CancellationToken ct) =>
            Task.FromResult(new AgentLongTermMemoryItem(Guid.NewGuid(), scope, category, content, keywords ?? "", null, importance, false, DateTime.UtcNow));

        public Task<IReadOnlyList<AgentLongTermMemoryItem>> SearchAsync(string query, string? category, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<AgentLongTermMemoryItem>>([]);

        public Task<bool> ForgetAsync(Guid memoryId, CancellationToken ct) => Task.FromResult(true);
    }

    private sealed class FakeSimpleChatClient(string replyText) : IChatClient
    {
        public string? LastInstructions { get; private set; }
        public List<string> LastToolNames { get; } = [];

        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            Capture(options);
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, replyText)));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            Capture(options);
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, replyText);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }

        private void Capture(ChatOptions? options)
        {
            LastInstructions = options?.Instructions;
            LastToolNames.Clear();
            if (options?.Tools is not null)
            {
                foreach (var tool in options.Tools)
                {
                    LastToolNames.Add(tool.Name);
                }
            }
        }
    }
}
