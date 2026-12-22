# EnterpriseAdmin AI Agent 平台集成架构与功能文档

> **核心框架**：Microsoft Agent Framework `1.29.0` GA + `Microsoft.Extensions.AI 11.1.0` + `ModelContextProtocol.Core 2.5.0` + `@assistant-ui/react 0.15.42`  
> **版本兼容**：同时兼容 **Full 版（含示例业务模块）** 与 **Framework 版（`-p:IncludeExampleModules=false`）**

---

## 1. 集成全景与演进脉络

EnterpriseAdmin 基于官方 **Microsoft Agent Framework 1.29.0 GA** 完成了企业级多智能体与安全治理平台的全栈集成，涵盖独立领域内核 `EnterpriseAdmin.Agents`、API 模块 `Modules/Agents`、9 个业务模块的工具扩展、**15 对双版本 EF Core 迁移**（主库 **20 张** Agent/策略表）、物理隔离向量数据库存储层（3 张向量表）、9 个前端治理与交互页面、全局 Copilot 抽屉、首页概览卡片及全套前后端自动化测试。

| 建设阶段 | 核心交付内容 |
| :--- | :--- |
| **第一阶段：企业级 Agent 平台底座** | 1. 新建独立领域库 `EnterpriseAdmin.Agents` 与 `AgentsModule` 模块清单<br>2. 数据库多模型供应商管理（OpenAI / Azure OpenAI / OpenAI-Compatible）与加密密钥存储<br>3. 9 个业务模块共 22 个强 RBAC 校验工具（Full 版 22 个 / Framework 版 16 个）+ 模块级 AI 策略治理（`ModuleAgentPolicy`）<br>4. 智能体维护平台（CRUD、版本历史、回滚、克隆、导入导出、Sub-Agent 委派）<br>5. 外部 MCP 服务与数据库运维手册库（Skills）<br>6. AI 工作台（`@assistant-ui/react`）、全局页面上下文感知 Copilot 抽屉、多模态附件、Todo 计划与 Token 用量统计<br>7. 事件驱动自动化（告警自动根因诊断、每日巡检日报 3 阶段工作流、高额费用异步预检）<br>8. 后台可断线续传运行引擎（`AgentBackgroundRunManager` + SSE `afterSeq` 重放）与基础 4 模式可视化工作流 + PostgreSQL Checkpoint |
| **第二阶段：下一代四大核心能力** | 1. **多协议原生网关与统一 Embedding 工厂**：新增 `Anthropic` 原生协议（`/v1/messages` + Extended/Adaptive Thinking）与 `GoogleGemini` 原生协议（`IChatClient` + `IEmbeddingGenerator`）<br>2. **物理隔离向量知识库（Hybrid RRF RAG）**：独立 `AgentVectorDb` 数据库（主库零向量表）、`pgvector` HNSW 与同库 `real[]` SIMD 精确余弦自动降级、Hybrid RRF 检索沙盒、官方 `TextSearchProvider` 双模式接入<br>3. **跨会话长期记忆中心**：个人（`User`）+ 团队共享（`Shared`）记忆、`EnterpriseMemoryContextProvider` 召回与记忆工具、工作台/Copilot 记忆抽屉<br>4. **高级多智能体工作流 & 四切面参数级护栏**：`Magentic` 自主双账本规划与签批修订、`WriterCritic` 迭代评审精修、节点级异构模型、`PublishAsAgent`（`wf:<slug>`），以及四切面 JSON 参数断言动态策略护栏（含 `UseToolApproval` 自动放行与 `AuditOnly` 影子审计） |
| **第三阶段：SDK 1.29.0 官方对齐优化（4 批次）** | 1. **Batch 1（P0 安全与流式修复）**：流式 `PostModelCall` 96 字符滑动窗口跨分块 `Redact` 与 `Deny` 阻断；并发 `ToolApprovalRequestContent` 全量拦截与前端批量审批面板；`RunCancellationToken` 贯穿 `UseToolApproval`；`WriterCritic` 官方 `ChatResponseFormat.ForJsonSchema<WriterCriticDecisionSchema>()` 结构化输出与工作流 `tool_completed` 工具名映射修复<br>2. **Batch 2（P1 SDK 原生组件对齐）**：有状态官方 `CompactionProvider` + 独立摘要模型 `AgentCompactionSummaryModel`；数据库 Runbook 统一归入 `AgentSkillsProvider`（`AgentInlineSkill`）并启用 `ReadOnlyToolsAutoApprovalRule`；外部 MCP 连接池（5 分钟滑窗 TTL + `RowVersion` 失效 + `AsyncLocal` 请求级鉴权隔离）；`Magentic` 动态按用户偏好语言设置 `WithResponseLanguage` 与 `MagenticPromptOverrides`<br>3. **Batch 3（P1 单源历史与逐次持久化）**：新增 `PostgresChatHistoryProvider` + `agent_session_history_items` 双版本迁移与 `RequirePerServiceCallChatHistoryPersistence = true`，实现工具循环内每步即时落盘与旧 `InMemoryChatHistoryProvider` 透明迁移<br>4. **Batch 4（P2 动态工具、双模式与工作流工具级审批）**：`DynamicToolCatalogPlugin`（>16 工具自动启用 `request_tools` 按需加载）；官方 `AgentModeProvider` + `PATCH /api/v1/agents/sessions/{id}/mode` 工作台/Copilot 执行与只读规划双模式（规划模式物理过滤所有写工具）；全模式工作流工具级 HITL 审批（含 `GroupChat` + Checkpoint 暂停/恢复与工具标签展示） |
| **第四阶段：全栈对话体验升级（工作台 & Copilot 三档 12 项增强）** | 1. **Batch 1（前端零依赖核心 UX）**：划词引用追问（`SelectionToolbarPrimitive` + `data-aui-quote-selectable="false"`）；流式期间不锁死输入与消息排队/纠偏（`createMessageQueue` + `ComposerPrimitive.Queue` + `unstable_useComposerInputHistory` 方向键历史）；按会话草稿自动恢复（`useComposerDraft`，LRU 20 / 7 天 TTL）；`/` 快捷命令与 `@` 上下文提及（`AgentComposerTriggers`）；单条/整会话 Markdown 导出与 Web Speech 朗读/听写；流式可观测性（TTFT/吞吐 `tok/s`/耗时、SSE 重连恢复横幅、行内护栏卡片、中止保留与继续生成）<br>2. **Batch 2（后端 Agent 对齐与数据闭环）**：`EnterpriseAgentFactory` 接入 `ChatClientAgentOptions.EnableMessageInjection` 实现运行中实时纠偏注入（`POST /runs/{runId}/inject`）；新增 `FollowUpSuggestionGenerator` 基于官方 `ChatResponseFormat.ForJsonSchema<FollowUpSuggestionsPayload>()` 异步生成 2–3 条追问建议（系统设置 `AgentFollowUpSuggestionsEnabled`）；`agent_messages` 升级消息树（`ParentMessageId`/`TurnId`）+ 状态/耗时持久化，`PostgresChatHistoryProvider` 支持按分支祖先 `TurnId` 隔离回放；新增 `agent_message_feedbacks` 质量反馈表并聚合进 `AgentUsageService`；新增游标分页、分支切换、同/异模型重跑、行内编辑分叉及 6 个白名单工具完整 JSON 捕获（上限 8KB）；完成双版本增量迁移 `AddAgentChatEnhancements` 与双版本 OpenAPI 同步<br>3. **Batch 3 & 4（富渲染、领域工具卡片、导航搜索与分支/分页/虚拟滚动）**：按需懒加载 Shiki 代码高亮（`shiki/core` JS 引擎 + 明暗双主题）与 Mermaid 图表（`securityLevel: 'strict'` + 流式占位 + 失败回退 + 放大弹窗）；`MessagePrimitive.GroupedParts` 思维链分组 + 4 类结构化领域工具卡片（系统概况 KPI、告警清单、知识检索命中、长期记忆胶囊含一键撤销）；工作台右侧对话导航地图（`AgentConversationMap`）与 `Ctrl+F` 会话内搜索（`AgentConversationSearch`）；消息级重跑/换模型重跑、用户消息行内编辑、`< 1 / N >` 分支切换、正/负质量反馈弹窗、`ThreadPrimitive.LoadEarlier` 向上游标分页、`ThreadPrimitive.Suggestions` 动态追问、CSS `content-visibility: auto` 与 >80 条消息 `@tanstack/react-virtual` 虚拟化；`AgentUsageDrawer` 新增质量反馈列；同步落地 `AgentWorkbenchPage`、`AgentCopilotDrawer` 与首页 `AgentOverviewCard` |

---

## 2. 总体分层架构与核心技术栈

### 2.1 系统分层架构图

