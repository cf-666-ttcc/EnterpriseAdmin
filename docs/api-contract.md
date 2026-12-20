# API 契约与版本策略（API Contract）

本文档定义 `/api/v1` 的统一响应规范、`application/problem+json` 错误格式与稳定错误码清单、Cookie + CSRF 安全协议、金额十进制字符串约定以及 OpenAPI 与版本演进策略。完整接口权限与数据范围矩阵见 [docs/permissions.md](permissions.md)。

---

## 1. 路由前缀与 HTTP 响应规范（任务 00.1）

1. **统一前缀**：所有业务接口统一以 `/api/v1` 为前缀；健康探针（`/health/live`、`/health/ready`）、开发期 OpenAPI/Scalar（`/openapi/v1.json`、`/scalar`）、Hangfire 仪表盘（`/hangfire`）与 SignalR Hub（`/hubs/realtime`）不归属业务版本前缀。
2. **无全局成功信封**：接口直接返回强类型 DTO，**不**在全局中间件包裹 `{ success, data }` 信封，不改写 HTTP 状态码。
3. **标准状态码语义**：

| 场景 | HTTP 状态码 | 响应体 / 关键响应头 |
| :--- | :--- | :--- |
| 单对象查询 / 业务动作返回最新状态 | `200 OK` | 强类型 DTO JSON |
| 分页列表查询 | `200 OK` | `{ "items": [...], "page": 1, "pageSize": 20, "total": 42 }` |
| 资源创建成功 | `201 Created` | 创建后的 DTO + `Location` 响应头指向新资源 URI |
| 异步后台任务入队（导出 / 导入） | `202 Accepted` | `{ "jobId": "...", "statusUrl": "/api/v1/jobs/..." }` + `Location` 响应头 |
| 无返回体成功操作（如退出、标记已读） | `204 No Content` | 空响应体 |
| 文件下载 / 流式响应 | `200 OK` | 原始文件 `Content-Type` 与安全 `Content-Disposition`，**不套 JSON 信封** |
| 健康探针 | `200 OK` / `503 Service Unavailable` | 轻量健康状态文本/结构，不受业务 JSON 契约和 CSRF 拦截 |

4. **分页与排序约定**：
   - 查询参数固定为 `page`（默认 `1`，最小 `1`）与 `pageSize`（默认 `20`，最大 `100`，超限按上限钳制或 `400` 拒绝）。
   - 排序参数仅接受**服务端白名单**（如 `createdAt`、`amount`、`status`），禁止前端传入任意列名；所有分页查询必须附加**稳定次级排序**（如 `Id`）防止翻页漂移。
   - 分页、计数（`total`）与排序必须在**服务端数据范围过滤之后**执行。

5. **更新版本**。部门和字典项的 `PATCH` 请求必须携带读取时的 `rowVersion`。更新系统参数时，每个已有键都要提供对应的 `rowVersions[key]`。缺少必填版本返回 `400`，版本不匹配返回 `409`，整批更改均不保存。尚未写入数据库的默认参数首次保存时可以省略版本或传 `null`。若其他用户已经创建该键，旧的 `null` 版本将返回 `409`。

6. **费用批次重提**。同一用户以相同的非空 `batchKey` 重提有效批次时，系统返回已有的排队中、运行中或成功任务。成功任务清理后，原 `jobId` 和 `statusUrl` 仍有效。失败批次可以重新提交，已有替代任务时禁止重试原失败任务。

---

### 1.1 岗位 CSV 与公告（S2）

下表路径省略 `/api/v1`。异步任务的 `Location` 与响应体 `statusUrl` 一致，均指向 `/api/v1/jobs/{jobId}`。客户端须等任务成功后再下载结果。

| POST 路径 | 成功状态 | 响应与 Location |
| --- | --- | --- |
| `/imports/{id}/confirm` | 202 | 导入任务，重复确认返回同一任务 |
| `/imports/{id}/errors` | 202 | 错误报告任务 |
| `/exports` | 202 | 岗位 CSV 导出任务 |
| `/announcements` | 201 | 返回草稿，Location 指向 `GET /announcements/{id}` |
| `/announcements/{id}/publish` | 202 | 已冻结受众，返回站内投递任务 |

