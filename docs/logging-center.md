# 审计、日志与链路追踪中心（Logging Module）

本文档介绍全新设计的独立逻辑模块 `Modules/Logging`（后端位于 `src/server/EnterpriseAdmin.Api/Modules/Logging/`，前端位于 `src/web/src/features/logging/`）。该模块通过可插拔的收集管线与切面实现 **100% 自动日志采集**（业务服务零手写审计日志）、**PostgreSQL 18 原生按月分表与批量写入**、**敏感字段统一打码**、**多维度（TraceId / 用户 / 会话 / 客户端 IP）时间线与流向图关联**，以及 **可配置的数据保留天数与分区级零膨胀清理**。

---

## 1. 模块边界与目录结构

```text
src/server/EnterpriseAdmin.Api/Modules/Logging/
├── Contracts/        # 对外稳定契约（ILogPublisher、ILogEvent、事件常量、导出/登录历史读接口）
├── Domain/           # 纯领域实体（10 张分区表实体）与纯策略（SensitiveDataMasker、DeviceClassifier）
├── Pipeline/         # 可插拔管线（Enrich -> Filter -> Redact -> BoundedChannel -> Worker）与全量 Controller.Action 标题映射
├── Collectors/       # 自动采集切面（HTTP 中间件、MVC Filter、EF 拦截器、权限装饰器、出站 HTTP Handler、ILoggerProvider）
├── Infrastructure/   # EF 配置、10 类 OCP CategoryHandler、批量 Sink、IP2Region 离线归属地、PostgreSQL 月度分区管理、查询与关联引擎
├── Api/              # LoggingController（/api/v1/logging/*）与查询/关联 DTO
├── LoggingModule.cs  # 模块清单（权限、13 项菜单、DI 与 EF 模型注册）
└── LoggingHostExtensions.cs
```

**解耦与架构不变量（由 `ArchitectureTests` 强制校验）**：
- 业务模块（Organization / Permissions / System / Announcements / Transfers / Files / Expenses / Assets / Monitoring）**不得引用** `Modules.Logging` 或 `ILogPublisher`，无需任何手写审计代码。
- `Modules.Logging.Domain` 保持纯领域层，零 ASP.NET Core / EF Core / Hangfire / CAP 依赖。
- 新增新的日志类别仅需实现 `ILogEvent` + `ILogCategoryHandler` 并注册 DI，无需修改 `LogPipeline`、`EfBatchLogSink`、`LogCorrelationService` 或 `LoggingDataRetentionStore`。

---

## 2. 10 类分区日志表与菜单路由

全部日志菜单收口于一级目录 `dir.logging`（日志与追踪），由权限 `logging.read` 控制查看、`logging.export` 控制操作日志导出：

| 序号 | 日志类型 | 分区父表 (`relkind='p'`) | 前端路由 | 前端页面 | 自动采集切面 | 默认保留天数 |
| :---: | --- | --- | --- | --- | --- | :---: |
| 0 | 链路追踪关联 | （跨 10 表多维聚合） | `/logging/correlation` | `LogCorrelationPage` | `LogCorrelationService`（时间线 + 流向图） | — |
| 1 | 访问日志 | `log_access` | `/logging/access` | `AccessLogsPage` | `HttpAccessLogMiddleware` | 30 天 |
| 2 | 操作日志 | `log_operations` | `/logging/operations` | `OperationLogsPage` | `OperationLogActionFilter`（全量双语 `TitleKey` 映射、IP、IP2Region 城市/运营商归属地、浏览器、系统、设备） | 180 天 |
| 3 | 登录日志 | `log_auth` | `/logging/auth` | `AuthLogsPage` | `AuthService` / `UserSessionService` / `IpAllowlistMiddleware`（个人中心读 `/api/v1/me/auth-history`） | 180 天 |
| 4 | 异常日志 | `log_exceptions` | `/logging/exceptions` | `ExceptionLogsPage` | `GlobalExceptionHandler` + `LoggerExceptionCaptureProvider` + Hangfire/CAP 异常钩子 | 90 天 |
| 5 | 数据变更日志 | `log_data_changes` | `/logging/data-changes` | `DataChangeLogsPage` | `EntityChangeLogInterceptor`（Insert / Update / Delete / SoftDelete / Restore） | 180 天 |
| 6 | 字段变更历史 | `log_field_changes` | `/logging/field-changes` | `FieldChangeLogsPage` | `EntityChangeLogInterceptor`（每字段变更前后值，支持按表/实体/字段检索） | 180 天 |
| 7 | 权限变更日志 | `log_permission_changes` | `/logging/permission-changes` | `PermissionChangeLogsPage` | `EntityChangeLogInterceptor`（Role / RolePermissionGrant / RoleMenu / UserRole / MenuItem） | 365 天 |
| 8 | 策略命中日志 | `log_policy_hits` | `/logging/policy-hits` | `PolicyHitLogsPage` | `LoggingAuthorizationScopeDecorator` + CSRF / IP 白名单 / 维护模式 / 强制改密 / 模块状态中间件 | 90 天 |
| 9 | 出站 HTTP 日志 | `log_outbound_http` | `/logging/outbound-http` | `OutboundHttpLogsPage` | `OutboundHttpLoggingHandler`（通过 `LoggingHttpMessageHandlerBuilderFilter` 自动注入所有 `IHttpClientFactory` 客户端） | 30 天 |
| 10 | 系统事件与消息日志 | `log_system_events` | `/logging/system-events` | `SystemEventLogsPage` | `JobExecutionHelper`（Hangfire 后台任务）+ `RecurringTaskExecutor`（定时任务）+ `CapIntegrationEventBus` / `CapEventLogSubscribeFilter`（CAP 发布与消费）+ `SignalRRealtimePublisher`（SignalR 实时推送） | 90 天 |