```mermaid
flowchart TD
    subgraph Web["前端 SPA (src/web)"]
        Workbench["AI 工作台 /agents (GroupedParts / 分支 / 搜索 / 虚拟滚动)"]
        Copilot["全局 Copilot 抽屉 (AdminLayout + shared/agent)"]
        DashCard["首页 AI 巡检概览卡 (AgentOverviewCard)"]
        AdminPages["治理中心: 智能体/工作流/知识库/护栏/供应商/MCP/手册/日报"]
        ModulePolicyUI["模块管理 AI 策略抽屉 (ModuleAgentPolicyDrawer)"]
    end

    subgraph Api["后端应用层 (EnterpriseAdmin.Api/Modules/Agents)"]
        Controllers["10 个 REST/SSE Controllers"]
        Runtime["AgentRuntimeService (含 Enhancements 分支/反馈/分页/注入)"]
        WfSvc["AgentWorkflowService"]
        History["PostgresChatHistoryProvider (单源逐次持久化 + TurnId 分支隔离)"]
        BgMgr["AgentBackgroundRunManager (断线续传 SSE + Live Steer 注入桥)"]
        Services["Provider / Definition / Knowledge / Memory / Guardrail / MCP / Skill / Usage"]
        Automation["告警自动诊断 / 每日巡检日报 / 费用预检"]
        BizTools["9 个业务模块 *AgentTools + ModuleAgentPolicyService"]
    end

    subgraph CoreLib["Agent 领域内核 (EnterpriseAdmin.Agents)"]
        ClientFactory["OpenAICompatibleAgentChatClientFactory (5 协议 + Embedding)"]
        AgentFactory["EnterpriseAgentFactory (Pipeline + EnableMessageInjection)"]
        Guardrails["EnterpriseGuardrailEvaluator & PolicyGuardrailChatClient"]
        Compaction["AgentCompactionFactory (4 阶段渐进式压缩)"]
        CtxProviders["Policy / Skills / Memory / TextSearch / DynamicToolCatalog"]
        Suggestions["FollowUpSuggestionGenerator (ForJsonSchema 结构化输出)"]
        WfFactory["MultiAgentWorkflowFactory (6 种编排 + Workflow.AsAIAgent)"]
    end

    subgraph Storage["存储与外部网关"]
        MainDb[("主库 PostgreSQL (DefaultConnection: 20 张 Agent/策略表)")]
        VectorDb[("独立向量库 PostgreSQL (AgentVectorDb: kb_collections/documents/chunks)")]
        ExternalLLM["OpenAI / Azure / Compatible / Anthropic / Google Gemini"]
        ExternalMcp["外部 MCP Server (Streamable HTTP / SSE 连接池)"]
    end

    Workbench --> Controllers
    Copilot --> Controllers
    DashCard --> Controllers
    AdminPages --> Controllers
    ModulePolicyUI --> BizTools

    Controllers --> Runtime
    Controllers --> WfSvc
    Controllers --> BgMgr
    Controllers --> Services
    Runtime --> AgentFactory
    Runtime --> History
    Runtime --> Suggestions
    Runtime --> Services
    Runtime --> BizTools
    WfSvc --> WfFactory
    Automation --> Runtime

    AgentFactory --> ClientFactory
    AgentFactory --> Guardrails
    AgentFactory --> Compaction
    AgentFactory --> CtxProviders
    WfFactory --> ClientFactory

    Services --> MainDb
    History --> MainDb
    BgMgr --> MainDb
    Services --> VectorDb
    ClientFactory --> ExternalLLM
    ClientFactory --> ExternalMcp
```

### 2.2 核心依赖清单

依赖统一托管在 [Directory.Packages.props](../Directory.Packages.props) 与 [src/web/package.json](../src/web/package.json)：

| 层级 | 包名 | 版本 | 职责 |
| :--- | :--- | :--- | :--- |
| 后端核心 | `Microsoft.Agents.AI` | `1.29.0` | `AIAgent`、`ChatClientAgent`、`ChatClientAgentOptions.EnableMessageInjection`、`AIContextProvider`、`TextSearchProvider`、`AgentSkillsProvider`、`AgentModeProvider`、`CompactionProvider`、`UseToolApproval` |
| 后端编排 | `Microsoft.Agents.AI.Workflows` | `1.29.0` | `Sequential`/`Concurrent`/`Handoff`/`GroupChat`/`Magentic`/`WriterCritic`、`RequestPort`、Checkpoint、`Workflow.AsAIAgent()` |
| 后端抽象 | `Microsoft.Extensions.AI` / `.OpenAI` | `11.1.0` | `IChatClient`、`IEmbeddingGenerator`、`AIFunction`、`ApprovalRequiredAIFunction`、`ReasoningOptions`、`ChatResponseFormat.ForJsonSchema<T>()` |
| 后端协议 | `OpenAI` / `Microsoft.Agents.AI.OpenAI` / `Microsoft.Agents.AI.Anthropic` + `Anthropic` / `Google.GenAI` | `2.15.0` / `1.29.0` / `1.29.0` + `12.53.0` / `1.21.0` | 5 种模型协议原生接入与 Embedding 生成 |
| 后端扩展 | `ModelContextProtocol.Core` / `Pgvector` | `2.5.0` / `0.3.2` | 外部 MCP 工具协议客户端 / `pgvector` HNSW 类型映射 |
| 前端对话 | `@assistant-ui/react` / `@assistant-ui/react-markdown` | `0.15.42` / `0.14.29` | 外部状态运行时、`MessagePrimitive.GroupedParts`、`TriggerPopover`（`/` 与 `@`）、`SelectionToolbar`、`createMessageQueue`、`LoadEarlier`、`Suggestions`、`Feedback`、语音合成/听写与流式计时 |
| 前端富渲染与性能 | `shiki` / `mermaid` / `@tanstack/react-virtual` | `4.6.1` / `13.0.0` / `3.15.4` | 按需懒加载语法高亮（JS 正则引擎）、严格安全模式 Mermaid 渲染、>80 条长对话虚拟滚动 |
| 前端界面 | `antd` / `@ant-design/pro-components` / `remark-gfm` | `6.7.4` / `3.1.16-2` / `4.0.1` | 治理后台表格、抽屉、SVG 工作流拓扑图与 GFM Markdown 渲染 |

---

## 3. 十二大核心 Agent 能力域完整分析

### 3.1 多协议模型网关与统一 Embedding 工厂

- **核心实现**：[AgentChatClientFactory.cs](../src/server/EnterpriseAdmin.Agents/Clients/AgentChatClientFactory.cs)、[AgentProviderService.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentProviderService.cs)、[StableStreamingMessageIdChatClient.cs](../src/server/EnterpriseAdmin.Agents/Clients/StableStreamingMessageIdChatClient.cs)
- **支持的 5 种协议**：
  1. `OpenAI`：官方 Chat Completions 与 Embedding 协议。
  2. `AzureOpenAI`：自动规范化 `/openai/v1/` 路径，支持部署名与 Embedding。
  3. `OpenAICompatible`：兼容 DeepSeek、Qwen/DashScope、Ollama、vLLM 等网关。
  4. `Anthropic`：通过官方 `AnthropicClient.AsIChatClient(model, defaultMaxOutputTokens: 4096)` 走原生 `/v1/messages` 协议，支持 Claude Extended/Adaptive Thinking；模型发现调用 `/v1/models`（携带 `x-api-key` 与 `anthropic-version`）；调用 Embedding 时明确返回 `AGENT_EMBEDDING_NOT_SUPPORTED` 快速失败。
  5. `GoogleGemini`：通过 `Google.GenAI.Client` 的 `AsIChatClient` 与 `AsIEmbeddingGenerator` 原生支持 Gemini 对话与 `gemini-embedding-001` 向量生成；模型发现调用 `/v1beta/models`。
- **企业级安全与健壮性**：
  - 数据库内 API Key 通过 ASP.NET Core DataProtection 加密存储，列表响应仅返回脱敏后缀。
  - 模型自动发现禁用 HTTP 重定向并校验协议/Host 合法性。
  - 当激活 `ReasoningEffort`（`low` / `medium` / `high` / `xhigh`）时，[EnterpriseAgentFactory.cs](../src/server/EnterpriseAdmin.Agents/Factory/EnterpriseAgentFactory.cs) 自动省略自定义 `Temperature`，避免推理模型拒单。
  - 支持数据库多供应商与环境变量（`Agents__*` / `OPENAI_*` / `ANTHROPIC_*` / `GEMINI_*`）双引导模式，并支持 `ContextWindowTokens` 配置用于工作台实时上下文占用率提示。

### 3.2 可插拔智能体维护平台（Agent Definitions Platform）

- **核心实现**：[AgentDefinitionService.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentDefinitionService.cs)、[AgentDefinitionsPage.tsx](../src/web/src/features/agents/pages/AgentDefinitionsPage.tsx)、[AgentDefinitionFormDrawer.tsx](../src/web/src/features/agents/components/AgentDefinitionFormDrawer.tsx)
- **5 个系统内置智能体**：
  1. `ops-troubleshooter`（系统运维排查助手，所属 `agents`）：全栈监控、告警、审计、缓存、任务与公告草稿排障，支持 MCP、历史 RAG、数据库手册、Todo 与压缩。
  2. `audit-compliance-analyst`（审计合规分析助手，所属 `agents`）：严格只读，聚焦审计日志检索、Trace 追踪、角色过度授权与停用账号合规核查。
  3. `log-analyst`（项目日志分析助手，所属 `logging`）：严格只读，覆盖全部 10 类分区日志（访问/操作/登录/异常/数据变更/字段历史/权限变更/策略命中/出站 HTTP/系统事件）的健康快照、异常聚类、慢请求/出站依赖排障、安全风控与多维链路关联分析。
  4. `asset-assistant`（资产台账盘点助手，所属 `assets`，仅 Full 版）：资产盘点查询与受控停用。
  5. `expense-assistant`（费用合规与审批助手，所属 `expenses`，仅 Full 版）：报销单据核查与受控审批。
- **平台运维能力**：
  - **版本控制与回滚**：每次保存记录 `AgentDefinitionRevisionRecord` 完整 JSON 快照与变更说明，前端提供提示词 Diff 对比与一键回滚发布新版本。
  - **生命周期与迁移**：支持克隆自定义智能体、内置智能体一键恢复出厂默认、JSON 配置导入导出（新建或按 Slug 覆盖），删除自定义智能体时历史会话保持只读留档。
  - **精细化能力绑定**：按 `None / Selected / All` 分别控制内置诊断工具、外部 MCP 服务、运维手册、独立向量知识库集合（及检索模式 `BeforeAIInvoke` / `OnDemandFunctionCalling`），并支持开关长期记忆、Todo 追踪、上下文压缩与强制写审批。
  - **单层安全 Sub-Agent 委派**：允许将一个智能体绑定为另一个智能体的子专家（通过 `subAgent.AsAIFunction()` 暴露），强制最大深度为 1 层、禁止循环委派且严格继承当前用户实时权限。

