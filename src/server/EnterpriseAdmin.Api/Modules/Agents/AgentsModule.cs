using System.Globalization;
using EnterpriseAdmin.Agents.Clients;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Mcp;
using EnterpriseAdmin.Api.Common.IntegrationEvents;
using EnterpriseAdmin.Api.Modules.Agents.Persistence;
using EnterpriseAdmin.Api.Modules.Agents.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Contracts;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.System.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Agents;

public static class AgentsModule
{
    public const string ModuleKey = "agents";

    public const string Chat = "agents.chat";
    public const string Manage = "agents.manage";

    public const string AttachmentFilePurpose = "agent_attachment";
    public const string AttachmentResourceType = "AgentSession";

    public const string OpsTroubleshooterAgentName = "ops-troubleshooter";
    public const string AuditComplianceAgentName = "audit-compliance-analyst";

    public const string SettingGroup = "agents";
    public const string SettingMaxToolRounds = "AgentMaxToolRounds";
    public const string SettingRequireApprovalForWriteTools = "AgentRequireApprovalForWriteTools";
    public const string SettingContextCompactionEnabled = "AgentContextCompactionEnabled";
    public const string SettingCompactionTokenBudget = "AgentCompactionTokenBudget";
    public const string SettingCompactionSummaryModel = "AgentCompactionSummaryModel";
    public const string SettingAutoDiagnoseAlerts = "AgentAutoDiagnoseAlerts";
    public const string SettingOutputRedactionEnabled = "AgentOutputRedactionEnabled";
    public const string SettingDailyUserTokenBudget = "AgentDailyUserTokenBudget";
    public const string SettingDailyGlobalTokenBudget = "AgentDailyGlobalTokenBudget";
    public const string SettingFollowUpSuggestionsEnabled = "AgentFollowUpSuggestionsEnabled";

    public static readonly ModuleManifest Manifest = new(
        Key: ModuleKey,
        DisplayName: "智能运维助手",
        Permissions:
        [
            new(Chat, "agents", "chat", "使用智能运维排查助手对话与诊断", false),
            new(Manage, "agents", "manage", "管理智能助手模型供应商、MCP 工具服务、运行参数与策略", false),
        ],
        Menus:
        [
            new("dir.agents", MenuType.Directory, "智能体中心", null, null, null, "RobotOutlined", null, 68),
            new("menu.agents", MenuType.Menu, "AI 工作台", "dir.agents", "/agents", "AgentWorkbenchPage", "RobotOutlined", Chat, 10),
            new("menu.agent_definitions", MenuType.Menu, "智能体管理", "dir.agents", "/agents/definitions", "AgentDefinitionsPage", "AppstoreOutlined", Manage, 15),
            new("menu.agent_workflows", MenuType.Menu, "多智能体工作流", "dir.agents", "/agents/workflows", "AgentWorkflowsPage", "ApartmentOutlined", Chat, 18),
            new("menu.agent_digests", MenuType.Menu, "巡检日报", "dir.agents", "/agents/digests", "AgentDigestsPage", "FileTextOutlined", "monitoring.read", 20),
            new("menu.agent_knowledge", MenuType.Menu, "向量知识库", "dir.agents", "/agents/knowledge", "AgentKnowledgePage", "DatabaseOutlined", Chat, 25),
            new("menu.agent_providers", MenuType.Menu, "模型供应商", "dir.agents", "/agents/providers", "AgentProvidersPage", "ApiOutlined", Manage, 30),
            new("menu.agent_mcp_servers", MenuType.Menu, "MCP 工具服务", "dir.agents", "/agents/mcp-servers", "AgentMcpServersPage", "ClusterOutlined", Manage, 40),
            new("menu.agent_skills", MenuType.Menu, "运维手册库", "dir.agents", "/agents/skills", "AgentSkillsPage", "BookOutlined", Manage, 50),
            new("menu.agent_guardrails", MenuType.Menu, "安全策略护栏", "dir.agents", "/agents/guardrails", "AgentGuardrailsPage", "SafetyCertificateOutlined", Manage, 60),
        ],
        BuiltInRoleMenus: null,
        AuditMetadataKeys:
        [
            "agentName",
            "agentSessionId",
            "agentToolName",
            "agentToolOutcome",
            "agentApprovalDecision",
            "agentModel",
            "agentPreviousModel",
            "agentPreviousProviderName",
            "agentInputTokens",
            "agentOutputTokens",
            "agentFailureCode",
            "agentProviderId",
            "agentProviderName",
            "agentProviderType",
            "agentEndpointHost",
            "agentAlertDiagnosisId",
            "agentMcpServerId",
            "agentMcpServerSlug",
            "agentOpsDigestId",
            "agentSkillId",
            "agentSkillSlug",
            "agentDefinitionId",
            "agentDefinitionSlug",
            "agentDefinitionVersion",
            "agentDefinitionRollbackFromVersion",
            "agentWorkflowId",
            "agentWorkflowSlug",
            "agentWorkflowRunId",
            "agentWorkflowPattern",
            "agentCheckpointId",
            "agentKnowledgeCollectionId",
            "agentKnowledgeCollectionSlug",
            "agentKnowledgeDocumentId",
            "agentMemoryId",
            "agentMemoryScope",
            "agentGuardrailRuleId",
            "agentGuardrailPhase",
            "agentGuardrailVerdict",
            "agentMessageId",
            "agentFeedbackRating",
            "agentFeedbackCategory"
        ],
        IsRequired: false,
        Dependencies: ["core", "permissions", "system", "jobs", "monitoring"],
        Agent: new ModuleAgentSpec(
            BuiltInAgentSlugs: [OpsTroubleshooterAgentName, AuditComplianceAgentName],
            DefaultAgentSlug: OpsTroubleshooterAgentName));

