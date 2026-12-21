# 日志中心说明文档

本文档全面介绍 EnterpriseAdmin 的 **日志中心（Logging Center）** 架构设计、8 类结构化日志的采集范围与数据模型、全链路 `TraceId` 追踪、安全脱敏、运行时热配置、数据保留清理及运维排查指南。

---

## 1. 概述与菜单结构

日志中心归属必选核心模块 `audit`（定义见 `src/server/EnterpriseAdmin.Api/Modules/Audit/AuditModule.cs`），在左侧导航中统一收口到一级目录 **`dir.logs`（日志中心）** 下，包含 8 类日志视图：

| 序号 | 菜单名称 | 菜单编码 (`Code`) | 前端路由 (`Path`) | 前端页面组件 | 对应数据表 | 写入策略 |
| :---: | --- | --- | --- | --- | --- | --- |
| 1 | 登录日志 | `menu.login_logs` | `/audit/login-logs` | `LoginLogsPage` | `login_logs` | 认证链路同步写入 |
| 2 | 操作日志 | `menu.audit` | `/audit` | `AuditLogPage` | `audit_events` | 全局过滤器异步批量 / 安全拒绝同步兜底 |
| 3 | 异常日志 | `menu.exception_logs` | `/logs/exceptions` | `ExceptionLogsPage` | `exception_logs` | 5xx 同步兜底 / 后台与 Logger 异步批量 |
| 4 | 差异日志 | `menu.diff_logs` | `/logs/diffs` | `DiffLogsPage` | `diff_logs` | 事务提交后异步批量 |
| 5 | 消息日志 | `menu.message_logs` | `/logs/messages` | `MessageLogsPage` | `message_logs` | 事务提交后 / 推送后异步批量 |
| 6 | 请求日志 | `menu.request_logs` | `/logs/requests` | `RequestLogsPage` | `request_logs` | 中间件异步批量 |
| 7 | 事件日志 | `menu.event_logs` | `/logs/events` | `EventLogsPage` | `event_logs` | 发布/消费/任务执行后异步批量 |
| 8 | 文件日志 | `menu.file_logs` | `/logs/files` | `FileLogsPage` | `file_logs` | 全局过滤器与 EF 拦截器自动异步批量 |

> **权限模型**：全部 8 类日志页面与只读查询接口统一沿用既有权限 **`audit.read`**（默认随 `ProductionMenuInitializer` 自动授权给内置角色 `SYSTEMADMIN` 与 `AUDITOR`）。操作日志导出按钮受按钮编码 `btn.audit.export` 控制。
>
> **向后兼容**：原有 `/audit`、`audit_events` 与 `/audit/login-logs`、`login_logs` 保持原路由与表结构不变；既有数据库在执行 `--init-menus` 后会自动将顶级 `menu.audit` 与 `menu.login_logs` 平滑归组至 `dir.logs` 下。

### 1.1 全自动采集机制一览（业务代码零手动日志声明）

全部 8 类日志均由框架层中间件、全局 MVC Filter、EF Core 拦截器、消息/事件管线与 `ILoggerProvider` **100% 自动采集**。业务控制器、业务服务与后台任务中**不再需要**任何手动 `IAuditWriter`、`[AuditAction]`、`[SkipAutoAudit]` 或 `IStructuredLogWriter.EnqueueFile(...)` 声明：