### 3.3 业务模块解耦工具体系与模块级 AI 治理

- **解耦架构**：业务模块无需依赖 `Modules/Agents` 实现细节，只需实现 [IAgentToolProvider.cs](../src/server/EnterpriseAdmin.Agents/Contracts/IAgentToolProvider.cs) 并在各自 `*Module.cs` 中注册工具与 `ModuleAgentSpec`；前端业务页通过轻量上下文 [shared/agent/context.tsx](../src/web/src/shared/agent/context.tsx) 调用 `useRegisterAgentContext()` 注册当前业务实体，零耦合对接全局 Copilot。
- **动态按需工具发现（`DynamicToolCatalogPlugin`）**：[DynamicToolCatalogPlugin.cs](../src/server/EnterpriseAdmin.Agents/Tools/DynamicToolCatalogPlugin.cs) 当单次对话可用工具总数超过 16 个时自动启用，首轮仅注入核心只读工具与 `request_tools`，由模型按需加载长尾工具，显著节省上下文 Token（前端工具抽屉同步展示动态目录启用提示）。
- **9 个业务模块共 22 个内置工具明细**（Full 版 22 个；Framework 版 16 个，不含 `assets` 与 `expenses`）：

| 所属模块 | 源文件 | 工具名 | 类型 |
| :--- | :--- | :--- | :--- |
| `monitoring` | [MonitoringAgentTools.cs](../src/server/EnterpriseAdmin.Api/Modules/Monitoring/Agents/MonitoringAgentTools.cs) | `get_operational_overview`、`list_alerts`、`get_alert_detail` | 只读 |
| `monitoring` | 同上 | `acknowledge_alert`（需 `monitoring.alerts.handle`） | 写操作 |
| `logging` | [LoggingAgentTools.cs](../src/server/EnterpriseAdmin.Api/Modules/Logging/Agents/LoggingAgentTools.cs) | `get_log_health_summary`、`search_exception_logs`、`search_access_and_outbound_logs`、`search_security_and_auth_logs`、`search_data_and_field_changes`、`search_system_event_logs`、`correlate_logs_multidim`、`search_audit_events`、`lookup_audit_trace` | 只读 |
| `system` | [SystemAgentTools.cs](../src/server/EnterpriseAdmin.Api/Modules/System/Agents/SystemAgentTools.cs) | `get_cache_overview`、`preview_cache_region`、`list_module_states` | 只读 |
| `system` | 同上 | `evict_cache_target` | 写操作 |
| `jobs` | [JobsAgentTools.cs](../src/server/EnterpriseAdmin.Api/Modules/Jobs/Agents/JobsAgentTools.cs) | `list_recent_jobs`、`list_recurring_tasks` | 只读 |
| `jobs` | 同上 | `trigger_recurring_task` | 写操作 |
| `announcements` | [AnnouncementsAgentTools.cs](../src/server/EnterpriseAdmin.Api/Modules/Announcements/Agents/AnnouncementsAgentTools.cs) | `create_announcement_draft` | 写操作 |
| `organization` | [OrganizationAgentTools.cs](../src/server/EnterpriseAdmin.Api/Modules/Organization/Agents/OrganizationAgentTools.cs) | `list_users_compliance_summary` | 只读 |
| `permissions` | [PermissionsAgentTools.cs](../src/server/EnterpriseAdmin.Api/Modules/Permissions/Agents/PermissionsAgentTools.cs) | `list_roles_summary` | 只读 |
| `assets`（Full） | [AssetsAgentTools.cs](../src/server/EnterpriseAdmin.Api/Modules/Assets/Agents/AssetsAgentTools.cs) | `list_assets`、`get_asset_detail` / `deactivate_asset` | 只读 / 写操作 |
| `expenses`（Full） | [ExpensesAgentTools.cs](../src/server/EnterpriseAdmin.Api/Modules/Expenses/Agents/ExpensesAgentTools.cs) | `list_expenses`、`get_expense_detail` / `approve_expense` | 只读 / 写操作 |

- **运行时动态注入工具（非业务模块）**：除上述 22 个业务工具外，运行时按智能体能力配置自动挂载：长期记忆工具（`save_memory`、`search_memories`、`forget_memory`）、独立向量知识库按需检索工具（`search_knowledge_base`）、动态工具目录按需加载工具（`request_tools`）、Todo 清单工具与 `AgentSkillsProvider` 技能读取工具。

- **模块级 AI 策略（`ModuleAgentPolicy`）**：
  - 实体：[ModuleAgentPolicy.cs](../src/server/EnterpriseAdmin.Api/Modules/ModuleManagement/Entities/ModuleAgentPolicy.cs)，服务：[ModuleAgentPolicyService.cs](../src/server/EnterpriseAdmin.Api/Modules/ModuleManagement/Services/ModuleAgentPolicyService.cs)，界面：[ModuleAgentPolicyDrawer.tsx](../src/web/src/features/modules/components/ModuleAgentPolicyDrawer.tsx)。
  - 支持对每个业务模块独立配置：`IsAiEnabled`（总开关）、`AllowReadTools`、`AllowWriteTools`、`ForceApprovalForWriteTools`、`EnableCopilotEntry`、`DefaultAgentSlug`、`DisabledToolNamesJson`（单工具禁用清单）、`PromptInstructions` 与 `PromptInjectionMode`（模块领域提示词注入策略）。模块被禁用时其工具与内置智能体自动从运行时摘除。

### 3.4 AI 工作台、全局 Copilot、分支会话与后台运行引擎

- **核心后端**：[AgentRuntimeService.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentRuntimeService.cs)、[AgentRuntimeService.Enhancements.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentRuntimeService.Enhancements.cs)、[PostgresChatHistoryProvider.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/PostgresChatHistoryProvider.cs)、[AgentBackgroundRunManager.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentBackgroundRunManager.cs)、[FollowUpSuggestionGenerator.cs](../src/server/EnterpriseAdmin.Agents/Suggestions/FollowUpSuggestionGenerator.cs)
- **核心前端**：[AgentWorkbenchPage.tsx](../src/web/src/features/agents/pages/AgentWorkbenchPage.tsx)、[AgentCopilotDrawer.tsx](../src/web/src/features/agents/components/AgentCopilotDrawer.tsx)、[useEnterpriseAgentRuntime.ts](../src/web/src/features/agents/runtime/useEnterpriseAgentRuntime.ts)、[useAgentSessionStream.ts](../src/web/src/features/agents/hooks/useAgentSessionStream.ts)、[useAgentSessionActions.ts](../src/web/src/features/agents/hooks/useAgentSessionActions.ts)、[AgentThreadView.tsx](../src/web/src/features/agents/components/AgentThreadView.tsx)、[AgentMessageItems.tsx](../src/web/src/features/agents/components/AgentMessageItems.tsx)、[AgentComposer.tsx](../src/web/src/features/agents/components/AgentComposer.tsx)
- **运行时与多分支会话能力**：
  - **执行 / 规划双模式（`AgentModeProvider`）**：通过 `PATCH /api/v1/agents/sessions/{id}/mode` 在 `execute`（受控读写）与 `plan`（只读调研规划，物理摘除所有写工具）之间随时切换。
  - **单源逐次持久化 & 分支树隔离**：`PostgresChatHistoryProvider` 开启 `RequirePerServiceCallChatHistoryPersistence = true`，在工具循环内每步立即落库至 `agent_session_history_items`；结合 `agent_messages` 的 `ParentMessageId`、`TurnId` 与会话 `ActiveLeafMessageId`，支持**同模型/异模型重新生成**（`reload-runs`）、**用户消息行内编辑分叉**（`edit-runs`）与 **`< 1 / N >` 兄弟分支切换**（`active-branch`），回放上下文严格按当前分支祖先 `TurnId` 隔离（兼容历史 `TurnId == null` 会话）。
  - **后台脱钩运行、断线续传与实时纠偏注入（Live Steer）**：所有对话与工作流通过 `AgentBackgroundRunManager` 在后台独立执行，事件写入 `agent_run_events`（连续 `text_delta` 自动合并降低写放大），前端按 `afterSeq` 无重无漏续传并展示重连/恢复横幅；借助官方 `ChatClientAgentOptions.EnableMessageInjection` 与 `POST /api/v1/agents/runs/{runId}/inject`，流式运行期间可直接向正在执行工具循环的 Agent 实时注入纠偏指令，或在前端排队等待下一轮发送；手动中止时部分内容自动持久化（`status = cancelled`）并提供「继续生成」按钮。
  - **上下文压缩与追问建议**：[AgentCompactionFactory.cs](../src/server/EnterpriseAdmin.Agents/Compaction/AgentCompactionFactory.cs) 内嵌官方有状态 `CompactionProvider`（`ToolResult -> Summarization -> SlidingWindow -> Truncation`，支持配置独立轻量摘要模型 `AgentCompactionSummaryModel`）；回合完成后，若开启 `AgentFollowUpSuggestionsEnabled`，`FollowUpSuggestionGenerator` 通过 `ChatResponseFormat.ForJsonSchema<FollowUpSuggestionsPayload>()`（不支持严格 schema 时自动回退解析，8 秒超时）生成 2–3 条推荐追问并推送 `suggestions_updated` SSE。
