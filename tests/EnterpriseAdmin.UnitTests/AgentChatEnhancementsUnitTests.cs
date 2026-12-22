using System.Runtime.CompilerServices;
using EnterpriseAdmin.Agents.Clients;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Mcp;
using EnterpriseAdmin.Agents.Suggestions;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using EnterpriseAdmin.Api.Modules.Agents.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using EnterpriseAdmin.Api.Modules.System.Domain;
using EnterpriseAdmin.Api.Modules.System.Entities;
using EnterpriseAdmin.Api.Modules.System.Persistence;
using EnterpriseAdmin.Api.Modules.System.Services;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace EnterpriseAdmin.UnitTests;

public sealed class AgentChatEnhancementsUnitTests
{
    [Fact]
    public async Task FollowUpSuggestionGenerator_ParsesStructuredJsonAndFallsBackGracefully()
    {
        var structuredClient = new DelegatingFakeChatClient((msgs, opts, ct) =>
            Task.FromResult(new ChatResponse(new ChatMessage(
                ChatRole.Assistant,
                """{"items":[{"title":"查看慢查询","prompt":"列出近 1 小时最慢的 5 条 SQL"},{"title":"检查告警","prompt":"查看数据库相关的活跃告警"},{"title":"查看慢查询","prompt":"列出近 1 小时最慢的 5 条 SQL"}]}"""))));

        var items = await FollowUpSuggestionGenerator.GenerateAsync(
            structuredClient,
            "排查数据库高负载",
            "检测到连接池使用率达到 92%。",
            "zh-CN",
            NullLogger.Instance,
            CancellationToken.None);

        Assert.Equal(2, items.Count);
        Assert.Equal("查看慢查询", items[0].Title);
        Assert.Equal("列出近 1 小时最慢的 5 条 SQL", items[0].Prompt);

        // Fallback when provider rejects ResponseFormat json_schema
        var calls = 0;
        var fallbackClient = new DelegatingFakeChatClient((msgs, opts, ct) =>
        {
            calls++;
            if (opts?.ResponseFormat is not null)
            {
                throw new InvalidOperationException("json_schema not supported");
            }

            return Task.FromResult(new ChatResponse(new ChatMessage(
                ChatRole.Assistant,
                """[{"title":"Rollback plan","prompt":"Generate a safe rollback checklist"}]""")));
        });

        var fallbackItems = await FollowUpSuggestionGenerator.GenerateAsync(
            fallbackClient,
            "Check deployment",
            "Canary error rate spiked.",
            "en-US",
            NullLogger.Instance,
            CancellationToken.None);

        Assert.Equal(2, calls);
        Assert.Single(fallbackItems);
        Assert.Equal("Rollback plan", fallbackItems[0].Title);
    }

    [Fact]
    public void TryCaptureRichJsonPayload_ParsesTextSearchProviderOutputForSearchKnowledgeBase()
    {
        const string formatted = """
            ## 企业知识库检索参考（Hybrid RRF Knowledge Context）
            以下内容来自当前账号有权限访问的独立向量知识库：
            SourceDocName: [运维手册] 网关 502 应急手册 (Chunk #1, RRF=0.0328)
            SourceDocLink: kb://ops-runbooks/doc-1#chunk-0
            Contents: 优先检查上游连接池耗尽与 KeepAlive 超时配置。
            ----
            SourceDocName: [历史告警] 数据库连接池告警复盘 (Chunk #2, RRF=0.0164)
            SourceDocLink: kb://ops-runbooks/doc-2#chunk-1
            Contents: 连接池最大连接数建议不低于峰值并发的 1.5 倍。
            ----
            若回答引用了上述知识库内容，请在结论末尾注明引用来源名称。
            """;

        var json = AgentRuntimeService.TryCaptureRichJsonPayload("search_knowledge_base", formatted);
        Assert.NotNull(json);

        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var items = doc.RootElement.GetProperty("items");
        Assert.Equal(2, items.GetArrayLength());
        Assert.Equal("[运维手册] 网关 502 应急手册", items[0].GetProperty("documentTitle").GetString());
        Assert.Equal(0.0328, items[0].GetProperty("rrfScore").GetDouble(), 4);
        Assert.Contains("KeepAlive", items[0].GetProperty("content").GetString());
    }