- **F06-A/B**　`GET /transfers/positions/template` 返回 `positions-v1.csv`。上传用途为 `positions-csv`，`POST /imports/preview` 接收 `fileId` 和 `version`，返回预览号、摘要、过期时间、有效和错误行数及逐行错误。`GET /imports/{id}` 查询本人批次。确认传回同一文件 ID、版本和 `digest`，绑定内容冲突、预览失效或校验变化返回 `409`。仅整批新增岗位，保留编码前导零。
- **F06-C**　`mode=page` 和 `mode=selected` 必须带非空 `ids`，`mode=all` 省略 `ids`。三种模式均冻结已应用的条件和范围。超限提示缩小范围，零行导出保留表头。导入结果、错误报告、导出结果均走 `GET /jobs/{jobId}/result`。只提供 CSV。
- **F04-A/B**　`GET /announcements` 仅返回摘要和 `canEdit`，正文、受众及文件按管理权限从详情读取。`POST /announcements/{id}/preview` 返回当前版本的标题、正文、人数、样本和摘要，发布携带 `version` 与 `digest`。列表及 `GET /announcements/{id}/receipts` 使用 `page/pageSize/items/total`，回执明细由候选版的 `rows` 改为 `items`。`delivered/read/acknowledged` 为全授权范围统计，翻页不变。
- **F03-C**　`GET /files/purposes` 返回当前注册的文件用途。文件列表中的 `canDownload` 和 `canPreview` 分别控制通用下载与预览。公告附件由 `GET /me/announcements/{id}/files/{fileId}` 校验当前可见性，撤回后原地址返回 `404`。

### 1.2 平台配置、定时任务与模块生命周期（S3）

以下路径省略 `/api/v1`。完整请求体和响应字段以 [Framework OpenAPI](../src/web/openapi.framework.json) 和 [Full OpenAPI](../src/web/openapi.json) 为准。

| 操作 | 接口 | 调用方处理 |
| :--- | :--- | :--- |
| 预约和取消公告 | `POST /announcements/{id}/schedule`、`POST /announcements/{id}/cancel-schedule` | 发布时确定实际受众。若已经发布，取消返回 `409`，需重新加载状态 |
| Hangfire 定时任务 | `GET /recurring-tasks/templates`、`GET/POST /recurring-tasks`、`PUT/DELETE /recurring-tasks/{id}`、`POST /recurring-tasks/{id}/toggle`、`POST /recurring-tasks/{id}/trigger` | 统一由 Hangfire 持久化调度（取代早期自定义 `/schedules` 表）；修改/启停/触发均需 `jobs.recurring.manage` 与 CSRF 校验 |
| 系统设置与版本恢复 | `GET /settings/public`、`GET /settings/brand-logo`、`GET /settings/groups`、`PATCH /settings/groups/{group}`、`GET /settings/history`、`POST /settings/revisions/{id}/restore` | 公开接口仅返回品牌与默认值；分组写入冲突返回 `409 SETTING_VERSION_CONFLICT`，保留草稿并重读版本 |
| 模块生命周期 | `GET /modules`、`POST /modules/{key}/preview`、`PUT /modules/{key}/state` | 预览后携带 `rowVersion` 提交；`409 MODULE_VERSION_CONFLICT` 需重新预览；停用模块的受限接口返回 `403 MODULE_DISABLED` |
| 个人中心与菜单管理 | `GET /me/profile`、`PUT/DELETE /me/avatar`、`GET /me/preferences`、`PATCH /me/preferences/{group}`；`GET /menus/tree`、`POST/PATCH/DELETE /menus` | 头像变更带并发版本；动态菜单变更同步刷新缓存与前端路由守卫 |

### 1.3 审计追踪、缓存治理、运行监控与实时推送（S4）

