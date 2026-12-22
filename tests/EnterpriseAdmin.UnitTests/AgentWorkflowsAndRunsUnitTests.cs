using System.Runtime.CompilerServices;
using EnterpriseAdmin.Agents.Clients;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Mcp;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Agents.Workflows;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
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
using Microsoft.Agents.AI.Workflows;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace EnterpriseAdmin.UnitTests;

public sealed class AgentWorkflowsAndRunsUnitTests
{
    [Fact]
    public void MultiAgentWorkflowFactory_BuildsAllFourPatterns_AndGeneratesMermaid()
    {
        var chatClient = new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]);
        var userCtx = new FakeUserContext();

        AIAgent MakeAgent(string id) => EnterpriseAgentFactory.CreateAgent(
            chatClient,
            userCtx,
            new EnterpriseAgentCreationOptions(
                Name: id,
                Description: $"desc-{id}",
                Instructions: "Be concise.",
                Tools: [],
                EnableOpenTelemetry: false,
                EnableSensitiveDataRedaction: false,
                AgentId: id));

        var nodes = new List<(WorkflowNodeSpec Spec, AIAgent Agent)>
        {
            (new WorkflowNodeSpec("node_a", "ops-troubleshooter", "Stage A", null, false, null), MakeAgent("node_a")),
            (new WorkflowNodeSpec("node_b", "audit-compliance-analyst", "Stage B", null, true, "Approve stage B?"), MakeAgent("node_b")),
        };

        foreach (var pattern in new[]
        {
            MultiAgentWorkflowPatterns.Sequential,
            MultiAgentWorkflowPatterns.Concurrent,
            MultiAgentWorkflowPatterns.Handoff,
            MultiAgentWorkflowPatterns.GroupChat,
        })
        {
            var edges = pattern == MultiAgentWorkflowPatterns.Handoff
                ? new List<WorkflowEdgeSpec> { new("node_a", "node_b", "escalate") }
                : [];
            var wf = MultiAgentWorkflowFactory.BuildWorkflow($"wf-{pattern.ToLowerInvariant()}", pattern, nodes, edges, maxIterations: 4);
            var mermaid = wf.ToMermaidString();
            Assert.False(string.IsNullOrWhiteSpace(mermaid));
            Assert.Contains("node_a", mermaid, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task AgentBackgroundRunManager_PersistsEvents_ReplaysStrictlyAfterSeq_EnforcesOwnership_AndCancels()
    {
        await using var harness = await WorkflowTestHarness.CreateAsync(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]);
        var ownerId = await harness.SeedUserAsync("owner", [AgentsModule.Chat]);
        var outsiderId = await harness.SeedUserAsync("outsider", [AgentsModule.Chat]);

        var started = await harness.BackgroundRunManager.CreateAndLaunchExternalRunAsync(
            runKind: AgentBackgroundRunKinds.WorkflowRun,
            sessionId: null,
            workflowRunId: null,
            userId: ownerId,
            userDisplayName: "owner",
            agentName: "ops-incident-war-room",
            traceId: "trace-bg-1",
            runner: async (emitter, ct) =>
            {
                await emitter.PublishAsync("workflow_started", new { step = 1 }, ct);
                await emitter.PublishAsync("text_delta", new { delta = "chunk-1" }, ct);
                await emitter.PublishAsync("text_delta", new { delta = "chunk-2" }, ct);
                await emitter.PublishAsync("workflow_stage_started", new { nodeId = "n2" }, ct);
                await emitter.PublishAsync("workflow_completed", new { ok = true }, ct);
                return AgentBackgroundRunStatuses.Completed;
            },
            ct: CancellationToken.None);

        // Wait for detached run to finish
        AgentBackgroundRunDto finalState = await WaitUntilAsync(
            () => harness.BackgroundRunManager.GetRunAsync(ownerId, started.Id, CancellationToken.None),
            r => r.Status == AgentBackgroundRunStatuses.Completed);

        Assert.Equal(AgentBackgroundRunStatuses.Completed, finalState.Status);
        // Consecutive text_delta chunks are coalesced into 1 persisted frame => 4 total events
        Assert.Equal(4, finalState.LastEventSeq);

        // Replay strictly afterSeq = 2 -> must receive only seq > 2 with zero duplicates
        var replayed = new List<int>();
        await foreach (var evt in harness.BackgroundRunManager.SubscribeEventsAsync(ownerId, started.Id, afterSeq: 2, CancellationToken.None))
        {
            replayed.Add(evt.Seq);
        }

        Assert.Equal([3, 4], replayed);

        // Unauthorized outsider must be rejected
        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            harness.BackgroundRunManager.GetRunAsync(outsiderId, started.Id, CancellationToken.None));
        Assert.Equal("AGENT_RUN_NOT_FOUND", ex.Code);

        // Explicit cancel terminates a long-running detached task
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellable = await harness.BackgroundRunManager.CreateAndLaunchExternalRunAsync(
            runKind: AgentBackgroundRunKinds.WorkflowRun,
            sessionId: null,
            workflowRunId: null,
            userId: ownerId,
            userDisplayName: "owner",
            agentName: "slow-wf",
            traceId: "trace-cancel",
            runner: async (emitter, runCt) =>
            {
                await emitter.PublishAsync("workflow_started", new { ok = true }, runCt);
                gate.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(30), runCt);
                return AgentBackgroundRunStatuses.Completed;
            },
            ct: CancellationToken.None);

        await gate.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await harness.BackgroundRunManager.CancelRunAsync(ownerId, cancellable.Id, CancellationToken.None);

        var cancelledState = await WaitUntilAsync(
            () => harness.BackgroundRunManager.GetRunAsync(ownerId, cancellable.Id, CancellationToken.None),
            r => r.Status == AgentBackgroundRunStatuses.Cancelled);
        Assert.Equal(AgentBackgroundRunStatuses.Cancelled, cancelledState.Status);
    }

    [Fact]
    public async Task AgentWorkflowService_BuiltInSeeding_CrudClone_AndBuiltInDeleteGuard()
    {
        await using var harness = await WorkflowTestHarness.CreateAsync(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]);
        var adminId = await harness.SeedUserAsync("wfadmin", [AgentsModule.Chat, AgentsModule.Manage]);

        using var scope = harness.ScopeFactory.CreateScope();
        var svc = scope.ServiceProvider.GetRequiredService<AgentWorkflowService>();

        var list = await svc.ListWorkflowsAsync(adminId, includeDisabled: true, CancellationToken.None);
        Assert.Contains(list, w => w.Slug == AgentWorkflowService.BuiltInWarRoomSlug && w.IsBuiltIn && w.HasApprovalGate);
        Assert.Contains(list, w => w.Slug == AgentWorkflowService.BuiltInTriageHandoffSlug && w.IsBuiltIn);

        var builtIn = list.First(w => w.Slug == AgentWorkflowService.BuiltInWarRoomSlug);

        // Built-in templates cannot be deleted
        var deleteEx = await Assert.ThrowsAsync<ApiException>(() =>
            svc.DeleteWorkflowAsync(adminId, builtIn.Id, "trace-del", CancellationToken.None));
        Assert.Equal("AGENT_WORKFLOW_BUILTIN_PROTECTED", deleteEx.Code);

        // Cloning a built-in creates a deletable custom workflow
        var cloned = await svc.CloneWorkflowAsync(adminId, builtIn.Id, new CloneAgentWorkflowRequest("custom-war-room", "自定义指挥室"), "trace-clone", CancellationToken.None);
        Assert.False(cloned.IsBuiltIn);
        Assert.Equal("custom-war-room", cloned.Slug);

        await svc.DeleteWorkflowAsync(adminId, cloned.Id, "trace-del-custom", CancellationToken.None);
        var afterDelete = await svc.ListWorkflowsAsync(adminId, includeDisabled: true, CancellationToken.None);
        Assert.DoesNotContain(afterDelete, w => w.Id == cloned.Id);
    }

    [Fact]
    public async Task AgentWorkflowService_SequentialStageApprovalGate_PausesPersistsCheckpoint_AndResumesToCompletion()
    {
        var callCount = 0;
        await using var harness = await WorkflowTestHarness.CreateAsync(_ =>
        {
            var n = Interlocked.Increment(ref callCount);
            return n == 1
                ? [new ChatResponseUpdate(ChatRole.Assistant, "阶段一运维诊断：检测到数据库连接池饱和。")]
                : [new ChatResponseUpdate(ChatRole.Assistant, "阶段二合规复核：审批已放行，已生成最终处置报告。")];
        });

        var adminId = await harness.SeedUserAsync("warroom_user", [AgentsModule.Chat, AgentsModule.Manage]);

        Guid workflowId;
        Guid workflowRunId;
        using (var scope = harness.ScopeFactory.CreateScope())
        {
            var svc = scope.ServiceProvider.GetRequiredService<AgentWorkflowService>();
            var list = await svc.ListWorkflowsAsync(adminId, includeDisabled: true, CancellationToken.None);
            workflowId = list.First(w => w.Slug == AgentWorkflowService.BuiltInWarRoomSlug).Id;

            var started = await svc.StartRunAsync(
                adminId,
                workflowId,
                new StartAgentWorkflowRunRequest("排查数据库连接池饱和告警"),
                "trace-wf-start",
                CancellationToken.None);
            workflowRunId = started.Id;
        }

        // Wait for stage 1 to finish and pause at the HITL approval gate before stage 2
        var paused = await WaitUntilAsync(async () =>
        {
            using var s = harness.ScopeFactory.CreateScope();
            return await s.ServiceProvider.GetRequiredService<AgentWorkflowService>()
                .GetRunDetailAsync(adminId, workflowRunId, CancellationToken.None);
        }, r => r.Status == AgentBackgroundRunStatuses.WaitingApproval || r.Status == AgentBackgroundRunStatuses.Failed);

        Assert.True(
            paused.Status == AgentBackgroundRunStatuses.WaitingApproval,
            $"Expected WaitingApproval, got {paused.Status} ({paused.ErrorCode}: {paused.ErrorMessage})");
        Assert.NotNull(paused.PendingApproval);
        Assert.Equal("StageGate", paused.PendingApproval!.Kind);
        Assert.NotEmpty(paused.Checkpoints);
        Assert.False(string.IsNullOrWhiteSpace(paused.LatestCheckpointId));

        // Submit human approval from a brand-new DI scope -> rehydrates from persisted Checkpoint!
        using (var approveScope = harness.ScopeFactory.CreateScope())
        {
            var svc = approveScope.ServiceProvider.GetRequiredService<AgentWorkflowService>();
            await svc.SubmitApprovalAsync(
                adminId,
                workflowRunId,
                new SubmitWorkflowApprovalRequest(
                    RequestId: paused.PendingApproval.RequestId,
                    Approved: true,
                    Reason: "核查通过，继续执行第二阶段",
                    RowVersion: paused.RowVersion),
                "trace-wf-approve",
                CancellationToken.None);
        }

        var completed = await WaitUntilAsync(async () =>
        {
            using var s = harness.ScopeFactory.CreateScope();
            return await s.ServiceProvider.GetRequiredService<AgentWorkflowService>()
                .GetRunDetailAsync(adminId, workflowRunId, CancellationToken.None);
        }, r => r.Status is AgentBackgroundRunStatuses.Completed or AgentBackgroundRunStatuses.Failed);

        Assert.Equal(AgentBackgroundRunStatuses.Completed, completed.Status);
        Assert.Null(completed.PendingApproval);
        Assert.Contains("最终处置报告", completed.FinalOutputMarkdown ?? string.Empty, StringComparison.Ordinal);
        Assert.True(completed.Checkpoints.Count >= paused.Checkpoints.Count);
    }

    [Fact]
    public async Task PostgresWorkflowCheckpointStore_RetrieveCheckpoint_NormalizesJsonbReorderedMetadataKeys()
    {
        await using var harness = await WorkflowTestHarness.CreateAsync(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]);
        var runId = Guid.CreateVersion7();
        var checkpointId = "cp-jsonb-reordered-1";

        // Simulate PostgreSQL jsonb key reordering where "$type" (len 5) is pushed after shorter keys ("text", "role").
        const string reorderedPayload =
            """{"role":"assistant","contents":[{"text":"hello","$type":"text"},{"name":"evict_cache","callId":"c1","$type":"functionCall"}],"$type":"chatMessage"}""";

        using (var scope = harness.ScopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.AgentWorkflowCheckpoints.Add(new AgentWorkflowCheckpointRecord
            {
                Id = Guid.CreateVersion7(),
                WorkflowRunId = runId,
                CheckpointId = checkpointId,
                StepIndex = 1,
                ExecutorId = "node_a",
                PayloadJson = reorderedPayload,
                CreatedAtUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        var store = new PostgresWorkflowCheckpointStore(harness.ScopeFactory, TimeProvider.System);
        var retrieved = await store.RetrieveCheckpointAsync(
            runId.ToString("D"),
            new CheckpointInfo(runId.ToString("D"), checkpointId));

        // Verify "$type" is moved back to the first property on root and nested objects so System.Text.Json polymorphic deserialization succeeds.
        Assert.Equal("$type", retrieved.EnumerateObject().First().Name);
        var contents = retrieved.GetProperty("contents").EnumerateArray().ToList();
        Assert.Equal(2, contents.Count);
        Assert.Equal("$type", contents[0].EnumerateObject().First().Name);
        Assert.Equal("$type", contents[1].EnumerateObject().First().Name);
    }

    [Fact]
    public void MultiAgentWorkflowFactory_Handoff_UsesEdgeConditionLabelsAndReturnToPrevious()
    {
        var userCtx = new FakeUserContext();
        var chatClient = new ScriptedChatClient(_ => [new ChatResponseUpdate(ChatRole.Assistant, "ok")]);
        AIAgent Make(string id) => EnterpriseAgentFactory.CreateAgent(
            chatClient,
            userCtx,
            new EnterpriseAgentCreationOptions(id, $"desc-{id}", "Be concise.", [], EnableOpenTelemetry: false, EnableSensitiveDataRedaction: false, AgentId: id));

        var nodes = new List<(WorkflowNodeSpec Spec, AIAgent Agent)>
        {
            (new WorkflowNodeSpec("intake", "ops-troubleshooter", "Intake"), Make("intake")),
            (new WorkflowNodeSpec("audit", "audit-compliance-analyst", "Audit"), Make("audit"))
        };
        var edges = new List<WorkflowEdgeSpec>
        {
            new("intake", "audit", "Route audit & permission compliance inquiries"),
            new("audit", "intake", "Return for operational remediation")
        };

        var wf = MultiAgentWorkflowFactory.BuildWorkflow("wf-handoff-reasons", MultiAgentWorkflowPatterns.Handoff, nodes, edges);
        Assert.False(string.IsNullOrWhiteSpace(wf.ToMermaidString()));
    }

    private static async Task<T> WaitUntilAsync<T>(Func<Task<T>> poll, Func<T, bool> predicate, int timeoutSeconds = 10)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        T last = default!;
        while (DateTime.UtcNow < deadline)
        {
            last = await poll();
            if (predicate(last))
            {
                return last;
            }

            await Task.Delay(50);
        }

        return last;
    }

    private sealed class WorkflowTestHarness : IAsyncDisposable
    {
        public required ServiceProvider RootProvider { get; init; }
        public required IServiceScopeFactory ScopeFactory { get; init; }
        public required AgentBackgroundRunManager BackgroundRunManager { get; init; }

        public static Task<WorkflowTestHarness> CreateAsync(Func<IReadOnlyList<ChatMessage>, IReadOnlyList<ChatResponseUpdate>> responder)
        {
            var dbName = $"agent-wf-tests-{Guid.NewGuid():N}";
            var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
            var chatClient = new ScriptedChatClient(responder);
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
                new SettingDefinition(AgentsModule.SettingContextCompactionEnabled, "true", "boolean", "Compaction", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(AgentsModule.SettingCompactionTokenBudget, "12000", "integer", "Budget", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(AgentsModule.SettingOutputRedactionEnabled, "false", "boolean", "Redaction", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(AgentsModule.SettingDailyUserTokenBudget, "0", "integer", "User budget", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
                new SettingDefinition(AgentsModule.SettingDailyGlobalTokenBudget, "0", "integer", "Global budget", v => v, "Invalid", AgentsModule.SettingGroup, ModuleKey: AgentsModule.ModuleKey),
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
                    AgentsModule.ModuleKey),
                new(
                    new AgentDefinition(
                        "audit-compliance-analyst",
                        "安全与审计合规分析师",
                        "Audit compliance analyst",
                        "You are an audit compliance analyst.",
                        null,
                        ["Check audit"],
                        Icon: "SafetyCertificateOutlined",
                        Category: "compliance",
                        DefaultAllowedTools: []),
                    new AgentCapabilities(AllowMcpTools: false, AllowHistoricalKnowledgeRag: false, AllowDatabaseSkills: false, AllowTodoTracking: false, AllowContextCompaction: false),
                    AgentsModule.ModuleKey),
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
            services.AddScoped<AgentSkillService>();
            services.AddScoped<AgentUsageService>();
            services.AddScoped<AgentDefinitionService>();
            services.AddScoped<AgentRuntimeService>();
            services.AddSingleton<AgentBackgroundRunManager>();
            services.AddScoped<AgentWorkflowService>();

            var root = services.BuildServiceProvider();
            return Task.FromResult(new WorkflowTestHarness
            {
                RootProvider = root,
                ScopeFactory = root.GetRequiredService<IServiceScopeFactory>(),
                BackgroundRunManager = root.GetRequiredService<AgentBackgroundRunManager>()
            });
        }

        public async Task<Guid> SeedUserAsync(string userName, IReadOnlyList<string> permissions)
        {
            using var scope = ScopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var roleId = Guid.CreateVersion7();
            var userId = Guid.CreateVersion7();
            var roleName = $"Role_{userName}";

            db.Roles.Add(new ApplicationRole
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

            db.Users.Add(new ApplicationUser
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

            db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = userId, RoleId = roleId });
            await db.SaveChangesAsync();
            return userId;
        }

        public async ValueTask DisposeAsync()
        {
            await BackgroundRunManager.StopAsync(CancellationToken.None);
            await RootProvider.DisposeAsync();
        }
    }

    private sealed class FakeUserContext : IAgentUserContext
    {
        public Guid UserId { get; } = Guid.CreateVersion7();
        public string UserName => "tester";
        public string DisplayName => "Tester";
        public string TenantId => "default";
        public Guid? DepartmentId => null;
        public string TraceId => "trace-test";
        public IReadOnlySet<string> Permissions { get; } = new HashSet<string> { AgentsModule.Chat, AgentsModule.Manage };
        public bool HasPermission(string permissionCode) => Permissions.Contains(permissionCode);
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    private sealed class FakeChatClientFactory(IChatClient client) : IAgentChatClientFactory
    {
        public AgentClientResolution Resolve(string? modelOverride = null) =>
            new(true, AgentProviders.OpenAICompatible, modelOverride ?? "fake-model", "localhost", null, client);

        public AgentClientResolution Resolve(AgentClientDescriptor descriptor) =>
            new(true, descriptor.Provider, descriptor.Model, "localhost", null, client);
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

    private sealed class ScriptedChatClient(Func<IReadOnlyList<ChatMessage>, IReadOnlyList<ChatResponseUpdate>> responder) : IChatClient
    {
        public ChatClientMetadata Metadata { get; } = new("Scripted");

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var updates = responder(messages.ToList());
            return Task.FromResult(updates.ToChatResponse());
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var updates = responder(messages.ToList());
            foreach (var update in updates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return update;
                await Task.Yield();
            }
        }

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceType == typeof(IChatClient) ? this : null;

        public void Dispose()
        {
        }
    }
}