    [Fact]
    public void ResolveMessageTree_HandlesLegacyLinearAndBranchedReloadEditTrees()
    {
        var sessionId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var t0 = new DateTime(2026, 12, 20, 10, 0, 0, DateTimeKind.Utc);
        var turn1 = Guid.NewGuid();
        var turn2 = Guid.NewGuid();
        var turn2Reload = Guid.NewGuid();

        var u1 = new AgentMessageRecord { Id = Guid.NewGuid(), SessionId = sessionId, OwnerUserId = userId, Role = "user", Content = "Q1", TurnId = turn1, CreatedAtUtc = t0 };
        var a1 = new AgentMessageRecord { Id = Guid.NewGuid(), SessionId = sessionId, OwnerUserId = userId, ParentMessageId = u1.Id, Role = "assistant", Content = "A1", TurnId = turn1, CreatedAtUtc = t0.AddSeconds(1) };
        var u2 = new AgentMessageRecord { Id = Guid.NewGuid(), SessionId = sessionId, OwnerUserId = userId, ParentMessageId = a1.Id, Role = "user", Content = "Q2", TurnId = turn2, CreatedAtUtc = t0.AddSeconds(2) };
        var a2v1 = new AgentMessageRecord { Id = Guid.NewGuid(), SessionId = sessionId, OwnerUserId = userId, ParentMessageId = u2.Id, Role = "assistant", Content = "A2-v1", TurnId = turn2, CreatedAtUtc = t0.AddSeconds(3) };
        var a2v2 = new AgentMessageRecord { Id = Guid.NewGuid(), SessionId = sessionId, OwnerUserId = userId, ParentMessageId = u2.Id, Role = "assistant", Content = "A2-v2", TurnId = turn2Reload, CreatedAtUtc = t0.AddSeconds(4) };

        var all = new List<AgentMessageRecord> { u1, a1, u2, a2v1, a2v2 };

        var v1Tree = AgentRuntimeService.ResolveMessageTree(all, a2v1.Id);
        Assert.Equal(4, v1Tree.ActivePath.Count);
        Assert.Equal("A2-v1", v1Tree.ActivePath[^1].Content);
        Assert.Equal(5, v1Tree.BranchNodes.Count);

        var v2Tree = AgentRuntimeService.ResolveMessageTree(all, a2v2.Id);
        Assert.Equal(4, v2Tree.ActivePath.Count);
        Assert.Equal("A2-v2", v2Tree.ActivePath[^1].Content);

        // Branch history scope for a2v1 must include turn1 + turn2 but NOT turn2Reload
        var (ancestorTurns, _, _) = AgentRuntimeService.ComputeBranchHistoryScope(all, a2v1.Id);
        Assert.Contains(turn1, ancestorTurns);
        Assert.Contains(turn2, ancestorTurns);
        Assert.DoesNotContain(turn2Reload, ancestorTurns);
    }