- **富渲染、交互效率与长对话性能（工作台 & Copilot 同步享有）**：
  - **代码高亮与 Mermaid 图表**：[AgentSyntaxHighlighter.tsx](../src/web/src/features/agents/components/AgentSyntaxHighlighter.tsx) 基于 `shiki/core`（JS 正则引擎 + 明暗双主题 + 按语言动态 `import()` 懒加载），流式结束后防抖高亮；[AgentMermaidBlock.tsx](../src/web/src/features/agents/components/AgentMermaidBlock.tsx) 以 `securityLevel: 'strict'` 渲染架构图/流程图，支持流式占位、失败回退源码、复制源码与弹窗放大。
  - **结构化领域工具卡片 & `MessagePrimitive.GroupedParts`**：后端为高频诊断、知识库与记忆工具捕获上限 8KB 完整 JSON（并对 `TextSearchProvider` 的 `search_knowledge_base` 格式化返回结果自动结构化解析为标准命中 JSON），前端通过 [StructuredToolCard.tsx](../src/web/src/features/agents/components/tool-ui/StructuredToolCard.tsx) 独立渲染系统概况 KPI 网格（`get_operational_overview`）、告警严重度清单（`list_alerts`/`get_alert_detail`）、知识库命中卡片（`search_knowledge_base` / `search_knowledge`）与长期记忆胶囊含一键撤销（`save_memory`/`forget_memory`）；运行中或其他工具自动折叠进 `group-tools` 思维链轨迹。
  - **输入与阅读效率套件**：划词引用追问（`SelectionToolbarPrimitive`）、`/` 快捷命令与 `@` 上下文提及（[AgentComposerTriggers.tsx](../src/web/src/features/agents/components/AgentComposerTriggers.tsx)，涵盖模式切换、新建会话、工具/记忆/用量抽屉、导出、启用技能与页面上下文）、按会话草稿自动恢复（[useComposerDraft.ts](../src/web/src/features/agents/hooks/useComposerDraft.ts)）、单条/整会话 Markdown 导出（[exportConversation.ts](../src/web/src/features/agents/utils/exportConversation.ts)）、Web Speech 朗读与语音听写、TTFT/吞吐/耗时指标徽章、工作台右侧对话进度地图（[AgentConversationMap.tsx](../src/web/src/features/agents/components/AgentConversationMap.tsx)）、`Ctrl+F` 会话内搜索与命中进度条（[AgentConversationSearch.tsx](../src/web/src/features/agents/components/AgentConversationSearch.tsx)）。
  - **长对话性能与质量反馈**：默认仅拉取最近 50 条消息并支持 `ThreadPrimitive.LoadEarlier` 向上游标分页；消息节点启用 `content-visibility: auto`，超过 80 条消息自动切换 `@tanstack/react-virtual` 虚拟化列表；每条助手回复支持正/负质量反馈（负反馈支持分类标签与改进说明弹窗），数据沉淀至 `agent_message_feedbacks` 并在用量抽屉按模型汇总好评率。
  - **全局 Copilot 与首页概览**：Copilot 抽屉挂载于 [AdminLayout.tsx](../src/web/src/app/layout/AdminLayout.tsx)，自动感知当前路由与已注册业务实体（如告警详情 [AlertDetailDrawer.tsx](../src/web/src/features/monitoring/components/AlertDetailDrawer.tsx)、费用详情 [ExpenseDetailPage.tsx](../src/web/src/features/expenses/pages/ExpenseDetailPage.tsx)、资产列表 [AssetListPage.tsx](../src/web/src/features/assets/pages/AssetListPage.tsx)）；首页挂载 [AgentOverviewCard.tsx](../src/web/src/features/agents/components/AgentOverviewCard.tsx) 展示待审批提醒、今日个人 Token 用量、最新巡检日报与快捷入口。

### 3.5 物理隔离向量知识库（Isolated Vector KB & Hybrid RRF RAG）

- **核心实现**：[AgentVectorKnowledgeStore.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentVectorKnowledgeStore.cs)、[AgentKnowledgeService.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentKnowledgeService.cs)、[AgentKnowledgePage.tsx](../src/web/src/features/agents/pages/AgentKnowledgePage.tsx)
- **强制物理隔离设计**：
  - 独立连接串 `ConnectionStrings:AgentVectorDb`（开发环境默认 `enterprise_admin_vectors_dev`），主业务库 `AppDbContext` 中**零向量表**。
  - `PostgresVectorKnowledgeStore.ValidatePhysicalIsolation` 在连接前校验主机/端口/库名，若与 `DefaultConnection` 指向同一数据库则直接拒绝并上报 `AGENT_KB_VECTOR_DB_NOT_ISOLATED`。
- **双引擎自适应向量检索 + Hybrid RRF**：
  - 启动/刷新状态时自动探测目标库是否已安装 `vector`（`pgvector`）与 `pg_trgm` 扩展：
    - 若已安装 `pgvector`：启用原生 **`pgvector_hnsw`** 模式，使用 `<=>` 余弦距离与 HNSW 索引。
    - 若数据库账号无 `SUPERUSER` 权限无法自动 `CREATE EXTENSION vector`：无缝降级为同库 **`simd_float4_array`** 模式，将向量存于 `real[]` 列，由 `.NET TensorPrimitives.CosineSimilarity` 执行硬件加速 SIMD 精确余弦计算，并在前端状态卡提供一键可复制的 DBA 升级 SQL。
  - 检索阶段融合**向量相似度排序**与 **`tsvector` / `pg_trgm` 关键词匹配排序**，通过 Reciprocal Rank Fusion（`RRF, k=60`）重排输出。
  - 支持集合配置 `embeddingModel = "none"` 以纯关键词模式运行，无需外部 Embedding 模型即可可用。
- **知识入库与 Agent 挂载**：
  - 支持 Markdown 文本录入、`.md/.txt/.json/.log` 文件上传（上限 2 MB）、智能段落/句号边界切片（`ChunkText`）与分块预览。
  - 支持一键同步历史告警根因诊断（`POST .../sync-diagnoses`）至知识库集合。
  - 在 `AgentRuntimeService` 中通过官方 **`TextSearchProvider`** 挂载，按智能体定义支持 `BeforeAIInvoke`（每轮自动混合检索注入）或 `OnDemandFunctionCalling`（暴露 `search_knowledge_base` 按需调用），并按集合 `RequiredPermission` 执行用户级 RBAC 过滤。

### 3.6 跨会话长期记忆中心（Cross-Session Long-Term Memory）

- **核心实现**：[EnterpriseMemoryContextProvider.cs](../src/server/EnterpriseAdmin.Agents/Context/EnterpriseMemoryContextProvider.cs)、[AgentMemoryService.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentMemoryService.cs)、[AgentMemoriesDrawer.tsx](../src/web/src/features/agents/components/AgentMemoriesDrawer.tsx)
- **双作用域与分类体系**：
  - 作用域：`User`（个人私有，仅本人可见可管）与 `Shared`（团队/模块共享，受 `RequiredPermission` 控制可见性，需 `agents.manage` 管理）。
  - 分类：`Preference`（偏好）、`Fact`（业务事实）、`Procedure`（排障经验）、`Constraint`（禁忌约束），附带 `Importance (1-5)` 与 `IsPinned`（置顶常驻召回）。
- **端到端记忆闭环**：
  1. **回合前召回**：`EnterpriseMemoryContextProvider` 读取当前用户输入，结合置顶、重要度与关键词相关性召回 Top-12 记忆，以 `<long_term_memories>` 区块注入上下文。
  2. **对话中主动读写**：自动向模型暴露 `save_memory`、`search_memories`、`forget_memory` 工具（提示词明确严禁存储密码/密钥），前端以交互式记忆胶囊呈现并支持一键撤销保存。
  3. **回合后提取**：会话 `run_completed` 后异步触发轻量记忆提取，沉淀高价值跨会话事实。
  4. **可视化管理**：在 AI 工作台顶栏与全局 Copilot 抽屉中均可直接打开长期记忆抽屉，进行个人/共享记忆的检索、新增、编辑、置顶与遗忘。

### 3.7 多智能体可视化工作流与 Checkpoint 持久化

- **核心实现**：[MultiAgentWorkflowFactory.cs](../src/server/EnterpriseAdmin.Agents/Workflows/MultiAgentWorkflowFactory.cs)、[AgentWorkflowService.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentWorkflowService.cs)、[PostgresWorkflowCheckpointStore.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/PostgresWorkflowCheckpointStore.cs)、[WorkflowGraphCanvas.tsx](../src/web/src/features/agents/components/WorkflowGraphCanvas.tsx)、[AgentWorkflowRunDrawer.tsx](../src/web/src/features/agents/components/AgentWorkflowRunDrawer.tsx)
- **6 种编排模式**：
  1. `Sequential`：顺序流水线，支持在任意节点前插入 `RequestPort` 人工审批闸门。
  2. `Concurrent`：多专家并发扇出与结果聚合。
  3. `Handoff`：基于自定义路由边的动态专家移交。
  4. `GroupChat`：轮询式多方会诊（`RoundRobinGroupChatManager`）。
  5. `Magentic`：基于官方 `MagenticWorkflowBuilder` 的自主规划总控模式；动态维护 **Task Ledger**（任务规划账本）与 **Progress Ledger**（轮次进度/停滞/循环判定账本），支持按用户偏好动态设置 `WithResponseLanguage` 与 `MagenticPromptOverrides`、`RequirePlanSignoff` 执行前人工签批或打回修订（`planReq.Revise(...)` 触发重规划）及 `MaxStalls` 停滞自动重规划；Manager 节点默认禁用写工具以专注规划调度。
  6. `WriterCritic`：主笔-评审条件循环精修模式；评审节点通过官方 `ChatResponseFormat.ForJsonSchema<WriterCriticDecisionSchema>()` 输出结构化评分与反馈（`WriterCriticReviewEvent`），未达标时自动打回主笔迭代重写，达标后进入汇总输出。
- **全模式工具级 HITL 审批**：包括 `GroupChat` 在内的所有工作流模式均支持写工具级人工审批暂停与 Checkpoint 恢复，前端运行抽屉显式标注待审批工具名称与参数摘要。
- **4 个内置工作流模板**：
  - `ops-incident-war-room`（`Sequential`，运维采集 → 审计关联 → 人工审批门 → 最终处置方案）
  - `cross-domain-triage-handoff`（`Handoff`，跨模块智能分诊交接）
  - `ops-magentic-autonomous-investigation`（`Magentic`，自主账本协同调查，默认 `PublishAsAgent = true`）
  - `ops-postmortem-writer-critic`（`WriterCritic`，故障复盘报告主笔-评审打回精修）