    public static void RegisterServices(IServiceCollection services)
    {
        services.AddSingleton<OpenAICompatibleAgentChatClientFactory>();
        services.AddSingleton<IAgentChatClientFactory>(sp => sp.GetRequiredService<OpenAICompatibleAgentChatClientFactory>());
        services.AddSingleton<IAgentEmbeddingGeneratorFactory>(sp => sp.GetRequiredService<OpenAICompatibleAgentChatClientFactory>());
        services.AddSingleton<IAgentVectorKnowledgeStore, PostgresVectorKnowledgeStore>();
        services.AddSingleton<IMcpClientConnector, DefaultMcpClientConnector>();
        services.AddHttpClient(AgentProviderService.ModelDiscoveryHttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        }).ConfigurePrimaryHttpMessageHandler(sp =>
        {
            var opts = sp.GetRequiredService<IOptionsMonitor<AgentProviderOptions>>();
            return McpEndpointSecurityValidator.CreateSsrfSafeHttpHandler(
                () => opts.CurrentValue.AllowPrivateNetworkProviderEndpoints);
        });
        services.AddScoped<AgentProviderService>();
        services.AddScoped<AgentMcpServerService>();
        services.AddScoped<AgentSkillService>();
        services.AddScoped<AgentKnowledgeService>();
        services.AddScoped<AgentMemoryService>();
        services.AddScoped<AgentGuardrailService>();
        services.AddScoped<AgentDefinitionService>();
        services.AddSingleton<AgentBackgroundRunManager>();
        services.AddHostedService(sp => sp.GetRequiredService<AgentBackgroundRunManager>());
        services.AddScoped<AgentWorkflowService>();
        services.AddScoped<AgentUsageService>();
        services.AddScoped<AgentAlertDiagnosisService>();
        services.AddScoped<AgentAlertDiagnosisJob>();
        services.AddScoped<AgentOpsDigestService>();
        services.AddScoped<AgentOpsDigestJob>();
        services.AddRecurringTaskHandler<AgentDailyHealthDigestRecurringHandler>();
        services.AddIntegrationEventHandler<AlertTriggeredDiagnosisHandler>();
        services.AddScoped<IAgentBackgroundRunner, AgentBackgroundRunner>();
        services.AddEnterpriseAgent(
            new AgentDefinition(
                Name: OpsTroubleshooterAgentName,
                DisplayName: "系统运维排查助手",
                Description: "基于实时监控概况、告警中心、跨模块审计追踪、后台任务与缓存状态，协助定位故障并执行受控告警确认。",
                SystemInstructions:
                    "你是 EnterpriseAdmin 系统的资深运维排查助手（ops-troubleshooter）。" +
                    "请始终以简体中文（若用户使用英文则用英文）结构化回答，优先调用工具核实实时数据，严禁凭空猜测或虚构指标、告警与审计结果。" +
                    "严格区分 NotCollected（冷启动未采样）、NoTraffic（无流量）、IsStale（陈旧样本）与真实故障；区分 HTTP 4xx（权限/校验）与 5xx（服务故障）。" +
                    "若存在关联告警或 TraceId，请尽量串联告警详情、审计追踪、任务状态与缓存指标，给出清晰结论与可执行建议。" +
                    "执行任何写操作（如 acknowledge_alert）前，务必先查询最新详情与 RowVersion，并在用户明确要求后发起审批。",
                SkillSubdirectory: null,
                SuggestedPrompts:
                [
                    "请检查当前系统运行概况、活跃告警和后台任务是否存在异常。",
                    "列出当前所有未恢复的告警，并结合审计日志分析可能原因。",
                    "排查近期失败的后台任务与定时任务执行情况。",
                    "检查当前缓存命中率、内存占用和各模块运行状态。"
                ],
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
            ownerModuleKey: ModuleKey);
        services.AddEnterpriseAgent(
            new AgentDefinition(
                Name: AuditComplianceAgentName,
                DisplayName: "审计合规分析助手",
                Description: "专注审计日志检索、跨模块 Trace 追踪、角色权限过度授权核查与异常/停用账号分析（严格只读）。",
                SystemInstructions:
                    "你是 EnterpriseAdmin 系统的审计合规分析助手（audit-compliance-analyst）。" +
                    "你仅拥有只读查询工具，请基于审计日志、角色权限统计与账号状态进行客观合规分析，严禁虚构记录。" +
                    "输出应包含风险摘要、关键证据（含 Action、Outcome、TraceId 与时间）、合规隐患评级及整改建议。",
                SkillSubdirectory: null,
                SuggestedPrompts:
                [
                    "汇总最近 72 小时内所有 Denied 或 Failed 的审计事件并分析异常模式。",
                    "盘点当前高权限角色清单，识别可能存在过度授权或系统保护缺失的角色。",
                    "检查当前已停用或锁定的账号状态，并核查近期关联审计记录。"
                ],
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
            ownerModuleKey: ModuleKey);
        services.AddScoped<AgentRuntimeService>();
        services.AddSingleton(new FilePurpose(
            AttachmentFilePurpose,
            "智能体会话附件",
            [".png", ".jpg", ".jpeg", ".txt", ".log", ".json"],
            FileCenterService.StagingRetentionHours,
            AllowOwnerDownload: false));

        services.AddSingleton(new SettingDefinition(
            Key: SettingMaxToolRounds,
            DefaultValue: "8",
            ValueType: "integer",
            Description: "单次运维助手对话允许的最大工具调用轮数（非敏感运行参数）",
            Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var rounds) && rounds is >= 1 and <= 20
                ? rounds.ToString(CultureInfo.InvariantCulture)
                : null,
            ValidationMessage: "最大工具调用轮数必须为 1 到 20 之间的整数",
            Group: SettingGroup,
            DisplayName: "单次对话最大工具调用轮数",
            AllowedRange: "1 - 20 轮",
            EffectiveTiming: "立即生效",
            IsPublic: false,
            ModuleKey: ModuleKey));

        services.AddSingleton(new SettingDefinition(
            Key: SettingRequireApprovalForWriteTools,
            DefaultValue: "true",
            ValueType: "boolean",
            Description: "运维助手执行写操作工具（如确认告警）前是否必须经人工审批确认",
            Normalize: value => bool.TryParse(value?.Trim(), out var flag)
                ? (flag ? "true" : "false")
                : null,
            ValidationMessage: "写操作人工审批开关必须为 true 或 false",
            Group: SettingGroup,
            DisplayName: "写操作工具强制人工审批（HITL）",
            AllowedRange: "true / false",
            EffectiveTiming: "立即生效",
            IsPublic: false,
            ModuleKey: ModuleKey));

        services.AddSingleton(new SettingDefinition(
            Key: SettingContextCompactionEnabled,
            DefaultValue: "true",
            ValueType: "boolean",
            Description: "是否对长排查会话启用渐进式上下文压缩管线（ToolResult -> Summarization -> SlidingWindow -> Truncation）",
            Normalize: value => bool.TryParse(value?.Trim(), out var flag)
                ? (flag ? "true" : "false")
                : null,
            ValidationMessage: "上下文压缩开关必须为 true 或 false",
            Group: SettingGroup,
            DisplayName: "启用长会话上下文压缩（Compaction）",
            AllowedRange: "true / false",
            EffectiveTiming: "立即生效",
            IsPublic: false,
            ModuleKey: ModuleKey));

        services.AddSingleton(new SettingDefinition(
            Key: SettingCompactionTokenBudget,
            DefaultValue: "12000",
            ValueType: "integer",
            Description: "长会话上下文压缩管线的目标 Token 预算上限",
            Normalize: value => int.TryParse(value, CultureInfo.InvariantCulture, out var budget) && budget is >= 2000 and <= 128000
                ? budget.ToString(CultureInfo.InvariantCulture)
                : null,
            ValidationMessage: "上下文压缩 Token 预算必须为 2000 到 128000 之间的整数",
            Group: SettingGroup,
            DisplayName: "上下文压缩 Token 预算上限",
            AllowedRange: "2000 - 128000 tokens",
            EffectiveTiming: "立即生效",
            IsPublic: false,
            ModuleKey: ModuleKey));

        services.AddSingleton(new SettingDefinition(
            Key: SettingCompactionSummaryModel,
            DefaultValue: "",
            ValueType: "string",
            Description: "可选：用于上下文摘要压缩（SummarizationCompactionStrategy）的轻量模型名；留空则复用当前会话模型",
            Normalize: value =>
            {
                var trimmed = (value ?? string.Empty).Trim();
                return trimmed.Length <= 128 ? trimmed : null;
            },
            ValidationMessage: "摘要压缩模型名长度不能超过 128 个字符",
            Group: SettingGroup,
            DisplayName: "上下文摘要专用轻量模型（可选）",
            AllowedRange: "留空或合法模型 ID",
            EffectiveTiming: "立即生效",
            IsPublic: false,
            ModuleKey: ModuleKey));

        services.AddSingleton(new SettingDefinition(
            Key: SettingAutoDiagnoseAlerts,
            DefaultValue: "true",
            ValueType: "boolean",
            Description: "当 F12 监控触发新告警时，是否自动入队只读 AI 根因诊断并推送站内通知",
            Normalize: value => bool.TryParse(value?.Trim(), out var flag)
                ? (flag ? "true" : "false")
                : null,
            ValidationMessage: "告警自动 AI 诊断开关必须为 true 或 false",
            Group: SettingGroup,
            DisplayName: "新告警触发自动只读 AI 诊断",
            AllowedRange: "true / false",
            EffectiveTiming: "立即生效",
            IsPublic: false,
            ModuleKey: ModuleKey));

        services.AddSingleton(new SettingDefinition(
            Key: SettingOutputRedactionEnabled,
            DefaultValue: "true",
            ValueType: "boolean",
            Description: "是否对模型回复启用敏感凭据与 PII（Bearer Token、API Key、连接串密码、手机号、身份证号）自动脱敏护栏",
            Normalize: value => bool.TryParse(value?.Trim(), out var flag)
                ? (flag ? "true" : "false")
                : null,
            ValidationMessage: "输出敏感信息脱敏开关必须为 true 或 false",
            Group: SettingGroup,
            DisplayName: "启用模型输出敏感信息脱敏护栏",
            AllowedRange: "true / false",
            EffectiveTiming: "立即生效",
            IsPublic: false,
            ModuleKey: ModuleKey));

        services.AddSingleton(new SettingDefinition(
            Key: SettingDailyUserTokenBudget,
            DefaultValue: "0",
            ValueType: "integer",
            Description: "单个用户 UTC 每日 Token 预算上限（0 表示不限制）",
            Normalize: value => long.TryParse(value, CultureInfo.InvariantCulture, out var budget) && budget is >= 0 and <= 100_000_000
                ? budget.ToString(CultureInfo.InvariantCulture)
                : null,
            ValidationMessage: "单用户日 Token 预算必须为 0 到 100000000 之间的整数",
            Group: SettingGroup,
            DisplayName: "单用户每日 Token 预算上限",
            AllowedRange: "0（不限）- 100000000 tokens",
            EffectiveTiming: "立即生效",
            IsPublic: false,
            ModuleKey: ModuleKey));

        services.AddSingleton(new SettingDefinition(
            Key: SettingDailyGlobalTokenBudget,
            DefaultValue: "0",
            ValueType: "integer",
            Description: "全平台 UTC 每日 Token 预算上限（含对话、告警诊断与巡检日报；0 表示不限制）",
            Normalize: value => long.TryParse(value, CultureInfo.InvariantCulture, out var budget) && budget is >= 0 and <= 500_000_000
                ? budget.ToString(CultureInfo.InvariantCulture)
                : null,
            ValidationMessage: "全平台日 Token 预算必须为 0 到 500000000 之间的整数",
            Group: SettingGroup,
            DisplayName: "全平台每日 Token 预算上限",
            AllowedRange: "0（不限）- 500000000 tokens",
            EffectiveTiming: "立即生效",
            IsPublic: false,
            ModuleKey: ModuleKey));

        services.AddSingleton(new SettingDefinition(
            Key: SettingFollowUpSuggestionsEnabled,
            DefaultValue: "true",
            ValueType: "boolean",
            Description: "每轮智能体对话完成后，是否异步生成 2-3 条上下文相关的快捷后续追问建议",
            Normalize: value => bool.TryParse(value?.Trim(), out var flag)
                ? (flag ? "true" : "false")
                : null,
            ValidationMessage: "后续追问建议开关必须为 true 或 false",
            Group: SettingGroup,
            DisplayName: "启用对话后续追问建议",
            AllowedRange: "true / false",
            EffectiveTiming: "立即生效",
            IsPublic: false,
            ModuleKey: ModuleKey));
    }