    [Fact]
    public async Task ReloadEditSwitchBranch_FeedbackUsage_AndCursorPagination_WorkEndToEnd()
    {
        var replyCounter = 0;
        var seenUserPrompts = new List<IReadOnlyList<string>>();

        await using var harness = await ChatTestHarness.CreateAsync((msgs, opts) =>
        {
            // Return structured suggestions if asked via ResponseFormat
            if (opts?.ResponseFormat is not null)
            {
                return [new ChatResponseUpdate(ChatRole.Assistant, """{"items":[{"title":"查明细","prompt":"展开这条指标的详细信息"}]}""")];
            }

            seenUserPrompts.Add(msgs.Where(m => m.Role == ChatRole.User).Select(m => m.Text ?? string.Empty).ToList());
            replyCounter++;
            return [new ChatResponseUpdate(ChatRole.Assistant, $"Reply #{replyCounter}")];
        });

        var userId = await harness.SeedUserAsync("ops-user", [AgentsModule.Chat, AgentsModule.Manage]);

        // 1. Create session & run Turn 1
        Guid sessionId;
        string rowVersion;
        using (var s = harness.ScopeFactory.CreateScope())
        {
            var rt = s.ServiceProvider.GetRequiredService<AgentRuntimeService>();
            var created = await rt.CreateSessionAsync(userId, new CreateAgentSessionRequest(AgentsModule.OpsTroubleshooterAgentName), "trace-1", CancellationToken.None);
            sessionId = created.Id;
            rowVersion = created.RowVersion;
        }

        await harness.RunChatTurnAsync(userId, sessionId, new SendAgentMessageRequest("检查系统健康", rowVersion));
        var detail1 = await harness.GetDetailAsync(userId, sessionId);
        Assert.Equal(2, detail1.Messages.Count);
        Assert.Equal("Reply #1", detail1.Messages[1].Content);
        Assert.NotNull(detail1.Messages[1].Timing);
        Assert.NotEmpty(detail1.FollowUpSuggestions ?? []);

        var userMsg1 = detail1.Messages[0];
        var assistantMsg1 = detail1.Messages[1];

        // 2. Submit feedback and verify usage breakdown aggregates positive feedback
        using (var s = harness.ScopeFactory.CreateScope())
        {
            var rt = s.ServiceProvider.GetRequiredService<AgentRuntimeService>();
            var fb = await rt.SubmitMessageFeedbackAsync(
                userId,
                sessionId,
                assistantMsg1.Id,
                new SubmitAgentMessageFeedbackRequest("positive", "accurate", "定位准确"),
                "trace-fb-1",
                CancellationToken.None);
            Assert.Equal("positive", fb.Rating);

            var usageSvc = s.ServiceProvider.GetRequiredService<AgentUsageService>();
            var usage = await usageSvc.GetUsageSummaryAsync(userId, 7, "mine", CancellationToken.None);
            Assert.Contains(usage.ByProviderModel, x => x.PositiveFeedbackCount == 1 && x.NegativeFeedbackCount == 0);
        }

        // 3. Reload assistantMsg1 -> creates sibling assistant Reply #2 under userMsg1 without deleting Reply #1
        await harness.RunReloadTurnAsync(userId, sessionId, assistantMsg1.Id, detail1.RowVersion);
        var detailAfterReload = await harness.GetDetailAsync(userId, sessionId);
        Assert.Equal(2, detailAfterReload.Messages.Count);
        Assert.Equal("Reply #2", detailAfterReload.Messages[1].Content);
        Assert.Equal(3, detailAfterReload.BranchNodes!.Count); // u1 + a1(v1) + a1(v2)

        // 4. Switch active branch back to assistantMsg1 -> Reply #1 becomes active again with its feedback preserved
        using (var s = harness.ScopeFactory.CreateScope())
        {
            var rt = s.ServiceProvider.GetRequiredService<AgentRuntimeService>();
            var switched = await rt.SwitchActiveBranchAsync(
                userId,
                sessionId,
                new SwitchAgentBranchRequest(assistantMsg1.Id, detailAfterReload.RowVersion),
                "trace-switch",
                CancellationToken.None);
            Assert.Equal("Reply #1", switched.Messages[1].Content);
            Assert.Equal("positive", switched.Messages[1].Feedback?.Rating);
        }

        // 5. Edit userMsg1 -> creates root sibling user branch and verifies abandoned sibling reply is NOT replayed
        var detailBeforeEdit = await harness.GetDetailAsync(userId, sessionId);
        await harness.RunEditTurnAsync(userId, sessionId, userMsg1.Id, "改为检查缓存命中率", detailBeforeEdit.RowVersion);
        var detailAfterEdit = await harness.GetDetailAsync(userId, sessionId);
        Assert.Equal(2, detailAfterEdit.Messages.Count);
        Assert.Equal("改为检查缓存命中率", detailAfterEdit.Messages[0].Content);
        Assert.Equal("Reply #3", detailAfterEdit.Messages[1].Content);
        // The edited root turn must ONLY have received the new prompt (no leaked Q1 from old branch)
        Assert.Single(seenUserPrompts[^1]);
        Assert.Equal("改为检查缓存命中率", seenUserPrompts[^1][0]);

        // 6. Cursor pagination: seed 55 linear messages on a second session and verify latest 50 + beforeMessageId page
        Guid longSessionId;
        using (var s = harness.ScopeFactory.CreateScope())
        {
            var db = s.ServiceProvider.GetRequiredService<AppDbContext>();
            var rt = s.ServiceProvider.GetRequiredService<AgentRuntimeService>();
            var created = await rt.CreateSessionAsync(userId, new CreateAgentSessionRequest(AgentsModule.OpsTroubleshooterAgentName), "trace-long", CancellationToken.None);
            longSessionId = created.Id;

            Guid? prevId = null;
            var baseTime = new DateTime(2026, 12, 20, 1, 0, 0, DateTimeKind.Utc);
            for (var i = 1; i <= 55; i++)
            {
                var id = Guid.CreateVersion7(new DateTimeOffset(baseTime.AddSeconds(i), TimeSpan.Zero));
                db.AgentMessages.Add(new AgentMessageRecord
                {
                    Id = id,
                    SessionId = longSessionId,
                    OwnerUserId = userId,
                    ParentMessageId = prevId,
                    Role = i % 2 == 1 ? "user" : "assistant",
                    Content = $"Msg-{i}",
                    Status = AgentMessageStatuses.Completed,
                    TraceId = $"t-{i}",
                    CreatedAtUtc = baseTime.AddSeconds(i)
                });
                prevId = id;
            }

            var sessEntity = await db.AgentSessions.FirstAsync(x => x.Id == longSessionId);
            sessEntity.MessageCount = 55;
            sessEntity.ActiveLeafMessageId = prevId;
            await db.SaveChangesAsync();
        }

        var longDetail = await harness.GetDetailAsync(userId, longSessionId);
        Assert.Equal(50, longDetail.Messages.Count);
        Assert.True(longDetail.HasEarlierMessages);
        Assert.Equal("Msg-6", longDetail.Messages[0].Content);
        Assert.Equal("Msg-55", longDetail.Messages[^1].Content);

        using (var s = harness.ScopeFactory.CreateScope())
        {
            var rt = s.ServiceProvider.GetRequiredService<AgentRuntimeService>();
            var earlier = await rt.GetSessionMessagesPageAsync(userId, longSessionId, longDetail.OldestLoadedMessageId, 50, CancellationToken.None);
            Assert.Equal(5, earlier.Messages.Count);
            Assert.False(earlier.HasEarlierMessages);
            Assert.Equal("Msg-1", earlier.Messages[0].Content);
            Assert.Equal("Msg-5", earlier.Messages[^1].Content);
        }
    }