- **异构模型与 PublishAsAgent**：
  - 每个工作流节点支持独立配置 `ProviderId`、`Model` 与 `ReasoningEffort`，运行时按“节点覆盖 → 智能体默认 → 本次运行/系统默认”三级解析（如总控用强推理模型，采集专家用低延迟模型）。
  - 所有 6 种模式的内部执行器均实现 `ChatProtocol` 与 `IResettableExecutor`；开启 `PublishAsAgent` 后，工作流自动通过官方 **`workflow.AsAIAgent()`** 以 `wf:<slug>` 形式出现在 AI 工作台角色列表中，直接支持多轮对话交互。
  - 全流程状态持久化至 `agent_workflow_checkpoints`，支持在运行详情抽屉的 Checkpoint 时间线中从任意历史断点重放恢复，并实时渲染 SVG 拓扑、Mermaid 源码与双账本/评审轨迹。

### 3.8 四切面参数级动态安全策略护栏（Policy Guardrails）与零越权模型

- **核心实现**：[EnterpriseAgentGuardrails.cs](../src/server/EnterpriseAdmin.Agents/Security/EnterpriseAgentGuardrails.cs)、[SensitiveDataRedactingChatClient.cs](../src/server/EnterpriseAdmin.Agents/Security/SensitiveDataRedactingChatClient.cs)、[AgentGuardrailService.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentGuardrailService.cs)、[AgentGuardrailsPage.tsx](../src/web/src/features/agents/pages/AgentGuardrailsPage.tsx)

```mermaid
flowchart LR
    UserReq["用户请求"] --> PreModel["PreModelCall (PolicyGuardrailChatClient)"]
    PreModel -->|Deny/Enforce| Blocked["硬阻断 (SSE guardrail_blocked + 行内护栏卡片 + 写护栏日志)"]
    PreModel -->|Pass / Redact / AuditOnly| LLM["多协议 LLM + In-Loop Compaction + EnableMessageInjection"]
    LLM --> PostModel["PostModelCall (96 字符滑窗流式 Redact/Deny + PII/密钥脱敏)"]
    PostModel -->|触发工具调用| PreTool["PreToolCall (EnterpriseAgentFactory + UseToolApproval)"]
    PreTool -->|Deny| DenyTool["PolicyDeniedApprovalInterceptingAgent 拒绝执行"]
    PreTool -->|AutoApprove| ExecTool["免弹窗直接执行 (RBAC 仍强校验)"]
    PreTool -->|RequireApproval| Hitl["挂起等待人工审批 (单条/并发批量 HITL)"]
    Hitl -->|批准| ExecTool
    ExecTool --> PostTool["PostToolCall (返回内容脱敏/拦截)"]
    PostTool --> LLM
```

- **规则匹配与流式防护能力**：
  - 4 个切面：`PreModelCall`、`PostModelCall`、`PreToolCall`、`PostToolCall`，按 `Priority` 升序匹配。
  - 流式输出启用 96 字符滑动窗口跨分块 `Redact` / `Deny` 校验；`Deny` 命中时持久化 `status = content_filter` + `StatusDetailJson`，前端以结构化行内护栏卡片呈现而非普通文本。
  - 支持目标智能体过滤（`TargetAgentSlug`）、工具名通配符（`ToolNamePattern`，如 `evict_*`）、文本正则、关键词列表，以及 **JSON 嵌套参数路径断言**（如 `region == auth`、`payload.amount > 10000`，支持 `== != > >= < <= contains regex exists in` 与 `all/any` 逻辑组合）。
  - 4 种处置动作：`AutoApprove`（接入官方 GA `UseToolApproval` + `ReadOnlyToolsAutoApprovalRule` 实现低风险免弹窗放行）、`RequireApproval`（将只读或常规工具按参数阈值动态升级为 `ApprovalRequiredAIFunction`）、`Deny`（硬阻断）、`Redact`（掩码替换）。
  - **影子审计模式（`AuditOnly`）**：只写入 `agent_guardrail_logs` 观察命中效果而不实际阻断，便于灰度上线规则；前端提供在线 **Policy Simulator Sandbox** 预演规则匹配结果。
- **3 条内置种子规则**：
  1. `高危数据库 DDL 破坏语句硬阻断`（`PreModelCall` / `Deny` / `Enforce`）
  2. `认证会话缓存分区保护（禁止清理 auth 分区）`（`PreToolCall` / `evict_cache_target` / `region == auth` / `Deny` / `Enforce`）
  3. `非核心单缓存键清理自动放行`（`PreToolCall` / `evict_cache_target` / `cacheKey exists && region != auth` / `AutoApprove` / 默认 `AuditOnly`）
- **零越权底线**：无论智能体或护栏如何配置，所有工具调用与审批恢复时都会重新核验当前登录用户的实时 RBAC 权限码与实体 `RowVersion` 并发版本，杜绝权限提升与竞态覆盖。

### 3.9 外部 MCP 工具服务与数据库运维手册库（Skills）

- **外部 MCP 服务**：[McpClientConnector.cs](../src/server/EnterpriseAdmin.Agents/Mcp/McpClientConnector.cs)、[McpEndpointSecurityValidator.cs](../src/server/EnterpriseAdmin.Agents/Mcp/McpEndpointSecurityValidator.cs)、[AgentMcpServerService.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentMcpServerService.cs)。支持 Streamable HTTP / SSE 外部 MCP 服务注册、DPAPI 加密认证头、防 SSRF 私有网段校验、连通性探测与工具列表同步；内置连接池（5 分钟滑窗 TTL + 配置变更 `RowVersion` 自动失效 + `AsyncLocal` 请求级鉴权隔离），按 `RequiredPermission` 控制挂载边界。
- **运维手册库（Skills）**：[AgentRunbookItem](../src/server/EnterpriseAdmin.Agents/Context/DatabaseSkillsContextProvider.cs) + [EnterpriseAgentFactory.cs](../src/server/EnterpriseAdmin.Agents/Factory/EnterpriseAgentFactory.cs) + [AgentSkillService.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentSkillService.cs)。数据库 Runbook 统一封装为官方 `AgentInlineSkill` 并装配至 `AgentSkillsProvider`（渐进式披露、强制禁用脚本执行，同时支持宿主按需挂载外部文件级手册目录），并通过 `catalog.availableSkills` 暴露给前端 `/` 快捷命令自动补全。

### 3.10 事件驱动自动化与后台任务集成

- **告警自动只读 AI 诊断**：[AgentAlertDiagnosisService.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentAlertDiagnosisService.cs) + [OpsAlertDiagnosisReport.cs](../src/server/EnterpriseAdmin.Agents/Diagnostics/OpsAlertDiagnosisReport.cs)。监听 `AlertIncidentTriggered` 集成事件自动入队 Hangfire 任务，执行严格只读诊断并结合 [HistoricalKnowledgeContextProvider.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/HistoricalKnowledgeContextProvider.cs) 检索历史同类告警诊断，输出结构化根因报告并推送站内通知；告警详情抽屉支持查看历史诊断与手动触发重诊。
- **每日 08:00 巡检日报工作流**：[AgentOpsDigestService.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentOpsDigestService.cs) + [OpsDigestWorkflow.cs](../src/server/EnterpriseAdmin.Agents/Workflows/OpsDigestWorkflow.cs)。注册定时任务 `AgentDailyHealthDigestRecurringHandler`（默认 Cron `0 8 * * *`），执行 3 阶段（采集 → 分析 → 汇总）只读工作流生成 Markdown 巡检日报，支持在 `/agents/digests` 页面手动触发与分阶段查看。
- **通用后台只读 Agent 执行器**：[AgentBackgroundRunner.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentBackgroundRunner.cs) 暴露 `IAgentBackgroundRunner`，供其他业务模块无侵入调用；例如 [ExpenseSubmittedHandler.cs](../src/server/EnterpriseAdmin.Api/Modules/Expenses/Services/ExpenseSubmittedHandler.cs) 在高额报销单提交时自动触发非阻塞 AI 合规预检。

### 3.11 成本治理、质量反馈、审计追踪与动态系统设置

- **Token 预算、统计与模型质量反馈**：[AgentUsageService.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentUsageService.cs) 按 `mine / all` 维度聚合对话、告警诊断、巡检日报与工作流的 Token 消耗与趋势，并按 `(ProviderName, Model)` 聚合 `PositiveFeedbackCount` / `NegativeFeedbackCount`（前端 [AgentUsageDrawer.tsx](../src/web/src/features/agents/components/AgentUsageDrawer.tsx) 展示每日趋势柱状图与模型好评率）；支持单用户与全平台 UTC 每日 Token 硬限额。
- **审计与可观测性**：[AgentsModule.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/AgentsModule.cs) 注册了 **41 个**结构化审计元数据键（覆盖会话、工具调用、审批决策、模型切换、工作流/断点、知识库、记忆、护栏命中与消息质量反馈）；OpenTelemetry 暴露独立追踪源 `EnterpriseAdmin.Agents`。
- **10 项实时生效系统设置**（`group = agents`）：
  1. `AgentMaxToolRounds`（默认 `8`）
  2. `AgentRequireApprovalForWriteTools`（默认 `true`）
  3. `AgentContextCompactionEnabled`（默认 `true`）
  4. `AgentCompactionTokenBudget`（默认 `12000`）
  5. `AgentCompactionSummaryModel`（默认空，可选摘要专用轻量模型）
  6. `AgentAutoDiagnoseAlerts`（默认 `true`）
  7. `AgentOutputRedactionEnabled`（默认 `true`）
  8. `AgentDailyUserTokenBudget`（默认 `0`，不限）
  9. `AgentDailyGlobalTokenBudget`（默认 `0`，不限）
  10. `AgentFollowUpSuggestionsEnabled`（默认 `true`，控制回合后追问建议生成）