| 能力 | 接口 / 通道 | 调用方处理 |
| :--- | :--- | :--- |
| 跨模块审计追踪 | `GET /audit-events/{id}/detail`、`GET /audit-events/lookup` | 返回审计基础事件与按资源类型聚合的脱敏业务/任务执行历史（详见 [audit-detail-integration.md](audit-detail-integration.md)） |
| 缓存治理 | `GET /cache/overview`、`GET /cache/regions/{regionKey}/preview`、`POST /cache/regions/{regionKey}/evict`（含 `/evict-target`、`/warmup`）、`POST /cache/evict-all`、`POST /cache/warmup-all` | 敏感认证域禁止预览（`400 CACHE_PREVIEW_NOT_SUPPORTED`）；所有变更操作受 CSRF 与限流保护并写入审计 |
| 运行监控与站内告警 | `GET /operations/overview`、`POST /operations/monitoring/sample`、`GET /alerts`、`GET /alerts/{id}`、`POST /alerts/{id}/acknowledge`、`GET /alert-rules`、`PATCH /alert-rules/{id}` | 低基数运行指标汇总；告警规则修改带并发版本检查，确认处置写入审计 |
| SignalR 实时推送 | `/hubs/realtime`（服务端推送事件 `realtime:event`，通道 `notifications` / `announcements`） | 复用同源 `HttpOnly` Cookie 认证；前端收到事件后失效对应 TanStack Query 缓存并更新未读角标 |
| 管理员账号、会话、审计、角色、数据保留与首装 | `POST /users/{id}/reset-password`、`POST /users/{id}/unlock`、`GET /sessions`、`POST /sessions/{id}/revoke`、`POST /audit-events/exports`、`GET /login-logs`、`DELETE /roles/{id}`、`POST /roles/{id}/clone`、`GET /permissions/effective`、`POST /system/retention/preview`、`GET /setup/status`、`GET /setup/preflight`、`POST /setup/complete` | 完整契约见双版本 OpenAPI 快照与 [权限文档](permissions.md) |
| 当前客户端 IP | `GET /settings/client-ip` | 仅具备 `settings.manage` 权限的管理员可读取；IP 白名单更新会阻止将当前客户端锁出 |

## 2. 错误响应契约（`application/problem+json`，任务 00.2）

所有 4xx / 5xx API 错误（含自动模型校验、未认证、未授权、路由未命中、并发冲突、限流与未预期异常）统一返回 `Content-Type: application/problem+json`：

```json
{
  "type": "about:blank",
  "title": "申请状态已变更",
  "status": 409,
  "code": "EXPENSE_VERSION_CONFLICT",
  "traceId": "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01"
}
```

当为参数或字段校验失败（`400 Bad Request`）时，额外包含 `errors` 字段（字段名到错误消息数组的映射）：

```json
{
  "type": "about:blank",
  "title": "请求参数校验失败",
  "status": 400,
  "code": "VALIDATION_ERROR",
  "traceId": "00-...",
  "errors": {
    "amount": ["金额必须大于 0 且最多保留两位小数"],
    "currency": ["不支持的币种"]
  }
}
```

### 2.1 HTTP 状态码映射规则
| 状态码 | 适用场景 | 附加约束 |
| :--- | :--- | :--- |
| `400` | 参数格式错误、模型校验失败、业务规则校验失败（如驳回缺原因、日期跨度超 90 天） | 附带 `errors`（字段校验时）；保留 `BadHttpRequestException` 原状态 |
| `401` | 未登录、Cookie 会话过期/已撤销、账号已被禁用 | **绝不重定向到 HTML 登录页**；前端清理会话与 Query 缓存 |
| `403` | 已登录但缺少所需操作权限码、禁止自审、CSRF 校验失败、撤权后下载结果 | 前端展示无权限提示，不触发登录循环 |
| `404` | 未知 `/api/*` 路由、资源不存在、或**资源超出当前操作的数据范围** | SPA Fallback 不匹配 `/api/*`；防止泄露跨部门单据存在性 |
| `409` | 乐观并发冲突（`RowVersion` 不匹配）、非法状态机流转、删除/停用前置约束冲突（最后管理员、活跃子部门） | 前端提示状态已变更并引导刷新 |
| `413` | 请求体或上传文件超过服务端配置上限 | 返回明确上限说明 |
| `429` | 触发登录或 API 速率限制 | 保留 `Retry-After` 响应头，前端禁止自动盲目重试 |
| `500` | 服务端未预期异常 | 服务端结构化日志保留 `traceId` 与异常详情；**客户端绝不见堆栈、SQL、内部路径或凭据** |
| `503` | 依赖服务不可用（如 `/health/ready` 数据库或存储探测失败） | 仅影响就绪探针，不影响 `/health/live` |