---

## 3. 可插拔采集管线与可靠性保障

```mermaid
flowchart LR
    subgraph Collectors["自动采集切面 (Collectors)"]
        C1["HttpAccessLogMiddleware"]
        C2["OperationLogActionFilter"]
        C3["Auth / Session / Security Guards"]
        C4["GlobalExceptionHandler + ILoggerProvider"]
        C5["EntityChangeLogInterceptor\n(SaveChanges + IDbTransaction)"]
        C6["LoggingAuthorizationScopeDecorator"]
        C7["OutboundHttpLoggingHandler"]
    end

    subgraph Pipeline["LogPipeline (OCP 管线)"]
        E["ILogEnricher\nTraceId / Actor / Session / IP / 离线归属地 / UA 设备"]
        F["ILogFilter\n热更新运行策略 + 防递归自滤"]
        R["ILogRedactor\nSensitiveDataMasker 敏感值打码与长度截断"]
        Q["LogIngestionChannel\nBoundedChannel(10,000) 非阻塞背压"]
        W["LogIngestionWorker\n200 条 / 1s 批量落库 + 停机排空"]
    end

    subgraph Storage["PostgreSQL 18 按月分区表"]
        S["EfBatchLogSink -> 9x ILogCategoryHandler"]
        P[("log_* 父表 (PARTITION BY RANGE CreatedAtUtc)\n+ {table}_yYYYYmMM 月分区 + {table}_default")]
    end

    C1 & C2 & C3 & C4 & C5 & C6 & C7 --> E --> F --> R
    R -->|"异步批量"| Q --> W --> S --> P
    R -->|"强一致立即写 (登录/安全拒绝/5xx)"| S
```

### 核心保障机制

1. **事务级零幽灵差异**：`EntityChangeLogInterceptor` 同时实现 `SaveChangesInterceptor` 与 `IDbTransactionInterceptor`，并以精确的 `DbTransaction` 实例为键使用 `ConditionalWeakTable` 暂存事件。只有显式 `TransactionCommitted` 或无显式事务的 `SavedChanges` 才会发布事件；事务回滚、异常失败或 `Dispose` 隐式回滚都会彻底丢弃暂存数据，绝不产生幽灵日志。
2. **全链路敏感值打码**：`SensitiveDataMasker`（纯领域策略，零框架依赖）在写入前对所有密码、令牌、密钥、Cookie、`Authorization` 头、查询参数、连接串、Bearer JWT、JSON 嵌套敏感字段与 `IsSecret` 系统参数统一替换为 `***`。
3. **离线隐私友好 IP 归属地与设备解析**：`Ip2RegionLocationResolver` 基于 `IP2Region.Net` 与内置离线 `ip2region_v4.xdb`（全内存 `CachePolicy.Content` 纳秒级查询，支持通过配置项 `Logging:Ip2RegionDbPath` / `Logging:Ip2RegionV6DbPath` 覆盖或扩展 IPv6 离线库）实现城市与运营商级离线解析（例如 `中国·浙江省·杭州市·阿里云`），内网/回环直接返回本地分类，库文件缺失时自动降级到 `DefaultIpLocationResolver`，全程绝不向第三方发送用户 IP；`DeviceClassifier` 自动提取浏览器、操作系统与设备类型（Desktop / Mobile / Tablet / Bot / ApiClient）。
4. **原生 PostgreSQL 按月分表与零膨胀清理**：
   - 10 张日志表均为 `PARTITION BY RANGE ("CreatedAtUtc")`，主键 `("Id", "CreatedAtUtc")`。
   - `LogPartitionBootstrapService` 与清理任务调用 `LogPartitionManager.EnsurePartitionsAsync` 预建上月、当月及未来 3 个月的月度子分区与兜底 `_default` 分区（使用 `current_schema()`，兼容 `public` 与多 Schema 隔离环境）。
   - `LoggingDataRetentionStore` 对完全过期的整月分区执行 `DROP TABLE` 实现 O(1) 零表膨胀回收，对边界月残留记录按批删除。