### 3.12 业务页面上下文联动、模块启停影响预览与首页概览

- **服务端页面上下文富化（`IAgentContextEnricher`）**：4 个业务模块通过 `AddAgentContextEnricher<T>()` 为 Copilot 自动补充当前实体的实时脱敏摘要（无需前端拼接敏感字段）：
  - `MonitoringAgentContextEnricher`（监控告警）、`AuditAgentContextEnricher`（审计事件与 Trace）、`AssetsAgentContextEnricher`（资产台账，Full 版）、`ExpensesAgentContextEnricher`（费用报销单，Full 版）。
- **模块宣言快捷动作（`ModuleAgentSpec.QuickActions`）**：`monitoring`、`audit`、`assets`、`expenses` 在各自 `*Module.cs` 中声明路由级快捷诊断指令，经 `GET /api/v1/agents/catalog` 下发至 Copilot 顶栏。
- **跨业务模块前端集成点**：
  - [AlertDetailDrawer.tsx](../src/web/src/features/monitoring/components/AlertDetailDrawer.tsx)：展示结构化 AI 根因诊断报告、历史诊断版本切换、手动触发重诊，并注册当前告警上下文联动 Copilot。
  - [AuditDetailDrawer.tsx](../src/web/src/features/audit/components/AuditDetailDrawer.tsx)：注册审计事件上下文并提供一键唤起 `audit-compliance-analyst` 深入排查 Trace 的入口。
  - [JobsPage.tsx](../src/web/src/features/jobs/pages/JobsPage.tsx)：对失败任务行提供一键唤起 `ops-troubleshooter` 诊断失败原因的操作按钮。
  - [ExpenseDetailPage.tsx](../src/web/src/features/expenses/pages/ExpenseDetailPage.tsx) & [AssetListPage.tsx](../src/web/src/features/assets/pages/AssetListPage.tsx)（Full 版）：通过 `useRegisterAgentContext()` 注册单据/列表上下文与专属智能体联动。
  - [ModulesPage.tsx](../src/web/src/features/modules/pages/ModulesPage.tsx) & [ModuleTogglePreviewModal.tsx](../src/web/src/features/modules/components/ModuleTogglePreviewModal.tsx)：展示各模块 AI 能力状态列、打开模块 AI 策略抽屉，并在禁用业务模块前预览受影响的 AI 工具与内置智能体清单。
  - [routes.ts](../src/web/src/features/agents/routes.ts) & [AgentOverviewCard.tsx](../src/web/src/features/agents/components/AgentOverviewCard.tsx)：以 `dashboardCards` + `dashboardShortcuts` 声明式接入首页仪表盘，展示待审批提醒、今日 Token 用量、活跃会话数与最新巡检日报。

---

## 4. 数据库 Schema、物理隔离与双版本迁移清单

### 4.1 主业务库 PostgreSQL（`DefaultConnection`）

共 **20 张**数据表（19 张位于 [AgentConfigurations.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Persistence/AgentConfigurations.cs) + 1 张模块策略表）：

| 表名 | 实体类 | 核心职责 |
| :--- | :--- | :--- |
| `agent_providers` | `AgentProviderRecord` | 多协议模型供应商、加密 API Key、模型清单与 `ContextWindowTokens` |
| `agent_definitions` | `AgentDefinitionRecord` | 智能体配置、提示词、工具/MCP/手册/知识库/子智能体/长期记忆绑定 |
| `agent_definition_revisions` | `AgentDefinitionRevisionRecord` | 智能体配置历史快照与回滚审计 |
| `agent_sessions` | `AgentSessionRecord` | 用户对话会话、绑定智能体/供应商/模型、`AgentMode`、Todo、最近上下文 Token、`ActiveLeafMessageId`（当前激活分支叶节点）与 `LastFollowUpSuggestionsJson` |
| `agent_messages` | `AgentMessageRecord` | 树状消息历史（`ParentMessageId`、`TurnId`）、正文内容、工具调用轨迹（含白名单完整 JSON）、附件元数据、消息级模型快照、终态状态（`Status`/`StatusDetailJson`）与服务端计时（`TimingJson`）；思考过程目前仅流式实时展示 |
| `agent_message_feedbacks` | `AgentMessageFeedbackRecord` | 消息级正/负质量反馈（`(MessageId, UserId)` 唯一约束，含分类、说明与供应商/模型快照用于聚合分析） |
| `agent_session_history_items` | `AgentSessionHistoryItemRecord` | 单源 PostgreSQL `ChatHistoryProvider` 逐次持久化记录（含 `TurnId` 支持按分支祖先路径精准回放） |
| `agent_background_runs` | `AgentBackgroundRunRecord` | 后台脱钩运行状态（`ChatTurn` / `WorkflowRun`）与最新事件序号 |
| `agent_run_events` | `AgentRunEventRecord` | 按 `Seq` 递增的 SSE 事件日志（支持断线 `afterSeq` 重放） |
| `agent_workflows` | `AgentWorkflowDefinitionRecord` | 6 模式工作流拓扑 JSON、`PublishAsAgent` 与权限配置 |
| `agent_workflow_runs` | `AgentWorkflowRunRecord` | 工作流运行记录、阶段状态、待审批载荷与 `LedgersJson`（双账本/评审轨迹） |
| `agent_workflow_checkpoints` | `AgentWorkflowCheckpointRecord` | PostgreSQL 持久化 Checkpoint 快照（支持任意步骤恢复重放） |
| `agent_memories` | `AgentMemoryRecord` | 跨会话个人与团队共享长期记忆（重要度、置顶、关键词与 RBAC 门槛） |
| `agent_guardrail_rules` | `AgentGuardrailRuleRecord` | 四切面动态安全护栏规则、JSON 参数断言条件、动作与 `Enforce/AuditOnly` 模式 |
| `agent_guardrail_logs` | `AgentGuardrailLogRecord` | 护栏拦截与影子审计流水（含 `TraceId`、规则快照与命中详情） |
| `agent_mcp_servers` | `AgentMcpServerRecord` | 外部 MCP 服务配置、加密认证头与已发现工具缓存 |
| `agent_skills` | `AgentSkillRecord` | 数据库运维手册库（Markdown）与可见权限码 |
| `agent_alert_diagnoses` | `AgentAlertDiagnosisRecord` | 告警自动/手动 AI 根因诊断报告记录 |
| `agent_ops_digests` | `AgentOpsDigestRecord` | 定时/手动多阶段运维巡检日报记录 |
| `module_agent_policies` | `ModuleAgentPolicy` | 业务模块级 AI 开关、读写工具治理与模块 Prompt 注入策略 |

### 4.2 独立向量数据库 PostgreSQL（`AgentVectorDb`）

由 [AgentVectorKnowledgeStore.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Services/AgentVectorKnowledgeStore.cs) 懒加载自动建表，与主库完全物理隔离：

| 表名 | 核心职责 |
| :--- | :--- |
| `kb_collections` | 向量知识库集合元数据（Embedding 供应商/模型、维度、切片大小/重叠、权限码与统计计数） |
| `kb_documents` | 文档元数据、来源类型/URI、内容哈希、状态（`Ready` / `Failed`）与分块数 |
| `kb_chunks` | 切片正文、Token 估算、原生 `vector(N)` 或 `real[]` 向量列、`tsvector` / `pg_trgm` 全文检索索引 |

### 4.3 双版本 EF Core 迁移演进（15 对，零模型漂移）

所有迁移均成对同步维护在 `src/server/EnterpriseAdmin.Api/Data/Migrations/`（Full 版）与 `src/server/EnterpriseAdmin.Api/Data/FrameworkMigrations/`（Framework 版），含幂等菜单与角色授权 SQL：

1. `AddAgentsModule`（基础会话/消息与权限菜单）
2. `AddAgentProviders`（多模型供应商）
3. `AddAgentMcpAndDiagnoses`（MCP 服务与告警自动诊断）
4. `AddAgentPhase3`（巡检日报与运维手册库）
5. `MoveAgentMenusToAiCenter`（收口至“智能体中心”一级目录）
6. `AddAgentProviderContextWindow`（供应商上下文窗口上限）
7. `AddAgentSessionLastContextTokens`（会话上下文 Token 追踪）
8. `AddAgentMessageModelSnapshot`（消息级模型快照）
9. `AddAgentDefinitionsPlatform`（智能体定义平台与版本历史）
10. `AddModuleAgentPolicies`（模块级 AI 策略）
11. `AddModuleAgentPrompt`（模块级 Prompt 注入配置）
12. `AddAgentWorkflowsAndRuns`（可视化工作流、后台可续传运行与 Checkpoint）
13. `AddAgentKnowledgeMemoriesGuardrails`（长期记忆、四切面护栏、工作流双账本/`PublishAsAgent`、智能体知识库/记忆绑定及新菜单）
14. `AddAgentSessionHistoryItems`（单源 PostgreSQL 历史表 `agent_session_history_items` 与逐次持久化）
15. `AddAgentChatEnhancements`（消息树 `ParentMessageId`/`TurnId`、状态与耗时字段、会话激活分支与追问建议缓存、`agent_message_feedbacks` 质量反馈表与索引）

---

## 5. 后端 REST & SSE API 接口总览

### 5.1 REST 与流式端点清单

所有接口均挂接 `[Authorize]`、`[ModuleOwner("agents")]` 与版本路由 `/api/v1/...`，共 **10 个 Agents 控制器（94 个端点）+ `ModulesController`（2 个模块 AI 策略端点）= 96 个端点**：