### 2.2 稳定业务错误码清单（前端禁止匹配中文文案）

| 稳定 `code` | HTTP 状态 | 说明 |
| :--- | :--- | :--- |
| `VALIDATION_ERROR` | 400 | 请求参数或字段校验失败（查看 `errors`） |
| `AUTH_INVALID_CREDENTIALS` | 401 | 用户名或密码错误（不区分账号不存在或密码错误） |
| `AUTH_LOCKED_OUT` | 423 / 429 | 登录失败次数超限，账号临时锁定 |
| `AUTH_UNAUTHORIZED` | 401 | 未认证或会话已失效 |
| `CSRF_INVALID` | 403 | 缺失或无效的 `X-CSRF-TOKEN` |
| `FORBIDDEN` | 403 | 缺少操作权限 |
| `PERMISSION_DENIED` | 403 | 权限校验未通过，拒绝审计按请求独立保存一次 |
| `NOT_FOUND` | 404 | 资源不存在或不在当前数据范围内 |
| `EXPENSE_INVALID_STATE` | 409 | 费用单据当前状态不允许执行目标操作（含终态不可修改） |
| `EXPENSE_VERSION_CONFLICT` | 409 | 并发修改或双主管同时审批导致的版本冲突 |
| `EXPENSE_SELF_APPROVAL_FORBIDDEN` | 403 | 禁止审批本人提交的费用申请 |
| `DEPARTMENT_CYCLE_DETECTED` | 400 / 409 | 部门移动导致自父节点或循环引用 |
| `DEPARTMENT_HAS_ACTIVE_DEPENDENTS` | 409 | 部门下仍有活跃子部门或活跃用户，拒绝停用 |
| `LAST_SYSTEM_ADMIN_PROTECTED` | 409 | 禁止禁用或剥离最后一名有效 `SystemAdmin` |
| `ROLE_DELEGATION_FORBIDDEN` | 403 | 尝试分配超出当前用户可委派清单的角色 |
| `SYSTEM_ROLE_PROTECTED` | 403 | 受保护系统角色禁止普通管理员修改 |
| `ROLE_VERSION_CONFLICT` | 409 | 角色授权并发修改冲突 |
| `DEPARTMENT_VERSION_CONFLICT` / `DICTIONARY_ITEM_VERSION_CONFLICT` / `SETTING_VERSION_CONFLICT` | 409 | 部门、字典项或系统参数版本已变更 |
| `SOURCE_FILE_UNAVAILABLE` / `SOURCE_FILE_MISSING` | 409 | 源文件无效或文件内容已清理，需重新上传预览。替换未发布 S2 候选版的 `CSV_FILE` / `CSV_MISSING` |
| `SOURCE_FILE_IN_USE` | 409 | 源文件已由其他批次认领 |
| `CONFIRM_CONFLICT` / `PREVIEW_INVALID` / `PREVIEW_CHANGED` / `CSV_VERSION` | 409 | 预览绑定冲突、失效、文件或规则变动，需重新预览 |
| `JOB_BATCH_EXISTS` | 409 | 同一批次已有活动任务或成功记录 |
| `EXPORT_PERMISSION_REVOKED` | 403 | 导出权限已被收回或范围缩小，拒绝下载历史结果文件 |
| `FILE_INVALID` / `PAYLOAD_TOO_LARGE` | 400 / 413 | 文件扩展名、内容或大小不合规 |
| `RATE_LIMIT_EXCEEDED` | 429 | 请求频率超限 |
| `PASSWORD_CHANGE_REQUIRED` | 403 | 账号标记 `MustChangePassword=true`，需先完成强制改密 |
| `PASSWORD_SAME_AS_CURRENT` / `SELF_PASSWORD_RESET_NOT_ALLOWED` | 400 | 新旧密码相同或尝试经管理员重置接口重置本人密码 |
| `CANNOT_REVOKE_CURRENT_SESSION` | 400 | 禁止通过会话管理踢下线当前会话（请走退出登录） |
| `ROLE_IN_USE` / `ROLE_CLONE_ESCALATION_FORBIDDEN` / `LAST_SYSADMIN_PROTECTED` | 409 / 403 | 角色仍绑定成员、非超管越权克隆角色或移除最后一名活跃系统管理员 |
| `SERVICE_IN_MAINTENANCE` | 503 | 系统维护模式开启（附 `Retry-After: 300`），仅放行超管与白名单 IP |
| `IP_NOT_ALLOWED` / `SECURITY_POLICY_SELF_LOCKOUT` | 403 / 400 | 客户端 IP 未命中动态白名单，或保存白名单时未包含当前客户端 IP |
| `SETUP_ALREADY_COMPLETED` / `SETUP_WIZARD_DISABLED` / `SETUP_TOKEN_INVALID` | 409 / 403 | 首装向导已永久关闭、非 Dev 未启用或 `X-Setup-Token` 无效 |
| `INTERNAL_SERVER_ERROR` | 500 | 服务端未预期错误（凭 `traceId` 排障） |