    [Fact]
    public async Task AgentBackgroundRunManager_LiveSteerInjectionAndPartialCancelPersistence()
    {
        var modelGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var modelStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var harness = await ChatTestHarness.CreateStreamingAsync(async (msgs, opts, ct) =>
        {
            if (opts?.ResponseFormat is not null)
            {
                return [new ChatResponseUpdate(ChatRole.Assistant, """{"items":[]}""")];
            }

            modelStarted.TrySetResult();
            await modelGate.Task.WaitAsync(ct);
            return [new ChatResponseUpdate(ChatRole.Assistant, "finalized")];
        }, yieldBeforeWait: "partial-output-before-cancel");

        var userId = await harness.SeedUserAsync("cancel-user", [AgentsModule.Chat]);
        Guid sessionId;
        string rowVersion;
        using (var s = harness.ScopeFactory.CreateScope())
        {
            var rt = s.ServiceProvider.GetRequiredService<AgentRuntimeService>();
            var created = await rt.CreateSessionAsync(userId, new CreateAgentSessionRequest(AgentsModule.OpsTroubleshooterAgentName), "trace-c1", CancellationToken.None);
            sessionId = created.Id;
            rowVersion = created.RowVersion;
        }

        var startedRun = await harness.BackgroundRunManager.StartChatMessageRunAsync(
            userId,
            sessionId,
            new SendAgentMessageRequest("执行一个耗时诊断", rowVersion),
            [],
            "trace-c2",
            CancellationToken.None);

        await modelStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        // Verify live MessageInjectingChatClient bridge accepts steer injection while run is in-flight
        var injectRes = await harness.BackgroundRunManager.InjectMessageAsync(
            userId,
            startedRun.Id,
            new InjectRunMessageRequest("优先查看磁盘 I/O"),
            CancellationToken.None);
        Assert.True(injectRes.Injected);
        Assert.True(injectRes.PendingCount >= 1);

        // Cancel the in-flight run and verify partial assistant output is persisted with Status = cancelled
        await harness.BackgroundRunManager.CancelRunAsync(userId, startedRun.Id, CancellationToken.None);

        var finalRun = await WaitUntilAsync(
            () => harness.BackgroundRunManager.GetRunAsync(userId, startedRun.Id, CancellationToken.None),
            r => AgentBackgroundRunStatuses.IsTerminal(r.Status));
        Assert.Equal(AgentBackgroundRunStatuses.Cancelled, finalRun.Status);

        var detailAfterCancel = await harness.GetDetailAsync(userId, sessionId);
        Assert.Equal(2, detailAfterCancel.Messages.Count);
        Assert.Equal("执行一个耗时诊断", detailAfterCancel.Messages[0].Content);
        Assert.Equal(AgentMessageStatuses.Cancelled, detailAfterCancel.Messages[1].Status);
        Assert.Contains("partial-output-before-cancel", detailAfterCancel.Messages[1].Content, StringComparison.Ordinal);

        // Post-completion injection gracefully degrades to injected=false
        var lateInject = await harness.BackgroundRunManager.InjectMessageAsync(
            userId,
            startedRun.Id,
            new InjectRunMessageRequest("too late"),
            CancellationToken.None);
        Assert.False(lateInject.Injected);
    }