| 控制器 | 路由前缀 | 核心端点 | 权限要求 |
| :--- | :--- | :--- | :--- |
| [AgentsController.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Controllers/AgentsController.cs)（30） | `/api/v1/agents` | `GET catalog`（含 `availableSkills`）、`GET usage`（含反馈聚合）、`GET/POST alert-diagnoses/{alertId}`、会话 CRUD + `PATCH sessions/{id}/model` + `PATCH sessions/{id}/mode` + `GET sessions/{id}/messages?beforeMessageId=&limit=` + `PATCH sessions/{id}/active-branch` + `GET sessions/{id}/attachments/{fileId}`、消息反馈 `PUT/DELETE sessions/{id}/messages/{messageId}/feedback`、直连 SSE 流（`messages/stream`、`stream-with-attachments`、`approvals/stream`）、后台可续传运行（`POST sessions/{id}/runs`、`runs-with-attachments`、`approvals/runs`、`messages/{messageId}/reload-runs`、`messages/{messageId}/edit-runs`、`GET active-run`、`GET runs`、`GET runs/{runId}`、`POST runs/{runId}/cancel`、`POST runs/{runId}/inject`、`GET runs/{runId}/events`） | `agents.chat` |
| [AgentDefinitionsController.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Controllers/AgentDefinitionsController.cs)（12） | `/api/v1/agents/definitions` | `GET`、`GET {id}`、`POST`、`PUT {id}`、`DELETE {id}`、`GET tooling-catalog`、`POST {id}/clone`、`POST {id}/reset-builtin`、`GET {id}/revisions`、`POST {id}/revisions/{v}/rollback`、`GET {id}/export`、`POST import` | `agents.manage` |
| [AgentWorkflowsController.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Controllers/AgentWorkflowsController.cs)（11） | `/api/v1/agents/workflows` | `GET`、`GET {id}`、`POST`、`PUT {id}`、`DELETE {id}`、`POST {id}/clone`、`POST {id}/runs`、`GET runs`、`GET runs/{runId}`、`POST runs/{runId}/approve`、`POST runs/{runId}/checkpoints/{cpId}/resume` | 读/运行 `agents.chat`；写 `agents.manage` |
| [AgentKnowledgeController.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Controllers/AgentKnowledgeController.cs)（12） | `/api/v1/agents/knowledge` | `GET status`、`GET/POST/PUT/DELETE collections`、`GET/POST documents`、`POST documents/upload`、`GET documents/{id}/chunks`、`DELETE documents/{id}`、`POST collections/{id}/sync-diagnoses`、`POST search` | 查/检索 `agents.chat`；管/入库 `agents.manage` |
| [AgentMemoriesController.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Controllers/AgentMemoriesController.cs)（4） | `/api/v1/agents/memories` | `GET`（支持 `scope/category/moduleKey/keyword`）、`POST`、`PUT {id}`、`DELETE {id}` | `agents.chat`（`Shared` 写需 `agents.manage`） |
| [AgentGuardrailsController.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Controllers/AgentGuardrailsController.cs)（6） | `/api/v1/agents/guardrails` | `GET/POST/PUT/DELETE rules`、`POST evaluate`（沙盒模拟）、`GET logs`（按切面/动作筛选） | `agents.manage` |
| [AgentProvidersController.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Controllers/AgentProvidersController.cs)（7） | `/api/v1/agents/providers` | `GET`、`POST`、`PATCH {id}`、`DELETE {id}`、`POST {id}/default`、`POST {id}/test`、`POST models/discover` | `agents.manage` |
| [AgentMcpServersController.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Controllers/AgentMcpServersController.cs)（5） | `/api/v1/agents/mcp-servers` | `GET`、`POST`、`PATCH {id}`、`DELETE {id}`、`POST {id}/test` | `agents.manage` |
| [AgentSkillsController.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Controllers/AgentSkillsController.cs)（4） | `/api/v1/agents/skills` | `GET`、`POST`、`PATCH {id}`、`DELETE {id}` | `agents.manage` |
| [AgentDigestsController.cs](../src/server/EnterpriseAdmin.Api/Modules/Agents/Controllers/AgentDigestsController.cs)（3） | `/api/v1/agents/digests` | `GET`、`GET {id}`、`POST trigger` | `monitoring.read` |
| [ModulesController.cs](../src/server/EnterpriseAdmin.Api/Modules/ModuleManagement/Controllers/ModulesController.cs)（2） | `/api/v1/modules` | `GET/PUT {key}/agent-policy` | 模块管理权限 |

### 5.2 SSE 实时事件协议（`GET /api/v1/agents/runs/{runId}/events`）

- **对话运行事件**：`run_started`、`reasoning_delta`、`text_delta`、`tool_started`（含 `argumentsJson`）、`tool_completed`（含 `resultJson`）、`todos_updated`、`mcp_warning`、`guardrail_blocked`、`approval_required`、`message_injected`（实时纠偏注入确认）、`suggestions_updated`（回合后追问建议）、`run_completed`（含 `timing` / `lastContextTokens`）、`run_cancelled`（含部分消息 `messageId`）、`error`。
- **工作流运行事件**：`workflow_started`、`workflow_stage_started`、`workflow_stage_completed`、`workflow_ledger_updated`、`checkpoint_saved`、`approval_required`、`approval_resolved`、`workflow_warning`、`workflow_completed`。

---

## 6. 前端页面、菜单路由与组件矩阵

路由定义见 [src/web/src/features/agents/routes.ts](../src/web/src/features/agents/routes.ts)，全部归属一级菜单 **“智能体中心”（`dir.agents`）**，中英文国际化 **2872 个词条（19 个模块）100% 对等**，且所有 DTO 均纳入 [src/web/src/api/contractCheck.ts](../src/web/src/api/contractCheck.ts) 与双版本 OpenAPI 契约强校验。

### 6.1 页面与全局入口

| 路由路径 | 菜单名称 | 页面组件 | 权限码 | 核心功能 |
| :--- | :--- | :--- | :--- | :--- |
| `/agents` | AI 工作台 | [AgentWorkbenchPage.tsx](../src/web/src/features/agents/pages/AgentWorkbenchPage.tsx) | `agents.chat` | 多会话/分支对话（重跑/换模型重跑/编辑/切换）、执行与规划双模式、Shiki 高亮与 Mermaid 图表、结构化领域工具卡片、划词引用、`/` 命令与 `@` 提及、流式排队/实时纠偏、草稿自动恢复、语音朗读/听写、Markdown 导出、右侧对话地图、`Ctrl+F` 会话搜索、向上游标分页与 >80 条虚拟滚动、质量反馈、批量 HITL 审批、Todo 清单、工具/用量/长期记忆抽屉、支持 `wf:<slug>` 已发布工作流角色 |
| `/agents/definitions` | 智能体管理 | [AgentDefinitionsPage.tsx](../src/web/src/features/agents/pages/AgentDefinitionsPage.tsx) | `agents.manage` | 智能体 CRUD、能力/工具/MCP/手册/知识库/Sub-Agent/记忆绑定、版本 Diff 与回滚、克隆/重置、JSON 导入导出 |
| `/agents/workflows` | 多智能体工作流 | [AgentWorkflowsPage.tsx](../src/web/src/features/agents/pages/AgentWorkflowsPage.tsx) | `agents.chat` | 6 模式模板编排、节点异构模型、`PublishAsAgent`、SVG 拓扑与 Mermaid 源码、后台流式执行、全模式工具级审批、Magentic 双账本与计划签批/修订、Checkpoint 时间线重放 |
| `/agents/digests` | 巡检日报 | [AgentDigestsPage.tsx](../src/web/src/features/agents/pages/AgentDigestsPage.tsx) | `monitoring.read` | 每日巡检报告列表、3 阶段执行明细抽屉、报告复制与手动触发 |
| `/agents/knowledge` | 向量知识库 | [AgentKnowledgePage.tsx](../src/web/src/features/agents/pages/AgentKnowledgePage.tsx) | `agents.chat` | 物理隔离状态卡（`pgvector_hnsw` / `simd_float4_array` + DBA SQL）、集合与文档管理、文件上传、告警诊断同步、分块预览、RRF 混合检索沙盒 |
| `/agents/providers` | 模型供应商 | [AgentProvidersPage.tsx](../src/web/src/features/agents/pages/AgentProvidersPage.tsx) | `agents.manage` | 5 种协议配置、自动发现模型、连通性测试与默认供应商切换 |
| `/agents/mcp-servers` | MCP 工具服务 | [AgentMcpServersPage.tsx](../src/web/src/features/agents/pages/AgentMcpServersPage.tsx) | `agents.manage` | 外部 MCP 注册、认证头安全管理与工具发现同步 |
| `/agents/skills` | 运维手册库 | [AgentSkillsPage.tsx](../src/web/src/features/agents/pages/AgentSkillsPage.tsx) | `agents.manage` | Markdown 排障手册 CRUD、实时预览与权限码绑定 |
| `/agents/guardrails` | 安全策略护栏 | [AgentGuardrailsPage.tsx](../src/web/src/features/agents/pages/AgentGuardrailsPage.tsx) | `agents.manage` | 四切面规则 CRUD、JSON 参数路径断言编排、在线模拟沙盒与拦截/影子审计流水 |
| 全局侧边抽屉 | 全局 AI 助手 | [AgentCopilotDrawer.tsx](../src/web/src/features/agents/components/AgentCopilotDrawer.tsx) | `agents.chat` | 随业务路由与实体上下文动态联动、快捷指令触发、历史对话切换、会话搜索、分支/反馈/分页/富渲染与长期记忆管理 |
| 首页工作台卡片 | AI 概览卡片 | [AgentOverviewCard.tsx](../src/web/src/features/agents/components/AgentOverviewCard.tsx) | `agents.chat` | 仪表盘展示待审批会话提醒、今日个人 Token 用量、活跃会话数、最新巡检日报与快捷跳转入口 |

### 6.2 对话体验核心子模块（`src/web/src/features/agents/`）