| 日志类型 | 框架级自动采集切面 | 覆盖范围与说明 |
| --- | --- | --- |
| **操作日志** | `AutoAuditActionFilter` + 3 个自动安全中间件（`GlobalExceptionHandler` / `CsrfValidationMiddleware` / `IpAllowlistMiddleware`） | 自动捕获全部 `/api/*` 写请求（`POST`/`PUT`/`PATCH`/`DELETE`）与敏感导出下载（`GET /api/v1/jobs/{id}/result`），自动提取动作名 `{controller}.{action}`、资源 ID（路由参数/入参/2xx 返回 DTO `Id`）、操作人与业务异常码；权限拒绝（403）、CSRF 与 IP 白名单拒绝由安全中间件即时同步落库，且自动避免重复记录 |
| **文件日志** | `AutoFileLogFilter` + `DataDiffSaveChangesInterceptor` | `AutoFileLogFilter` 自动捕获全部 `IFormFile` 上传与 `FileResult` 下载/预览/任务结果下载（自动识别 `Upload` / `Download` / `Preview` / `JobResultDownload` 并提取 `FileId`/`Purpose`/`DurationMs`）；`DataDiffSaveChangesInterceptor` 在数据库事务提交后自动捕获 `StoredFile` 状态变迁（`Active → Deleted` 记录 `Delete`，`Deleted → Active/Missing` 记录 `Restore`） |
| **异常日志** | `GlobalExceptionHandler` + `ExceptionLogLoggerProvider` + Hangfire / CAP 过滤器 | 自动捕获 HTTP 5xx（及可选 4xx）、全应用所有 `_logger.LogError(ex, ...)`、后台任务与集成事件异常，通过 `StructuredExceptionTracker` 自动去重 |
| **差异日志** | `DataDiffSaveChangesInterceptor` | 自动捕获 `AppDbContext` 业务实体的字段级 `Insert`/`Update`/`Delete` 前后值，仅在事务提交后投递并自动剔除凭据字段与日志表 |
| **请求日志** | `RequestLoggingMiddleware` | 自动捕获 `/api/*` 入站请求耗时、状态码、流量字节与慢请求，自动跳过正常 GET 日志查询以防递归 |
| **事件日志** | `CapIntegrationEventBus` + `CapEventLogSubscribeFilter` + `HangfireJobInfrastructure` + `RecurringTaskExecutor` | 自动捕获集成事件发布/消费与后台/定时任务执行全生命周期 |
| **消息日志** | `NotificationCommitInterceptor` + `SignalRRealtimePublisher` | 自动捕获站内通知、公告投递/撤回及 SignalR 实时推送结果 |
| **登录日志** | `ILoginLogWriter`（认证/会话核心基础设施） | 覆盖账号登录成功/失败/锁定、主动退出、强制下线及 IP 白名单拒绝事件 |

---

## 2. 总体架构与采集管线

为避免高频日志写入阻塞业务请求或导致数据库事务循环触发，系统区分 **强一致合规日志（同步写入）** 与 **高吞吐运维诊断日志（有界异步管线）**：

```mermaid
flowchart LR
    subgraph Producers["全自动采集切面（Producers）"]
        P1["Auth / Session\nLoginLogWriter"]
        P2["AutoAuditActionFilter\n+ 安全中间件 (403/CSRF/IP)"]
        P3["GlobalExceptionHandler\nExceptionLogLoggerProvider\nHangfire / CAP 错误"]
        P4["DataDiffSaveChangesInterceptor\n(实体差异 + StoredFile 生命周期)"]
        P5["RequestLoggingMiddleware\n(/api/* 入站请求)"]
        P6["NotificationCommitInterceptor\nSignalRRealtimePublisher"]
        P7["CapIntegrationEventBus\nCapEventLogSubscribeFilter\nHangfire / RecurringTask"]
        P8["AutoFileLogFilter\n(上传/下载/预览/结果导出)"]
    end

    subgraph SyncPath["即时同步兜底通道"]
        DBSync[("PostgreSQL\nlogin_logs / audit_events (安全拒绝)\nexception_logs (5xx 兜底)")]
    end

    subgraph AsyncPath["非阻塞异步采集管线"]
        Redactor["LogRedactor\n(敏感键脱敏 + 截断)"]
        Channel["LogIngestionChannel\n(Bounded Channel, 容量 10,000)\n满载丢弃 + AppMetrics 计数"]
        Worker["LogIngestionWorker\n(每 100 条或 1s 批量落库\n停机排空 + 异常隔离)"]
        DBAsync[("PostgreSQL\naudit_events / exception_logs / diff_logs\nrequest_logs / message_logs\nevent_logs / file_logs")]
    end

    subgraph Query["查询与关联"]
        API["StructuredLogsControllers\n/api/v1/logs/*"]
        Trace["TraceTimelineService\n/api/v1/logs/trace/{traceId}"]
        UI["前端日志中心 + TraceTimelineDrawer"]
    end

    P1 --> DBSync
    P2 -->|"403/CSRF/IP 拒绝"| DBSync
    P2 -->|"常规写操作/导出下载"| Redactor
    P3 -->|"HTTP 5xx 同步兜底"| DBSync
    P3 -->|"Logger / 后台 / 事件异常"| Redactor
    P4 --> Redactor
    P5 --> Redactor
    P6 --> Redactor
    P7 --> Redactor
    P8 --> Redactor

    Redactor --> Channel --> Worker --> DBAsync
    DBSync --> API & Trace
    DBAsync --> API & Trace
    API & Trace --> UI
```