    [Fact]
    public async Task MaxOutputTokensTruncation_PersistsStatusDetail_AndReloadTraversesChainedAssistantsToUserPrompt()
    {
        var callCount = 0;
        await using var harness = await ChatTestHarness.CreateAsync((messages, _) =>
        {
            callCount++;
            if (callCount == 1)
            {
                return
                [
                    new ChatResponseUpdate(ChatRole.Assistant, [new TextReasoningContent("thinking until output limit")])
                    {
                        FinishReason = ChatFinishReason.Length
                    },
                    new ChatResponseUpdate(ChatRole.Assistant, [new UsageContent(new UsageDetails
                    {
                        InputTokenCount = 1200,
                        OutputTokenCount = 4096
                    })])
                ];
            }

            return [new ChatResponseUpdate(ChatRole.Assistant, $"recovered-reply-{callCount}")];
        });

        var userId = await harness.SeedUserAsync("trunc-user", [AgentsModule.Chat]);
        Guid sessionId;
        string rowVersion;
        using (var scope = harness.ScopeFactory.CreateScope())
        {
            var rt = scope.ServiceProvider.GetRequiredService<AgentRuntimeService>();
            var created = await rt.CreateSessionAsync(
                userId,
                new CreateAgentSessionRequest(AgentsModule.OpsTroubleshooterAgentName),
                "trace-trunc-create",
                CancellationToken.None);
            sessionId = created.Id;
            rowVersion = created.RowVersion;
        }

        await harness.RunChatTurnAsync(userId, sessionId, new SendAgentMessageRequest("排查缓存命中率下降", rowVersion));
        var detail = await harness.GetDetailAsync(userId, sessionId);

        Assert.Equal(2, detail.Messages.Count);
        var userMsg = detail.Messages[0];
        var truncatedAssistant = detail.Messages[1];
        Assert.Equal(string.Empty, truncatedAssistant.Content);
        Assert.NotNull(truncatedAssistant.StatusDetail);
        Assert.Equal("max_output_tokens", truncatedAssistant.StatusDetail!.Phase);
        Assert.Equal("4096", truncatedAssistant.StatusDetail.RuleName);

        // Simulate a chained second assistant message (e.g., approval continuation whose parent is the previous assistant)
        Guid chainedAssistantId;
        using (var scope = harness.ScopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            chainedAssistantId = Guid.CreateVersion7();
            db.AgentMessages.Add(new AgentMessageRecord
            {
                Id = chainedAssistantId,
                SessionId = sessionId,
                OwnerUserId = userId,
                ParentMessageId = truncatedAssistant.Id,
                Role = "assistant",
                Content = string.Empty,
                Status = AgentMessageStatuses.Completed,
                TraceId = "trace-chained",
                CreatedAtUtc = truncatedAssistant.CreatedAtUtc.AddSeconds(5)
            });
            var sess = await db.AgentSessions.FirstAsync(s => s.Id == sessionId);
            sess.ActiveLeafMessageId = chainedAssistantId;
            sess.MessageCount += 1;
            await db.SaveChangesAsync();
        }

        // Reloading the chained assistant must walk back to the original user message, not the prior assistant
        var detailBeforeReload = await harness.GetDetailAsync(userId, sessionId);
        using (var scope = harness.ScopeFactory.CreateScope())
        {
            var rt = scope.ServiceProvider.GetRequiredService<AgentRuntimeService>();
            var prepared = await rt.PrepareReloadRunAsync(
                userId,
                sessionId,
                chainedAssistantId,
                new ReloadAgentMessageRequest(detailBeforeReload.RowVersion),
                CancellationToken.None);

            Assert.Equal(userMsg.Id, prepared.ParentMessageId);
            Assert.Equal("排查缓存命中率下降", prepared.SuggestionSourceUserMessage);
        }
    }