---

## 3. Cookie 会话与 CSRF 交互协议

1. **认证方式**：同源 `HttpOnly` Cookie（`SameSite=Lax`，生产强制 `Secure`）。前端请求统一携带 `credentials: 'include'`，**严禁**在 `localStorage` 或 `sessionStorage` 存储身份凭据。
2. **CSRF 保护**：
   - 前端在执行任何写操作（`POST`/`PUT`/`PATCH`/`DELETE`，**包括 `/api/v1/auth/login` 与 `/api/v1/auth/logout`**）前，先调用 `GET /api/v1/auth/csrf` 获取反伪造令牌并在请求头附带 `X-CSRF-TOKEN: <token>`。
   - 后端 `CsrfValidationMiddleware` 在业务执行前完成校验；失败返回 `403` `CSRF_INVALID`。
3. **无盲目重试**：前端 API 客户端禁止对登录接口及非幂等写请求自动重试；仅对安全的幂等只读请求按需配置重试。

---

## 4. 金额与时间序列化约定

- **金额（Money）**：
  - 数据库：`numeric(18,2)`；后端领域模型：`decimal`；
  - API JSON 请求/响应：统一使用**十进制字符串**（如 `"amount": "1250.50"`），严禁传递 JSON number 浮点值以防 IEEE 754 精度丢失；
  - 校验规则：必须 `> 0`、最多 2 位小数、不超过业务最大金额上限；币种限定白名单（`CNY`、`USD`、`EUR`）。
- **时间（DateTime）**：
  - 数据库与 API JSON 统一使用 **ISO 8601 UTC**（如 `"2026-12-12T09:35:26Z"`）；
  - 前端按配置时区（默认 `Asia/Shanghai`）集中格式化展示。

---

## 5. OpenAPI 与破坏性变更版本策略

1. **OpenAPI 契约导出与双版本校验**：
   - **构建期离线生成（CI 默认方式）**：使用 `dotnet build src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj -c Release -p:OpenApiGenerateDocumentsOnBuild=true` 生成 OpenAPI JSON，再执行 `npm --prefix src/web run api:generate -- <path>`（Full 版，更新 `openapi.json` 与 `src/api/openapi.generated.ts`）或 `npm --prefix src/web run api:generate:framework -- <path>`（Framework 版，更新 `openapi.framework.json` 与 `src/api/openapi.framework.generated.ts`）。CI 通过 `git diff --exit-code` 校验无契约漂移。
   - **本地运行期查看**：开发环境（或 `OpenApi__Enabled=true`）访问 `GET /openapi/v1.json` 获取 OpenAPI 3.x 文档，访问 `GET /scalar` 打开交互式 Scalar 文档界面；生产环境默认关闭。
   - 前端 TypeScript 契约类型（`src/web/src/api/types.ts`）必须与 OpenAPI 定义保持严格同步，禁止返回未经裁剪的 EF Core 实体。
2. **非破坏性变更（可留在 `/api/v1`）**：
   - 新增接口、新增可选请求字段、新增响应字段（前端需忽略未知字段）、新增错误码（前端有默认兜底处理）。
3. **破坏性变更（必须升级版本路径 `/api/v2`）**：
   - 删除或重命名现有字段、改变字段类型或枚举语义、收紧必填校验导致旧客户端失败、更改状态码或业务错误码语义。
   - 迁移流程：发布 `/api/v2` 与双版本共存期 → 在响应头标注 `Deprecation` 与迁移说明 → 全部客户端切换并验证后再下线 `/api/v1`。