### 关键可靠性机制

1. **有界非阻塞背压**（`src/server/EnterpriseAdmin.Api/Modules/Audit/Services/LogIngestionPipeline.cs`）
   - `LogIngestionChannel` 内部使用固定容量 **10,000** 的 `Channel<object>`（`BoundedChannelFullMode.Wait` + 生产者仅调用非阻塞 `TryWrite`）。
   - 队列满载时**绝不阻塞业务请求线程**，直接丢弃新入队项并递增 OpenTelemetry 指标 `logs.dropped{kind=...}`；成功落库则递增 `logs.ingested{kind=...}`（定义见 `Common/Observability/AppMetrics.cs`）。
2. **批量落库与优雅停机**
   - `LogIngestionWorker` 按 **100 条**或 **1 秒**任一先到触发一次 `SaveChangesAsync`。
   - 进程收到停止信号时会在关闭前尝试排空内存队列；若单批写入失败，仅记录结构化 Warning 日志并累加丢弃计数，不引发进程崩溃。
3. **两阶段提交防脏数据**
   - `DataDiffSaveChangesInterceptor` 同时实现 `ISaveChangesInterceptor` 与 `IDbTransactionInterceptor`：在 `SavingChanges` 阶段快照字段前后值，严格等到 `SavedChanges`（无显式事务）或 `TransactionCommitted`（有显式事务）后才投递至队列；事务回滚或保存失败自动丢弃暂存差异，杜绝“幽灵差异日志”。
4. **防无限递归保护**
   - `DataDiffSaveChangesInterceptor` 显式排除全部 8 张日志表以及高频系统表（`UserSession`、`Notification`、`JobExecution`、`BackgroundJob`）。
   - `RequestLoggingMiddleware` 自动忽略普通 GET 访问日志查询端点（`/api/v1/logs/*`、`/api/v1/audit-events`、`/api/v1/login-logs`），避免运维人员翻阅日志时不断产生请求日志死循环（若发生 4xx/5xx 或慢请求仍会被记录）。

---

## 3. 八类日志详细说明

### 3.1 登录日志（`login_logs`）

- **职责**：记录账号认证与会话生命周期，包括登录成功、登录失败、触发账号锁定、主动退出、管理员强制下线。
- **核心字段**：`UserName`、`DisplayName`、`EventType`（`LoginSuccess` / `LoginFailure` / `AccountLocked` / `Logout` / `SessionRevoked`）、`FailureCode`、`ClientIp`、`Browser`、`OperatingSystem`、`TraceId`、`CreatedAtUtc`。
- **页面特性**：顶部展示近 24 小时成功/失败/锁定/异常来源 IP 统计卡片及高频失败告警条，支持点击 `TraceId` 打开全链路时间线或跳转操作日志检索。

### 3.2 操作日志 / 审计日志（`audit_events`）

- **职责**：由全局 `AutoAuditActionFilter` 自动记录全部 API 写操作与导出下载，配合安全中间件（`GlobalExceptionHandler`、`CsrfValidationMiddleware`、`IpAllowlistMiddleware`）同步记录权限/CSRF/IP 拒绝事件，无需业务代码手动埋点。
- **核心字段**：`ActorId`、`ActorName`、`Action`（自动推断为 `{controller}.{action}`，如 `users.update`、`roles.updategrants`）、`ResourceType`、`ResourceId`、`Outcome`（`Success` / `Failure` / `Denied`）、`ClientIp`、`MetadataJson`、`TraceId`、`CreatedAtUtc`。
- **页面特性**：支持异步脱敏 CSV 导出（受 `btn.audit.export` 权限控制）、跨模块业务追踪抽屉（`AuditDetailDrawer`，关联岗位导入批次、公告调度与后台任务尝试，详见 [docs/audit-detail-integration.md](audit-detail-integration.md)），以及点击 `TraceId` 打开全链路时间线。

### 3.3 异常日志（`exception_logs`）