| 模块文件 | 职责 |
| :--- | :--- |
| [hooks/useAgentSessionStream.ts](../src/web/src/features/agents/hooks/useAgentSessionStream.ts) | 后台运行自动续传、SSE 事件分发、TTFT/吞吐计时、重连横幅、行内护栏、中止快照、追问建议与实时纠偏注入 |
| [hooks/useAgentSessionActions.ts](../src/web/src/features/agents/hooks/useAgentSessionActions.ts) | 工作台与 Copilot 共享的向上游标分页、重跑/换模型重跑、行内编辑、分支切换与正/负质量反馈动作 |
| [hooks/useComposerDraft.ts](../src/web/src/features/agents/hooks/useComposerDraft.ts) | 按 `sessionId` 持久化未发送草稿（防抖保存、LRU 20、7 天过期与一键恢复/丢弃） |
| [components/AgentApprovalCard.tsx](../src/web/src/features/agents/components/AgentApprovalCard.tsx) | 单条写工具 HITL 审批卡片与多工具并发批量审批面板（`AgentBatchApprovalPanel`） |
| [components/AgentAttachments.tsx](../src/web/src/features/agents/components/AgentAttachments.tsx) | 附件缩略图条、剪贴板粘贴/拖拽上传与格式化文本/JSON 预览弹窗 |
| [components/AgentModelSwitcher.tsx](../src/web/src/features/agents/components/AgentModelSwitcher.tsx) | 可搜索多供应商/模型切换下拉框与思考强度（`auto/none/low/medium/high/xhigh`）选择器 |
| [components/AgentSessionSidebar.tsx](../src/web/src/features/agents/components/AgentSessionSidebar.tsx) | 按「今天 / 近 7 天 / 更早」分组的可折叠会话侧边栏与快捷入口 |
| [components/AgentComposerTriggers.tsx](../src/web/src/features/agents/components/AgentComposerTriggers.tsx) | `/` 快捷命令（模式/新建/工具/记忆/用量/导出/技能）与 `@` 上下文提及（工具/协作智能体/页面上下文）弹层 |
| [components/AgentSyntaxHighlighter.tsx](../src/web/src/features/agents/components/AgentSyntaxHighlighter.tsx) | 基于 `shiki/core` 的按需懒加载语法高亮器（明暗双主题自适应） |
| [components/AgentMermaidBlock.tsx](../src/web/src/features/agents/components/AgentMermaidBlock.tsx) | 严格安全模式 Mermaid 渲染器（流式占位、失败回退、复制源码、弹窗放大） |
| [components/tool-ui/StructuredToolCard.tsx](../src/web/src/features/agents/components/tool-ui/StructuredToolCard.tsx) | 4 类领域工具结构化 UI 卡片（系统概况 KPI、监控告警、知识命中、长期记忆胶囊含撤销） |
| [components/AgentConversationMap.tsx](../src/web/src/features/agents/components/AgentConversationMap.tsx) | 工作台右侧对话轮次导航标尺（≥3 轮自动展示，悬停预览、点击平滑跳转） |
| [components/AgentConversationSearch.tsx](../src/web/src/features/agents/components/AgentConversationSearch.tsx) | 会话内 `Ctrl+F` 搜索栏（上下定位、上下文高亮预览与命中分布刻度条） |
| [utils/exportConversation.ts](../src/web/src/features/agents/utils/exportConversation.ts) | 整会话完整对话导出为格式化 Markdown 文件 |

---

## 7. 配置项与本地启动运维指南

### 7.1 关键配置项

配置文件已同步更新至 [appsettings.json](../src/server/EnterpriseAdmin.Api/appsettings.json)、[appsettings.Development.json](../src/server/EnterpriseAdmin.Api/appsettings.Development.json)、[appsettings.schema.json](../src/server/EnterpriseAdmin.Api/appsettings.schema.json) 与 [.env.example](../.env.example)：

- **`ConnectionStrings:DefaultConnection`**：主业务 PostgreSQL 数据库连接串。
- **`ConnectionStrings:AgentVectorDb`**：**必须与主库物理隔离**的独立向量 PostgreSQL 数据库连接串（开发默认 `enterprise_admin_vectors_dev`）。
- **可选环境变量引导**（未在数据库中配置供应商时回退生效）：
  - `Agents__Enabled`、`Agents__Provider`、`Agents__Model`、`Agents__Endpoint`、`Agents__ApiKey`
  - 或标准环境变量：`OPENAI_API_KEY`、`AZURE_OPENAI_API_KEY`、`ANTHROPIC_API_KEY`、`GEMINI_API_KEY` / `GOOGLE_GENAI_API_KEY`。
- **可选 DBA 启用原生 pgvector HNSW 加速**（在独立向量库中以具备权限的账号执行）：
  ```sql
  CREATE EXTENSION IF NOT EXISTS vector;
  CREATE EXTENSION IF NOT EXISTS pg_trgm;
  ```

### 7.2 本地启动命令

```powershell
# 1. 应用主库迁移（首次或拉取新迁移后）
dotnet ef database update --project src/server/EnterpriseAdmin.Api

# 2. 启动后端 API (http://localhost:5010)
Set-Location "src\server\EnterpriseAdmin.Api"
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --launch-profile http

# 3. 启动前端 Dev Server (http://localhost:5173，已代理 /api /hubs /health /hangfire -> 5010)
Set-Location "src\web"
npm run dev
```

---

## 8. 自动化测试覆盖与验证门禁

### 8.1 自动化测试套件

- **后端 xUnit（`tests/EnterpriseAdmin.UnitTests/`，共 4 个 Agent 测试文件 / 76 个 Agent 用例）**：
  - [AgentsModuleUnitTests.cs](../tests/EnterpriseAdmin.UnitTests/AgentsModuleUnitTests.cs)：智能体基础能力、工具权限、动态工具目录、双模式切换、MCP 连接池/Skills、脱敏与设置。
  - [AgentWorkflowsAndRunsUnitTests.cs](../tests/EnterpriseAdmin.UnitTests/AgentWorkflowsAndRunsUnitTests.cs)：基础工作流、全模式工具级审批、后台运行持久化、`afterSeq` 严格重放、所有权校验与取消。
  - [AgentPlatformNextWaveUnitTests.cs](../tests/EnterpriseAdmin.UnitTests/AgentPlatformNextWaveUnitTests.cs)：`Anthropic`/`GoogleGemini` 工厂与 Embedding、向量库物理隔离拒绝对等主库、Hybrid RRF 排序、四切面 Guardrail（JSON 参数断言 / 96 字符流式滑窗 / 影子模式 / `AutoApprove` / `Deny` / `Redact`）、长期记忆召回与工具注入、`Magentic`/`WriterCritic`/`Workflow.AsAIAgent()`。
  - [AgentChatEnhancementsUnitTests.cs](../tests/EnterpriseAdmin.UnitTests/AgentChatEnhancementsUnitTests.cs)：`FollowUpSuggestionGenerator` 结构化输出与降级解析、`search_knowledge_base` 文本输出结构化提取、`ResolveMessageTree` 分支树解析、重跑/编辑分叉/切换分支与 `PostgresChatHistoryProvider` 分支隔离、消息反馈与 `AgentUsageService` 聚合、55 条消息游标分页、运行中实时纠偏注入（`EnableMessageInjection`）与中止部分消息落库。
- **前端 Vitest（`src/web/test/features/agents/`，共 13 个测试文件 / 45 个用例；全站共 31 个测试文件 / 99 个用例）**：
  - `AgentWorkbenchPage.test.tsx`、`AgentChatEnhancements.test.tsx`、`AgentCopilotDrawer.test.tsx`、`AgentOverviewCard.test.tsx`、`AgentDefinitionsPage.test.tsx`、`AgentWorkflowsPage.test.tsx`、`AgentKnowledgePage.test.tsx`、`AgentGuardrailsPage.test.tsx`、`AgentMemoriesAndWorkflowNextWave.test.tsx`、`AgentProvidersPage.test.tsx`、`AgentMcpServersPage.test.tsx`、`AgentSkillsPage.test.tsx`、`AgentDigestsPage.test.tsx`。

### 8.2 全量校验命令与门禁结果

| 检查项 | 命令 | Full 版结果 | Framework 版结果 |
| :--- | :--- | :--- | :--- |
| 后端构建 | `dotnet build src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj -c Debug -p:IncludeExampleModules=<true\|false> -p:MigrationSet=<Full\|Framework>` | **0 warnings, 0 errors** | **0 warnings, 0 errors** |
| 后端单元测试 | `dotnet test tests/EnterpriseAdmin.UnitTests/EnterpriseAdmin.UnitTests.csproj`（Framework 加 `-p:IncludeExampleModules=false`） | **248 passed, 0 failed**（含 76 项 Agent 测试） | **176 passed, 0 failed** |
| EF Core 模型漂移 | `dotnet ef migrations has-pending-model-changes --project src/server/EnterpriseAdmin.Api --no-build` | **0 pending changes** | **0 pending changes** |
| 模块路由与清单契约 | `node scripts/check-modules.mjs Debug`（Framework 加 `--edition=framework`） | **32 routes / 6 jobs 通过** | **28 routes / 4 jobs 通过** |
| 前端国际化校验 | `npm run check:i18n` | **19 模块 / 2872 键 100% 对齐** | 同左 |
| TypeScript & OpenAPI 契约 | `npm run typecheck` / `npm run typecheck:framework` | **0 errors** | **0 errors** |
| ESLint | `npm run lint` | **0 warnings, 0 errors** | 同左 |
| 前端 Agents 单元测试 | `npx vitest run test/features/agents` | **13 files / 45 tests passed** | 同左 |
| 前端全量单元测试 | `npm run test` | **31 files / 99 tests passed** | 同左 |
| 前端生产构建 | `npm run build` / `npm run build:framework` | **通过**（Shiki/Mermaid 按需拆包） | **通过** |