    private static async Task<T> WaitUntilAsync<T>(Func<Task<T>> poll, Func<T, bool> predicate, int timeoutSeconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        T last = default!;
        while (DateTime.UtcNow < deadline)
        {
            last = await poll();
            if (predicate(last)) return last;
            await Task.Delay(50);
        }
        return last;
    }

    private sealed class ChatTestHarness : IAsyncDisposable
    {
        public required ServiceProvider RootProvider { get; init; }
        public required IServiceScopeFactory ScopeFactory { get; init; }
        public required AgentBackgroundRunManager BackgroundRunManager { get; init; }

        public static Task<ChatTestHarness> CreateAsync(
            Func<IReadOnlyList<ChatMessage>, ChatOptions?, IReadOnlyList<ChatResponseUpdate>> responder) =>
            CreateInternalAsync(new FlexibleFakeChatClient(responder));

        public static Task<ChatTestHarness> CreateStreamingAsync(
            Func<IReadOnlyList<ChatMessage>, ChatOptions?, CancellationToken, Task<IReadOnlyList<ChatResponseUpdate>>> asyncResponder,
            string? yieldBeforeWait = null) =>
            CreateInternalAsync(new AsyncStreamingFakeChatClient(asyncResponder, yieldBeforeWait));

        private static Task<ChatTestHarness> CreateInternalAsync(IChatClient chatClient)
        {
            var dbName = $"agent-chat-enh-tests-{Guid.NewGuid():N}";
            var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero));
            var agentOptions = new StaticOptionsMonitor<AgentProviderOptions>(new AgentProviderOptions
            {
                Enabled = true,
                RequireApprovalForWriteTools = false,
                MaxToolRounds = 4
            });