- **职责**：集中捕获应用内未处理异常与关键后台故障，保留脱敏后的堆栈和上下文便于线上定位。
- **采集来源**（`ExceptionLogSources`）：
  - `Http`：`GlobalExceptionHandler`（默认记录 5xx 服务端异常；开启 `ExceptionLogRecord4xx` 后额外记录 4xx 异常）。
  - `Hangfire`：`JobExecutionHelper` 与 `RecurringTaskExecutor` 执行失败时记录。
  - `Cap`：`CapEventLogSubscribeFilter` 集成事件消费抛出异常时记录。
  - `System`：系统级后台异常预留来源。
- **核心字段**：`Source`、`Severity`（`Error` / `Warning` / `Critical`）、`HttpMethod`、`RequestPath`、`QueryString`（已脱敏）、`StatusCode`、`ErrorCode`、`ExceptionType`、`Message`、`StackTrace`（最长截断至 8,000 字符）、`ActorName`、`ClientIp`、`UserAgent`、`TraceId`。

### 3.4 差异日志（`diff_logs`）

- **职责**：自动捕获 EF Core 业务与配置实体的字段级 `Before` / `After` 变更，无需每个业务接口手写比对代码。
- **操作类型**（`DiffLogOperations`）：`Insert`（新增）、`Update`（修改）、`Delete`（删除）。
- **核心字段**：`EntityType`、`TableName`、`EntityId`、`Operation`、`ChangedFieldCount`、`ChangesJson`（数组元素 `{ "field", "before", "after" }`，最大 8,000 字符）、`ActorName`、`ClientIp`、`TraceId`。
- **页面特性**：详情抽屉复用 `ChangeDiff` 组件，按字段逐行对比旧值、新值与新增/修改/清空标签。

### 3.5 消息日志（`message_logs`）

- **职责**：追踪系统对外与对内的消息投递结果，排查“为什么没收到通知/弹窗/公告”。
- **投递通道**（`MessageLogChannels`）：`InApp`（站内通知）、`Announcement`（公告消息）、`SignalR`（实时推送），并预留 `Email` / `Sms` / `Webhook`。
- **投递状态**（`MessageLogStatuses`）：`Sent`（已发送）、`Failed`（发送失败）、`Withdrawn`（已撤回）。
- **核心字段**：`Channel`、`Category`、`EventKey`、`Title`、`RecipientId`、`RecipientName`、`RecipientTarget`、`Status`、`ErrorMessage`、`ReferenceType`、`ReferenceId`、`TraceId`。

### 3.6 请求日志（`request_logs`）

- **职责**：记录 `/api/*` 入站 HTTP 请求的性能耗时、状态码分布、流量字节与慢请求热点。
- **核心字段**：`HttpMethod`、`RequestPath`、`RouteTemplate`、`QueryString`（已脱敏）、`StatusCode`、`DurationMs`、`IsSlow`、`RequestBytes`、`ResponseBytes`、`ActorName`、`ClientIp`、`Browser`、`OperatingSystem`、`TraceId`。
- **采集模式**：默认 `mutations_and_errors`（记录所有写请求 + 4xx/5xx + 慢请求），兼顾存储成本与排障完整度；可在系统参数中实时切换为 `all` 或 `off`。

### 3.7 事件日志（`event_logs`）

- **职责**：统一记录异步解耦链路（CAP 集成事件 + Hangfire 后台任务 + 定时调度任务）的执行生命周期与耗时。
- **事件类型**（`EventLogTypes`）：`IntegrationEvent`、`BackgroundJob`、`RecurringJob`、`SystemLifecycle`。
- **事件方向**（`EventLogDirections`）：`Published`（发布）、`Consumed`（消费）、`Executed`（执行）。
- **执行状态**（`EventLogStatuses`）：`Succeeded`、`Failed`、`Retrying`。
- **核心字段**：`EventType`、`EventName`、`Direction`、`SourceModule`、`HandlerName`、`Status`、`DurationMs`、`RetryCount`、`PayloadJson`（已脱敏）、`ErrorMessage`、`CorrelationId`、`TraceId`。

### 3.8 文件日志（`file_logs`）

- **职责**：追踪所有私有文件的上传、预览、下载、软删除、恢复及任务结果下载轨迹，配合审计满足防泄漏与流量统计需求。
- **动作类型**（`FileLogActions`）：`Upload`、`Download`、`Preview`、`JobResultDownload`、`Delete`、`Restore`、`Purge`。
- **结果枚举**（`FileLogOutcomes`）：`Success`、`Failed`、`Denied`。
- **核心字段**：`FileId`、`OriginalFileName`、`StorageKey`、`ContentType`、`SizeBytes`、`Purpose`、`Action`、`Outcome`、`FailureCode`、`DurationMs`、`ActorName`、`ClientIp`、`TraceId`。