---

## 4. 多维度关联分析（时间线 + 流向图）

端点：`GET /api/v1/logging/correlate`

- **支持维度**：至少指定 `traceId`、`userId`、`sessionId`、`clientIp` 之一，可选 `fromUtc` / `toUtc`（默认 7 天、上限 31 天）与单类上限 `limit`。
- **返回结构**：
  - `summary`：总事件数、错误事件数、涉及 Trace/用户/会话/IP 去重数、各类别计数与起止时间。
  - `timeline`：跨 10 张表合并排序的统一时间线，支持点击任意节点查看脱敏结构化详情。
  - `flowGraph`：分层有向图（客户端/身份 → 访问入口 → 业务操作 → 安全策略 → 数据/字段/权限变更 → 出站 HTTP / 系统事件（后台任务、定时任务、CAP 消息、SignalR 推送） → 异常），前端 `LogFlowGraph` 以 SVG 贝塞尔连线渲染，支持节点点击联动过滤时间线与错误路径高亮。

---

## 5. 可配置系统参数（`SystemSettingValidator`）

在「系统参数 → 数据保留与日志采集」分组下可热更新：

- **采集策略**：`AccessLogMode`（`off` / `mutations_and_errors` / `all`）、`SlowRequestThresholdMs`、`DataChangeLogEnabled`、`PolicyHitLogMode`（`off` / `denies_only` / `denies_and_mutations` / `all`）、`ExceptionLogRecord4xx`、`OutboundHttpLogEnabled`、`OutboundHttpBodyMaxLength`。
- **保留天数与清理**：`RetentionCleanupEnabled` 及 10 张日志表各自的 `*RetentionDays`（含 `SystemEventLogRetentionDays`，默认 90 天；审计与认证类下限 30 天），支持通过 `POST /api/v1/system/retention/preview` 干跑预览待清理数量，由每日定时任务 `RetentionCleanupRecurringHandler` 或手动触发执行清理。

---

## 6. 项目日志分析智能体（`log-analyst`）

- **内置智能体**：由 `LoggingModule` 通过 `services.AddEnterpriseAgent` 自注册 `log-analyst`（项目日志分析助手，归属 `logging` 模块，要求实时具备 `logging.read` 权限，严格只读零写工具，可在「模块管理 → AI 策略」独立启停与配置）。
- **9 个只读分析工具**（[LoggingAgentTools.cs](../src/server/EnterpriseAdmin.Api/Modules/Logging/Agents/LoggingAgentTools.cs)）：
  - `get_log_health_summary`：全站 10 类日志健康快照、异常 Top 聚类、慢请求路由、登录失败 IP/归属地与后台异步失败统计（前端工作台与 Copilot 渲染为 `LogHealthSummaryToolCard` 结构化 KPI 卡片）；
  - `search_exception_logs`、`search_access_and_outbound_logs`、`search_security_and_auth_logs`、`search_data_and_field_changes`、`search_system_event_logs`：按专题覆盖全部 10 张分区表；
  - `correlate_logs_multidim`、`search_audit_events`、`lookup_audit_trace`：跨 10 表按 `TraceId / UserId / SessionId / ClientIp` 聚合时间线与因果追踪。
- **上下文感知与一键分析**：`LoggingAgentContextEnricher` 自动识别 `OperationLog`、`ExceptionLog`、`SystemEventLog`、`TraceId` 与 `ClientIp`；操作日志、异常日志、系统事件日志及链路追踪页面均通过 `@/shared/agent/context` 零耦合接入全局 AI Copilot。