    public static void ConfigureModel(ModelBuilder model)
    {
        model.ApplyConfiguration(new AgentProviderConfiguration());
        model.ApplyConfiguration(new AgentSessionConfiguration());
        model.ApplyConfiguration(new AgentMessageConfiguration());
        model.ApplyConfiguration(new AgentMessageFeedbackConfiguration());
        model.ApplyConfiguration(new AgentSessionHistoryItemConfiguration());
        model.ApplyConfiguration(new AgentAlertDiagnosisConfiguration());
        model.ApplyConfiguration(new AgentMcpServerConfiguration());
        model.ApplyConfiguration(new AgentOpsDigestConfiguration());
        model.ApplyConfiguration(new AgentSkillConfiguration());
        model.ApplyConfiguration(new AgentDefinitionConfiguration());
        model.ApplyConfiguration(new AgentDefinitionRevisionConfiguration());
        model.ApplyConfiguration(new AgentBackgroundRunConfiguration());
        model.ApplyConfiguration(new AgentRunEventConfiguration());
        model.ApplyConfiguration(new AgentWorkflowDefinitionConfiguration());
        model.ApplyConfiguration(new AgentWorkflowRunConfiguration());
        model.ApplyConfiguration(new AgentWorkflowCheckpointConfiguration());
        model.ApplyConfiguration(new AgentMemoryConfiguration());
        model.ApplyConfiguration(new AgentGuardrailRuleConfiguration());
        model.ApplyConfiguration(new AgentGuardrailLogConfiguration());
    }
}