---

## 4. 全链路 `TraceId` 追踪

8 张日志表均建立了 `TraceId` 索引。通过 **`GET /api/v1/logs/trace/{traceId}`**（`TraceTimelineService.GetByTraceIdAsync`），系统可按单一 `TraceId`（并在 `event_logs` 中同时匹配 `CorrelationId`）并行聚合全部 8 类日志（每类最多返回 50 条），按 `CreatedAtUtc` 升序组装成完整执行时间线。

典型一次带异步通知的业务修改请求，在前端任意日志页面点击 `TraceId` 后，会在 `TraceTimelineDrawer` 中看到按时间串联的完整链路：

```text
[request]   POST /api/v1/users/xxx            200  (38 ms)
[operation] users.update                      Success
[diff]      Update ApplicationUser            Update (users #xxx, 2 fields)
[event]     Published users.updated           Succeeded
[event]     Consumed users.updated            Succeeded (12 ms)
[message]   [InApp] 账号信息已变更             Sent
[message]   [SignalR] notification.created    Sent
```

---

## 5. 安全脱敏与敏感字段排除规则

所有结构化日志入库前均强制经过 `LogRedactor`（`Modules/Audit/Services/LogRedactor.cs`）与 `DataDiffSaveChangesInterceptor` 过滤：

1. **敏感关键字自动遮蔽为 `***`**（大小写不敏感子串匹配）：
   `password`、`passwd`、`pwd`、`secret`、`token`、`apikey`、`api_key`、`authorization`、`cookie`、`securitystamp`、`concurrencystamp`、`privatekey`、`credential`、`sessionkey`、`csrf`。
2. **差异日志永不采集的实体属性**：
   `PasswordHash`、`SecurityStamp`、`ConcurrencyStamp`、`RowVersion`、`AvatarRowVersion` 等凭据或并发令牌字段，以及任何匹配 `LogRedactor.IsSensitiveKey` 的属性名。
3. **长度上限保护**：
   - `QueryString` ≤ 1,000 字符
   - `PayloadJson` ≤ 4,000 字符
   - `ChangesJson` / `StackTrace` ≤ 8,000 字符
   - `Message` / `ErrorMessage` ≤ 1,000–2,000 字符
4. **绝不采集请求体 / 响应体原文、Cookie 与 Authorization 请求头**，从源头杜绝凭据与 PII 泄漏。

---

## 6. 运行时热配置与数据保留清理

管理员可在 **系统管理 → 系统参数** 中热调整日志采集策略与保留周期（所有变更均走原子校验、版本历史与审计留痕）：

### 6.1 日志采集策略（分组：`logging`）

| 参数键 (`Key`) | 默认值 | 允许范围 | 生效时机 | 说明 |
| --- | --- | --- | --- | --- |
| `RequestLogMode` | `mutations_and_errors` | `off` / `mutations_and_errors` / `all` | 立即生效 | HTTP 请求日志采集模式 |
| `SlowRequestThresholdMs` | `1000` | `100` – `30000`（毫秒） | 立即生效 | 超过阈值标记为慢请求并强制记录 |
| `DiffLogEnabled` | `true` | `true` / `false` | 立即生效 | 是否自动采集实体字段级差异日志 |
| `ExceptionLogRecord4xx` | `false` | `true` / `false` | 立即生效 | 异常日志是否包含 4xx 业务/并发异常 |

### 6.2 数据保留周期（分组：`retention`）

全部 8 张日志表均已接入 `DataRetentionService`（`Modules/System/Services/DataRetentionService.cs`），支持在系统参数页点击 **“预估待清理数据量 (Dry-Run)”** 预览即将清理的行数与最早时间；显式开启 `RetentionCleanupEnabled = true` 后，由定时清理任务分批删除过期记录并写入 `system.retention_cleanup` 审计日志：

