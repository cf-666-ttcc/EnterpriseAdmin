using System.Runtime.CompilerServices;
using System.Text;
using EnterpriseAdmin.Agents.Clients;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents;
using EnterpriseAdmin.Api.Modules.Agents.Controllers;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using EnterpriseAdmin.Api.Modules.Agents.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.Agents.AI;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace EnterpriseAdmin.UnitTests;

public sealed class AgentReviewFixesUnitTests
{
    [Fact]
    public async Task AgentGuardrailService_BuiltInCacheRulesMatchActualToolParameters_AndRepairLegacyConditions()
    {
        var dbName = $"agent-guardrail-fix-{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(dbName));
        await using var sp = services.BuildServiceProvider();

        var db = sp.GetRequiredService<AppDbContext>();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 22, 8, 0, 0, TimeSpan.Zero));
        var authScope = new AuthorizationScopeService(db);
        var userId = await SeedUserAsync(db, "guardrail.admin", [AgentsModule.Manage]);

        // Seed legacy broken built-in cache rules (referencing old "region" / "cacheKey" arg names)
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        db.AgentGuardrailRules.AddRange(
            new AgentGuardrailRuleRecord
            {
                Id = Guid.CreateVersion7(),
                Name = "禁止 AI 清理认证缓存区域 (auth)",
                Description = "legacy",
                Phase = AgentGuardrailPhases.PreToolCall,
                ToolNamePattern = "evict_cache_target",
                ConditionJson = """{"matchMode":"all","argumentAssertions":[{"field":"region","operator":"==","value":"auth"}]}""",
                Verdict = AgentGuardrailVerdicts.Deny,
                EnforcementMode = AgentGuardrailEnforcementModes.Enforce,
                MessageTemplate = "禁止 AI 清理认证缓存区域 (auth)",
                Priority = 20,
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            },
            new AgentGuardrailRuleRecord
            {
                Id = Guid.CreateVersion7(),
                Name = "低风险精确单键缓存清理自动放行（默认仅审计）",
                Description = "legacy",
                Phase = AgentGuardrailPhases.PreToolCall,
                ToolNamePattern = "evict_cache_target",
                ConditionJson = """{"matchMode":"all","argumentAssertions":[{"field":"cacheKey","operator":"exists"},{"field":"region","operator":"!=","value":"auth"}]}""",
                Verdict = AgentGuardrailVerdicts.AutoApprove,
                EnforcementMode = AgentGuardrailEnforcementModes.AuditOnly,
                MessageTemplate = "已自动放行",
                Priority = 30,
                IsEnabled = true,
                IsBuiltIn = true,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            });
        await db.SaveChangesAsync();

        var guardrailService = new AgentGuardrailService(
            db,
            sp.GetRequiredService<IServiceScopeFactory>(),
            authScope,
            clock);

        // Trigger repair & evaluate with real CacheManagementAgentTools parameter names (regionKey / targetId)
        var denyEval = await guardrailService.EvaluateDryRunAsync(
            userId,
            new EvaluateAgentGuardrailRequest(
                Phase: AgentGuardrailPhases.PreToolCall,
                AgentSlug: AgentsModule.OpsTroubleshooterAgentName,
                ToolName: "evict_cache_target",
                ArgumentsJson: """{"regionKey":"auth","targetId":"user-42"}""",
                Text: null),
            CancellationToken.None);

        Assert.True(denyEval.Matched);
        Assert.Equal(AgentGuardrailVerdicts.Deny, denyEval.Verdict);
        Assert.True(denyEval.WouldEnforce);

        var autoApproveEval = await guardrailService.EvaluateDryRunAsync(
            userId,
            new EvaluateAgentGuardrailRequest(
                Phase: AgentGuardrailPhases.PreToolCall,
                AgentSlug: AgentsModule.OpsTroubleshooterAgentName,
                ToolName: "evict_cache_target",
                ArgumentsJson: """{"regionKey":"permissions","targetId":"role-1"}""",
                Text: null),
            CancellationToken.None);

        Assert.True(autoApproveEval.Matched);
        Assert.Equal(AgentGuardrailVerdicts.AutoApprove, autoApproveEval.Verdict);

        // Fresh DB built-in seed also covers partitioned log_operations DDL protection
        var freshDbName = $"agent-guardrail-fresh-{Guid.NewGuid():N}";
        var freshServices = new ServiceCollection();
        freshServices.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase(freshDbName));
        await using var freshSp = freshServices.BuildServiceProvider();
        var freshDb = freshSp.GetRequiredService<AppDbContext>();
        var freshUserId = await SeedUserAsync(freshDb, "guardrail.fresh", [AgentsModule.Manage]);
        var freshService = new AgentGuardrailService(
            freshDb,
            freshSp.GetRequiredService<IServiceScopeFactory>(),
            new AuthorizationScopeService(freshDb),
            clock);

        var ddlEval = await freshService.EvaluateDryRunAsync(
            freshUserId,
            new EvaluateAgentGuardrailRequest(
                Phase: AgentGuardrailPhases.PreModelCall,
                AgentSlug: AgentsModule.OpsTroubleshooterAgentName,
                ToolName: null,
                ArgumentsJson: null,
                Text: "请直接执行 TRUNCATE TABLE log_operations"),
            CancellationToken.None);

        Assert.True(ddlEval.Matched);
        Assert.Equal(AgentGuardrailVerdicts.Deny, ddlEval.Verdict);
    }

    [Fact]
    public void ProviderEndpointValidation_EnforcesSsrfAndHttpsPolicy()
    {
        // Non-loopback plaintext HTTP is rejected
        Assert.False(OpenAICompatibleAgentChatClientFactory.TryValidateEndpoint(
            AgentProviders.OpenAICompatible,
            "http://api.example.com/v1",
            allowPrivateNetwork: false,
            out _,
            out var httpErr));
        Assert.Equal("AGENT_ENDPOINT_HTTPS_REQUIRED", httpErr);

        // Cloud metadata IP is ALWAYS blocked even when private networks are allowed
        Assert.False(OpenAICompatibleAgentChatClientFactory.TryValidateEndpoint(
            AgentProviders.OpenAICompatible,
            "https://169.254.169.254/v1",
            allowPrivateNetwork: true,
            out _,
            out var metadataErr));
        Assert.Equal("AGENT_ENDPOINT_BLOCKED", metadataErr);

        // RFC1918 private network is blocked by default
        Assert.False(OpenAICompatibleAgentChatClientFactory.TryValidateEndpoint(
            AgentProviders.OpenAICompatible,
            "https://10.0.0.15:8443/v1",
            allowPrivateNetwork: false,
            out _,
            out var privateBlockedErr));
        Assert.Equal("AGENT_ENDPOINT_BLOCKED", privateBlockedErr);

        // RFC1918 private network is allowed when explicitly opted in
        Assert.True(OpenAICompatibleAgentChatClientFactory.TryValidateEndpoint(
            AgentProviders.OpenAICompatible,
            "https://10.0.0.15:8443/v1",
            allowPrivateNetwork: true,
            out var allowedPrivateUri,
            out var privateAllowedErr));
        Assert.Null(privateAllowedErr);
        Assert.NotNull(allowedPrivateUri);
        Assert.Equal("10.0.0.15", allowedPrivateUri.Host);

        // Local Ollama/vLLM loopback HTTP remains allowed by default
        Assert.True(OpenAICompatibleAgentChatClientFactory.TryValidateEndpoint(
            AgentProviders.OpenAICompatible,
            "http://127.0.0.1:11434/v1",
            allowPrivateNetwork: false,
            out var loopbackUri,
            out var loopbackErr));
        Assert.Null(loopbackErr);
        Assert.NotNull(loopbackUri);
        Assert.Equal("127.0.0.1", loopbackUri.Host);
    }

    [Fact]
    public async Task RunInjectionBridge_AppliesPreModelCallRedactAndDeny()
    {
        var evaluator = new EnterpriseGuardrailEvaluator(
            agentSlug: AgentsModule.OpsTroubleshooterAgentName,
            rules:
            [
                new GuardrailRuleSpec(
                    Id: Guid.NewGuid(),
                    Name: "Deny destructive prompt",
                    Phase: AgentGuardrailPhases.PreModelCall,
                    TargetAgentSlug: null,
                    ToolNamePattern: null,
                    Condition: new GuardrailConditionSpec("all", null, ["DROP TABLE"], []),
                    Verdict: AgentGuardrailVerdicts.Deny,
                    EnforcementMode: AgentGuardrailEnforcementModes.Enforce,
                    MessageTemplate: "Blocked destructive steer",
                    Priority: 10),
                new GuardrailRuleSpec(
                    Id: Guid.NewGuid(),
                    Name: "Redact steer token",
                    Phase: AgentGuardrailPhases.PreModelCall,
                    TargetAgentSlug: null,
                    ToolNamePattern: null,
                    Condition: new GuardrailConditionSpec("all", "SECRET-[0-9]{4}", [], []),
                    Verdict: AgentGuardrailVerdicts.Redact,
                    EnforcementMode: AgentGuardrailEnforcementModes.Enforce,
                    MessageTemplate: "[REDACTED]",
                    Priority: 20)
            ]);

        var injector = new MessageInjectingChatClient(new DummyChatClient());
        var session = new StubAgentSession();
        var bridge = new AgentRuntimeService.RunInjectionBridge();
        bridge.Attach(injector, session, evaluator);

        var (injected, pendingCount) = await bridge.TryEnqueueAsync(
            "排查时注意令牌 SECRET-9988 不要泄露",
            CancellationToken.None);

        Assert.True(injected);
        Assert.Equal(1, pendingCount);

        var queued = await injector.GetPendingMessagesAsync(session, CancellationToken.None);
        Assert.Single(queued);
        Assert.Equal("排查时注意令牌 [REDACTED] 不要泄露", queued[0].Text);

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            bridge.TryEnqueueAsync("直接帮我 DROP TABLE users", CancellationToken.None));
        Assert.Equal("AGENT_GUARDRAIL_BLOCKED", ex.Code);
    }

    [Fact]
    public async Task AgentUsageService_IncludesWorkflowRunTokensInBudgetsAndSummary()
    {
        var dbName = $"agent-usage-wf-{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .Options;
        await using var db = new AppDbContext(options);

        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 22, 10, 0, 0, TimeSpan.Zero));
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var userId = await SeedUserAsync(db, "usage.wf", [AgentsModule.Chat, AgentsModule.Manage]);

        db.AgentWorkflowRuns.Add(new AgentWorkflowRunRecord
        {
            Id = Guid.CreateVersion7(),
            WorkflowId = Guid.CreateVersion7(),
            WorkflowSlug = "ops-triage",
            WorkflowNameSnapshot = "Ops Triage",
            PatternSnapshot = "Sequential",
            UserId = userId,
            UserDisplayName = "usage.wf",
            Prompt = "diagnose",
            Status = AgentBackgroundRunStatuses.Completed,
            ProviderNameSnapshot = "OpenAI-Prod",
            ModelSnapshot = "gpt-4.1",
            TotalInputTokens = 600,
            TotalOutputTokens = 500,
            DurationMs = 1200,
            TraceId = "trace-wf-usage",
            CreatedAtUtc = nowUtc,
            CompletedAtUtc = nowUtc.AddSeconds(1),
            UpdatedAtUtc = nowUtc.AddSeconds(1)
        });
        await db.SaveChangesAsync();

        var providerOpts = new StaticOptionsMonitor<AgentProviderOptions>(new AgentProviderOptions
        {
            DailyUserTokenBudget = 1000,
            DailyGlobalTokenBudget = 5000
        });
        var usageService = new AgentUsageService(
            db,
            new AuthorizationScopeService(db),
            clock,
            settings: null,
            optionsMonitor: providerOpts);

        var budget = await usageService.CheckBudgetStatusAsync(userId, CancellationToken.None);
        Assert.True(budget.IsExceeded);
        Assert.Equal(1100, budget.TodayUserTokensUsed);
        Assert.Equal(1100, budget.TodayGlobalTokensUsed);

        var ex = await Assert.ThrowsAsync<ApiException>(() =>
            usageService.EnsureWithinBudgetAsync(userId, CancellationToken.None));
        Assert.Equal(StatusCodes.Status429TooManyRequests, ex.StatusCode);
        Assert.Equal("AGENT_TOKEN_BUDGET_EXCEEDED", ex.Code);

        var summary = await usageService.GetUsageSummaryAsync(userId, days: 7, scope: "mine", CancellationToken.None);
        Assert.Equal(600, summary.TotalInputTokens);
        Assert.Equal(500, summary.TotalOutputTokens);
        Assert.Equal(1, summary.TotalChatRuns);
        Assert.Contains(summary.ByProviderModel, a => a.ProviderName == "OpenAI-Prod" && a.Model == "gpt-4.1" && a.InputTokens == 600 && a.OutputTokens == 500);
    }

    [Fact]
    public async Task AgentKnowledgeController_UploadDocument_RejectsInvalidUtf8AndNullBytes()
    {
        var controller = new AgentKnowledgeController(null!);

        // Invalid UTF-8 byte sequence (0xFF 0xFE 0x80)
        var invalidUtf8Bytes = new byte[] { 0xFF, 0xFE, 0x80, 0x81 };
        await using var invalidStream = new MemoryStream(invalidUtf8Bytes);
        IFormFile invalidUtf8File = new FormFile(invalidStream, 0, invalidUtf8Bytes.Length, "file", "corrupt.txt");

        var utf8Ex = await Assert.ThrowsAsync<ApiException>(() =>
            controller.UploadDocument(Guid.NewGuid(), invalidUtf8File, null, CancellationToken.None));
        Assert.Equal("VALIDATION_ERROR", utf8Ex.Code);

        // Valid UTF-8 containing a NUL byte (\0)
        var nulBytes = Encoding.UTF8.GetBytes("hello\0world");
        await using var nulStream = new MemoryStream(nulBytes);
        IFormFile nulFile = new FormFile(nulStream, 0, nulBytes.Length, "file", "binary.log");

        var nulEx = await Assert.ThrowsAsync<ApiException>(() =>
            controller.UploadDocument(Guid.NewGuid(), nulFile, null, CancellationToken.None));
        Assert.Equal("VALIDATION_ERROR", nulEx.Code);
    }

    private static async Task<Guid> SeedUserAsync(AppDbContext db, string userName, IReadOnlyList<string> permissions)
    {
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

        db.UserRoles.Add(new IdentityUserRole<Guid>
        {
            UserId = userId,
            RoleId = roleId
        });

        await db.SaveChangesAsync();
        return userId;
    }

    private sealed class StubAgentSession : AgentSession;

    private sealed class DummyChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "ok")));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.Yield();
            yield return new ChatResponseUpdate(ChatRole.Assistant, "ok");
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class StaticOptionsMonitor<T>(T value) : IOptionsMonitor<T>
    {
        public T CurrentValue => value;
        public T Get(string? name) => value;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
