# 审计详情接入说明（F11 → F12 合并契约）

本文档定义 F11（业务审计与跨模块追踪）向 F12（系统监控与告警）及其他调用方暴露的只读审计详情查询与页面跳转契约。F12 合并时应严格按以下白名单参数接入，**禁止**将任意 URL 作为审计跳转目标。

## 1. 允许的关联类型与稳定 ID

服务端与前端均执行严格白名单校验（定义见 `AuditReferenceTypes` 与 `AUDIT_REFERENCE_TYPES`）：

| `refType`（区分大小写） | `refId` 格式与含义 | 典型来源 |
| --- | --- | --- |
| `auditEvent` | GUID，`audit_events.Id` | 审计列表或已有审计事件 ID |
| `traceId` | 字符串（1–128 字符），精确匹配 `audit_events.TraceId` | 错误页、告警或请求日志中的 `traceId` |
| `backgroundJob` | GUID，`jobs.Id` | 后台任务执行失败/积压告警、任务中心 |
| `transferBatch` | GUID，`transfer_batches.Id` | 岗位导入批次预览/确认/执行 |
| `announcement` | GUID，`announcements.Id` | 站内/定时公告记录 |
| `announcementScheduleRun` | GUID，`announcement_schedule_runs.Id` | 定时公告单次调度运行记录 |

> 约束：历史数据若缺少持久化关联标识，接口显式返回 `correlation.correlationStatus = "Unrecorded"`，不会依据相近时间戳进行猜测关联。

## 2. 实际查询入口与前端路由

### 2.1 后端 API（只读）

1. 按审计事件 ID 读取详情：
   - `GET /api/v1/audit-events/{id}/detail`
   - 响应：`200 OK` -> `AuditEventDetailDto`
2. 按稳定关联标识反查审计详情（供 F12 告警/运维页调用）：
   - `GET /api/v1/audit-events/lookup?refType={refType}&refId={refId}`
   - 响应：`200 OK` -> `AuditEventDetailDto`

> 原有列表 `GET /api/v1/audit-events` 与基础单条 `GET /api/v1/audit-events/{id}` 保持不变。

### 2.2 前端页面路由（同源受控深链）

仅通过已有审计页面路由 `/audit` 的受控查询参数打开详情抽屉（不新增独立公开路由，不接受任意 `redirect`/`url` 参数）：

- 按事件 ID：`/audit?eventId={auditEventId}`
- 按关联标识：`/audit?refType={refType}&refId={stableId}`

前端会对 `eventId`（GUID 格式）与 `refType`（白名单）做客户端校验，并在后端接口再次执行强校验；非法参数直接拒绝加载并提示无效关联。

## 3. 最小授权要求与数据隔离

- **接口与页面入口最小权限**：`audit.read`（操作权限，沿用现有 `AuditModule.Read` 与 `/audit` 路由守卫）。
- **关联标识仅用于定位，不授予业务数据读取权**：
  - 岗位导入批次详情（文件名、行数统计）：仅在当前用户为批次所有者、且同时具备 `positions.import` + `positions.manage` 且当前数据范围覆盖批次冻结范围时返回；否则 `positionImport.batchAccessStatus = "Restricted"` 且 `batchDetail = null`。
  - 任务结果文件与错误报告文件：仅在文件存在、有效未过期、当前用户为任务所有者、所属模块启用且通过对应 `IJobResultAccess` 校验时返回 `canDownload = true` 与受控下载路径 `/api/v1/jobs/{jobId}/result`；否则返回 `Restricted`/`Expired`/`Unavailable`/`NotGenerated`/`ModuleDisabled` 且不暴露文件名与下载入口。
  - 公告正文与附件：按公告自身权限（草稿作者 `announcements.manage`、范围内 `announcements.publish` 或有效已投递收件人）判定；无权时 `announcement.contentAccessStatus = "Restricted"` 且 `content = null`。附件仅对有效未撤回公告的已投递收件人给出 `/api/v1/me/announcements/{id}/files/{fileId}` 入口。
  - 公告投递与回执汇总：按 `announcements.receipts` 及服务端数据范围判定；无权时 `announcement.receiptsAccessStatus = "Restricted"` 且 `deliverySummary = null`。
- **错误摘要脱敏**：所有持久化与返回错误字段均经过 `SafeErrorSummary` 过滤，不返回原始异常堆栈、SQL 片段、凭据、令牌、完整请求体或私有文件内容。

## 4. 找不到或无权时的返回约定

| 场景 | HTTP 状态码 | `ProblemDetails.code` | 返回约定 |
| --- | --- | --- | --- |
| 未登录 / 会话失效 | `401` | `UNAUTHORIZED` / `ACCOUNT_INACTIVE` | 标准 `application/problem+json` |
| 缺少 `audit.read` 权限 | `403` | `PERMISSION_DENIED` | 由 `GlobalExceptionHandler` 独立写入 `security.permission_denied` 拒绝审计 |
| `refType` 不在白名单或 `refId` 格式非法 | `400` | `AUDIT_REFERENCE_INVALID` | 拒绝查询，不执行模糊检索或任意跳转 |
| 审计事件不存在或关联标识无对应审计记录 | `404` | `AUDIT_EVENT_NOT_FOUND` / `AUDIT_REFERENCE_NOT_FOUND` | 统一 404，不泄露底层业务对象是否存在 |
| 有 `audit.read` 但无下游业务/文件/公告权限 | `200` | 无（局部受限字段） | 返回审计原操作与追踪骨架；受限业务区块标记 `Restricted` 且对象细节为 `null`，下载入口为 `null` |