            var settingsValidator = new SystemSettingValidator(
            [
                new SettingDefinition(AgentsModule.SettingMaxToolRounds, "4", "integer", "Max rounds", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(AgentsModule.SettingRequireApprovalForWriteTools, "false", "boolean", "HITL", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(AgentsModule.SettingContextCompactionEnabled, "false", "boolean", "Compaction", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(AgentsModule.SettingCompactionTokenBudget, "12000", "integer", "Budget", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(AgentsModule.SettingAutoDiagnoseAlerts, "false", "boolean", "Auto diagnose", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(AgentsModule.SettingOutputRedactionEnabled, "false", "boolean", "Redaction", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(AgentsModule.SettingDailyUserTokenBudget, "0", "integer", "User budget", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(AgentsModule.SettingDailyGlobalTokenBudget, "0", "integer", "Global budget", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(AgentsModule.SettingFollowUpSuggestionsEnabled, "true", "boolean", "Suggestions", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
            ]);

            var registrations = new List<AgentRegistration>
            {
                new(
                    new AgentDefinition(
                        AgentsModule.OpsTroubleshooterAgentName,
                        "系统运维排查助手",
                        "Ops assistant",
                        "You are an ops troubleshooter.",
                        null,
                        ["Check ops"],
                        Icon: "RobotOutlined",
                        Category: "operations",
                        DefaultAllowedTools: []),
                    new AgentCapabilities(AllowMcpTools: false, AllowHistoricalKnowledgeRag: false, AllowDatabaseSkills: false, AllowTodoTracking: false, AllowContextCompaction: false),
                    AgentsModule.ModuleKey)
            };

            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<TimeProvider>(clock);
            services.AddSingleton<IOptionsMonitor<AgentProviderOptions>>(agentOptions);
            services.AddSingleton(settingsValidator);
            services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
            services.AddSingleton<IAgentChatClientFactory>(new FakeChatClientFactory(chatClient));
            services.AddSingleton<IMcpClientConnector>(new EmptyMcpConnector());
            services.AddSingleton<IHttpClientFactory>(new StubHttpClientFactory());
            services.AddSingleton<IEnumerable<AgentRegistration>>(registrations);
            services.AddSingleton<IEnumerable<IAgentToolCatalogProvider>>(Array.Empty<IAgentToolCatalogProvider>());
            services.AddSingleton<IEnumerable<IAgentToolProvider>>(Array.Empty<IAgentToolProvider>());
            services.AddSingleton<IEnumerable<IAgentContextEnricher>>(Array.Empty<IAgentContextEnricher>());

            services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
            services.AddScoped<IAuthorizationScopeService, AuthorizationScopeService>();
            services.AddScoped<ISystemSettingsReader, EfSystemSettingsReader>();
            services.AddScoped<AgentProviderService>();
            services.AddScoped<AgentMcpServerService>();
            services.AddScoped<AgentUsageService>();
            services.AddScoped<AgentRuntimeService>();
            services.AddSingleton<AgentBackgroundRunManager>();

            var root = services.BuildServiceProvider();
            return Task.FromResult(new ChatTestHarness
            {
                RootProvider = root,
                ScopeFactory = root.GetRequiredService<IServiceScopeFactory>(),
                BackgroundRunManager = root.GetRequiredService<AgentBackgroundRunManager>()
            });
        }

        public async Task<Guid> SeedUserAsync(string userName, string[] permissions)
        {
            using var scope = ScopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userId = Guid.NewGuid();
            var roleId = Guid.NewGuid();

            db.Users.Add(new ApplicationUser
            {
                Id = userId,
                UserName = userName,
                NormalizedUserName = userName.ToUpperInvariant(),
                DisplayName = userName,
                IsActive = true
            });
            db.Roles.Add(new ApplicationRole
            {
                Id = roleId,
                Name = $"role-{userName}",
                NormalizedName = $"ROLE-{userName.ToUpperInvariant()}"
            });
            db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = userId, RoleId = roleId });
            foreach (var perm in permissions)
            {
                db.RolePermissionGrants.Add(new RolePermissionGrant
                {
                    RoleId = roleId,
                    PermissionCode = perm
                });
            }

            await db.SaveChangesAsync();
            return userId;
        }

        public async Task RunChatTurnAsync(Guid userId, Guid sessionId, SendAgentMessageRequest req)
        {
            using var scope = ScopeFactory.CreateScope();
            var rt = scope.ServiceProvider.GetRequiredService<AgentRuntimeService>();
            var prepared = await rt.PrepareMessageRunAsync(userId, sessionId, req, CancellationToken.None);
            await foreach (var _ in rt.ExecutePreparedRunStreamingAsync(prepared, "trace-chat", CancellationToken.None))
            {
            }
        }

        public async Task RunReloadTurnAsync(Guid userId, Guid sessionId, Guid messageId, string rowVersion)
        {
            using var scope = ScopeFactory.CreateScope();
            var rt = scope.ServiceProvider.GetRequiredService<AgentRuntimeService>();
            var prepared = await rt.PrepareReloadRunAsync(userId, sessionId, messageId, new ReloadAgentMessageRequest(rowVersion), CancellationToken.None);
            await foreach (var _ in rt.ExecutePreparedRunStreamingAsync(prepared, "trace-reload", CancellationToken.None))
            {
            }
        }

        public async Task RunEditTurnAsync(Guid userId, Guid sessionId, Guid messageId, string newText, string rowVersion)
        {
            using var scope = ScopeFactory.CreateScope();
            var rt = scope.ServiceProvider.GetRequiredService<AgentRuntimeService>();
            var prepared = await rt.PrepareEditRunAsync(userId, sessionId, messageId, new EditAgentMessageRequest(newText, rowVersion), CancellationToken.None);
            await foreach (var _ in rt.ExecutePreparedRunStreamingAsync(prepared, "trace-edit", CancellationToken.None))
            {
            }
        }

        public async Task<AgentSessionDetailDto> GetDetailAsync(Guid userId, Guid sessionId)
        {
            using var scope = ScopeFactory.CreateScope();
            var rt = scope.ServiceProvider.GetRequiredService<AgentRuntimeService>();
            return await rt.GetSessionDetailAsync(userId, sessionId, CancellationToken.None);
        }

        public async ValueTask DisposeAsync()
        {
            BackgroundRunManager.Dispose();
            await RootProvider.DisposeAsync();
        }
    }

    private sealed class DelegatingFakeChatClient(
        Func<IEnumerable<ChatMessage>, ChatOptions?, CancellationToken, Task<ChatResponse>> handler) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            handler(messages, options, cancellationToken);

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var resp = await handler(messages, options, cancellationToken);
            yield return new ChatResponseUpdate(ChatRole.Assistant, resp.Text);
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FlexibleFakeChatClient(
        Func<IReadOnlyList<ChatMessage>, ChatOptions?, IReadOnlyList<ChatResponseUpdate>> responder) : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var updates = responder(messages.ToList(), options);
            var text = string.Concat(updates.Select(u => u.Text));
            return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            foreach (var u in responder(messages.ToList(), options))
            {
                yield return u;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class AsyncStreamingFakeChatClient(
        Func<IReadOnlyList<ChatMessage>, ChatOptions?, CancellationToken, Task<IReadOnlyList<ChatResponseUpdate>>> asyncResponder,
        string? yieldBeforeWait) : IChatClient
    {
        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            var updates = await asyncResponder(messages.ToList(), options, cancellationToken);
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, string.Concat(updates.Select(u => u.Text))));
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            if (!string.IsNullOrEmpty(yieldBeforeWait) && options?.ResponseFormat is null)
            {
                yield return new ChatResponseUpdate(ChatRole.Assistant, yieldBeforeWait);
            }

            var updates = await asyncResponder(messages.ToList(), options, cancellationToken);
            foreach (var u in updates)
            {
                yield return u;
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class FakeChatClientFactory(IChatClient client) : IAgentChatClientFactory
    {
        public AgentClientResolution Resolve(string? modelOverride = null) =>
            new(true, AgentProviders.OpenAICompatible, modelOverride ?? "gpt-4.1-mini", "api.openai.com", null, client);

        public AgentClientResolution Resolve(AgentClientDescriptor descriptor) =>
            new(true, descriptor.Provider, descriptor.Model, "api.openai.com", null, client);
    }

    private sealed class EmptyMcpConnector : IMcpClientConnector
    {
        public Task<McpServerConnection> ConnectAndListToolsAsync(McpServerConnectionSpec spec, CancellationToken ct) =>
            Task.FromResult(new McpServerConnection(null, null, []));
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