| 参数键 (`Key`) | 对应数据表 | 默认保留天数 | 允许范围（安全下限） |
| --- | --- | :---: | :---: |
| `AuditRetentionDays` | `audit_events` | 180 天 | 30 – 3650 天 |
| `LoginLogRetentionDays` | `login_logs` | 180 天 | 30 – 3650 天 |
| `ExceptionLogRetentionDays` | `exception_logs` | 90 天 | 7 – 3650 天 |
| `DiffLogRetentionDays` | `diff_logs` | 90 天 | 7 – 3650 天 |
| `RequestLogRetentionDays` | `request_logs` | 30 天 | 3 – 365 天 |
| `MessageLogRetentionDays` | `message_logs` | 90 天 | 7 – 3650 天 |
| `EventLogRetentionDays` | `event_logs` | 90 天 | 7 – 3650 天 |
| `FileLogRetentionDays` | `file_logs` | 90 天 | 7 – 3650 天 |

---

## 7. 只读 API 清单

全部端点均需要已认证且具备 **`audit.read`** 权限，分页接口统一限制单次时间跨度不超过 90 天，返回标准 `PagedResult<T>`：

| 分类 | 端点 | 说明 |
| --- | --- | --- |
| 登录日志 | `GET /api/v1/login-logs` | 分页筛选（`userName` / `userId` / `eventType` / `clientIp` / 时间范围） |
| 登录日志 | `GET /api/v1/login-logs/summary` | 近 24 小时登录成功/失败/锁定与高频失败 IP 摘要 |
| 操作日志 | `GET /api/v1/audit-events` | 分页筛选（`action` / `actorName` / `resourceType` / `resourceId` / `outcome` / `clientIp` / `traceId` / 时间范围） |
| 操作日志 | `GET /api/v1/audit-events/{id}/detail` | 操作详情与跨模块关联追踪 |
| 操作日志 | `POST /api/v1/audit-events/exports` | 异步导出脱敏 CSV（需 `btn.audit.export`） |
| 异常日志 | `GET /api/v1/logs/exceptions` | 分页筛选（`source` / `severity` / `exceptionType` / `requestPath` / `statusCode` / `traceId` / 时间范围） |
| 异常日志 | `GET /api/v1/logs/exceptions/summary` | 近 24 小时异常总数、5xx 数、后台故障数、异常类型与高频路径 Top 统计 |
| 异常日志 | `GET /api/v1/logs/exceptions/{id}` | 单条异常详情（含脱敏截断堆栈） |
| 差异日志 | `GET /api/v1/logs/diffs` | 分页筛选（`entityType` / `tableName` / `entityId` / `operation` / `actorName` / `traceId` / 时间范围） |
| 差异日志 | `GET /api/v1/logs/diffs/{id}` | 单条差异详情（含完整 `ChangesJson`） |
| 请求日志 | `GET /api/v1/logs/requests` | 分页筛选（`httpMethod` / `requestPath` / `statusCode` / `statusClass` / `isSlow` / `actorName` / `clientIp` / `traceId` / 时间范围） |
| 请求日志 | `GET /api/v1/logs/requests/summary` | 近 24 小时请求数、慢请求数、4xx/5xx 数、平均耗时与最慢路由 Top 统计 |
| 消息日志 | `GET /api/v1/logs/messages` | 分页筛选（`channel` / `category` / `status` / `recipientName` / `traceId` / 时间范围） |
| 消息日志 | `GET /api/v1/logs/messages/summary` | 近 24 小时发送/失败/撤回统计与按通道分布 |
| 事件日志 | `GET /api/v1/logs/events` | 分页筛选（`eventType` / `eventName` / `direction` / `status` / `sourceModule` / `traceId` / 时间范围） |
| 事件日志 | `GET /api/v1/logs/events/summary` | 近 24 小时事件总数、成功/失败数、集成事件数与后台/定时任务数 |
| 文件日志 | `GET /api/v1/logs/files` | 分页筛选（`action` / `outcome` / `fileName` / `purpose` / `actorName` / `traceId` / 时间范围） |
| 文件日志 | `GET /api/v1/logs/files/summary` | 近 24 小时上传/下载/预览/失败统计与累计传输字节数 |
| 全链路追踪 | `GET /api/v1/logs/trace/{traceId}` | 聚合 8 类日志返回按时间排序的完整执行时间线 |

---

## 8. 运维部署与排障指南

### 8.1 升级既有环境

在升级包含日志中心的新版本时，需按顺序执行数据库迁移与幂等菜单初始化：

```powershell
# 1. 应用 EF Core 迁移（建 6 张新日志表及索引）
dotnet run --project src/server/EnterpriseAdmin.Api -- --migrate

# 2. 幂等初始化日志中心菜单（创建 dir.logs 与 6 个新子菜单，并将既有审计/登录日志平滑归组）
dotnet run --project src/server/EnterpriseAdmin.Api -- --init-menus
```

### 8.2 可观测性指标与常见问题排查

- **监控异步队列健康度**：通过 OpenTelemetry 观察 `logs.ingested` 与 `logs.dropped` 计数器。若 `logs.dropped` 持续增长，说明日志产生速率超过了单实例批量写入吞吐，建议：
  1. 将 `RequestLogMode` 从 `all` 降回 `mutations_and_errors`；
  2. 适当调高 `SlowRequestThresholdMs` 或在批量数据导入期间临时关闭 `DiffLogEnabled`；
  3. 检查 PostgreSQL 磁盘 I/O 与连接池状态。
- **为什么某个普通 GET 请求在请求日志里查不到？**
  - 默认 `RequestLogMode = mutations_and_errors` 仅记录写请求（POST/PUT/PATCH/DELETE）、错误请求（≥ 400）以及慢请求（≥ `SlowRequestThresholdMs`）。
  - 正常 GET 访问日志查询端点本身（`/api/v1/logs/*` 等）为防递归会被主动跳过。
- **为什么差异日志里看不到某次修改或看不到密码变更值？**
  - 事务回滚时不会写入差异日志；
  - 日志表及高频系统表（会话、通知、任务执行记录）已列入排除名单；
  - 敏感字段（如 `PasswordHash`、`SecurityStamp`）被强制排除，永不落库。
- **如何排查线上报错？**
  1. 从前端报错提示或告警中复制 `TraceId`；
  2. 在 **日志中心 → 异常日志** 按 `TraceId` 检索并查看脱敏堆栈；
  3. 点击该记录的 `TraceId` 打开 **全链路日志时间线**，一次查看该请求触发的 HTTP 入参路径、操作审计、数据库字段变更、CAP 事件及消息推送的完整前后文。

---

## 9. 核心代码文件索引

- **后端**
  - 模块注册与菜单清单：`src/server/EnterpriseAdmin.Api/Modules/Audit/AuditModule.cs`
  - 实体与 EF 配置：`src/server/EnterpriseAdmin.Api/Modules/Audit/Entities/StructuredLogEntities.cs`、`Persistence/StructuredLogConfigurations.cs`
  - 脱敏与异步采集管线：`src/server/EnterpriseAdmin.Api/Modules/Audit/Services/LogRedactor.cs`、`Services/LogIngestionPipeline.cs`
  - 自动采集兜底过滤器与异常 Logger：`src/server/EnterpriseAdmin.Api/Modules/Audit/Filters/AutoLoggingFilters.cs`、`Services/ExceptionLogLoggerProvider.cs`
  - 差异日志拦截器：`src/server/EnterpriseAdmin.Api/Modules/Audit/Services/DataDiffSaveChangesInterceptor.cs`
  - 请求日志中间件：`src/server/EnterpriseAdmin.Api/Common/Middleware/RequestLoggingMiddleware.cs`
  - CAP 事件订阅过滤器：`src/server/EnterpriseAdmin.Api/Common/IntegrationEvents/CapEventLogSubscribeFilter.cs`
  - 全链路聚合与控制器：`src/server/EnterpriseAdmin.Api/Modules/Audit/Services/TraceTimelineService.cs`、`Controllers/StructuredLogsControllers.cs`
  - 运行参数与数据保留：`src/server/EnterpriseAdmin.Api/Modules/System/Domain/SystemSettingValidator.cs`、`SystemModule.cs`、`Services/DataRetentionService.cs`
- **前端**
  - 路由与 API：`src/web/src/features/audit/routes.ts`、`api/index.ts`、`api/queryKeys.ts`、`types/index.ts`
  - 8 个日志页面与时间线抽屉：`src/web/src/features/audit/pages/*.tsx`、`components/TraceTimelineDrawer.tsx`
  - 多语言与菜单默认值：`src/web/src/shared/i18n/locales/{zh-CN,en-US}/audit.ts`、`src/web/src/shared/i18n/menuDefaults.ts`
- **单元测试**
  - `tests/EnterpriseAdmin.UnitTests/StructuredLoggingCenterUnitTests.cs`
  - `tests/EnterpriseAdmin.UnitTests/Phase6OpsControlUnitTests.cs`
