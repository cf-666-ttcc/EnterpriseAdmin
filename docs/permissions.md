# 权限矩阵与数据范围规范（Permissions & Data Scopes）

本文档定义企业级后台管理框架的权限码规范、数据范围模型、每条 `/api/v1` 接口的授权要求、字段脱敏与状态流转条件，以及跨模块验收账号矩阵。所有授权判断均以**服务端实时计算**为准，前端隐藏按钮仅用于交互体验。

---

## 1. 授权核心原则

1. **默认拒绝（Default Deny）**：除显式标注为公开（如登录、健康探针、获取 CSRF 令牌）的端点外，所有接口均需通过认证（未登录返回 `401`）与权限校验（无操作权限返回 `403`）。
2. **先操作权限，后数据范围**：
   - 先校验当前用户是否拥有目标 API 所需的操作权限码（如 `expenses.approve`）；缺失时返回 `403 Forbidden`。
   - 再针对**该特定操作**计算当前用户所有角色授予的数据范围并集（Union），并在数据库查询层（EF Core `IQueryable`）前置过滤，确保分页、计数（`total`）、排序、统计、导出和附件下载严格在授权范围内执行。
3. **禁止跨操作扩大范围**：同一用户的多个角色中，**不得**用角色 A 的 `expenses.read`（全公司）去扩大角色 B 的 `expenses.approve`（本部门）。不同操作的数据范围独立计算。
4. **复合操作取交集**：例如费用导出属于复合操作，导出的数据集范围 = `Scope(expenses.read) ∩ Scope(expenses.export)`；任务执行时与文件下载时均重新复核当前授权。
5. **不可感知对象返回 404**：当用户拥有操作权限码（如 `expenses.read` 或 `expenses.approve`），但目标单据不在其该操作的数据范围内时，统一返回 `404 Not Found`（避免泄露对象存在性）；当用户根本不拥有该操作权限码时（如财务请求审批），返回 `403 Forbidden`。
6. **权限变更即时生效**：角色授权、用户角色分配、账号禁用或重置密码成功后，立即推进授权版本/清理缓存并撤销受影响会话，后续请求不得沿用旧权限。

---

## 2. 数据范围定义（Data Scopes）

| 范围枚举（Code） | 中文名称 | 语义说明 | `IncludeSubDepartments`（含下级部门） |
| :--- | :--- | :--- | :--- |
| `Self` | 本人 | 仅限创建人/申请人（`ApplicantId == CurrentUserId`）为本人的记录 | 不适用（恒为 `false`） |
| `Department` | 本部门 | 仅限记录所属部门快照（`DepartmentIdSnapshot`）等于当前用户主部门的记录 | 显式布尔配置，默认 `false`，**不默认扩大**至子部门 |
| `SpecificDepartments` | 指定部门 | 仅限记录所属部门在授权配置的 `DepartmentIds` 列表内的记录 | 显式布尔配置，默认 `false`，开启后按部门树展开子部门 |
| `Company` | 全公司 | 当前企业（单租户）内全部记录 | 不适用（已覆盖全公司） |

> **部门变更与快照规则**：员工调换部门不回写历史费用单据。费用单据在**提交（Submit）**时固化 `DepartmentIdSnapshot`；审批主管的可见/可审批范围仍按主管**当前**被授予的数据范围实时校验。

---

## 3. 权限码目录（Permission Catalog）

各模块在 `ModuleManifest.Permissions` 声明权限码，由 `PermissionCatalog` 统一汇总。权限码遵循 `<resource>.<action>` 命名规范，业务页面不得动态造码。

| 权限码 | 所属模块 | 说明 | 是否支持数据范围 |
| :--- | :--- | :--- | :--- |
| `expenses.read` | Expenses（仅 Full） | 查看费用申请列表、详情、时间线与首页汇总 | 是 |
| `expenses.create` | Expenses（仅 Full） | 创建与编辑本人草稿、提交/撤回/删除本人申请、上传导入本人草稿 | 是（固定 `Self`） |
| `expenses.approve` | Expenses（仅 Full） | 审批通过或驳回他人待审批的费用申请（禁止自审） | 是 |
| `expenses.export` | Expenses（仅 Full） | 发起费用导出任务并下载导出结果（与 `expenses.read` 取交集） | 是 |
| `assets.read` | Assets（仅 Full） | 查看资产台账列表与详情 | 是 |
| `assets.manage` | Assets（仅 Full） | 新建、编辑、停用与删除资产台账 | 是 |
| `departments.read` | Organization | 查看部门树 | 是 |
| `departments.manage` | Organization | 新增、编辑、移动、停用部门 | 是 |
| `positions.read` | Organization | 查询岗位列表和详情 | 是 |
| `positions.manage` | Organization | 新增、编辑和停用岗位 | 是 |
| `users.read` | Organization | 查看用户列表、详情与调岗历史 | 是 |
| `users.manage` | Organization | 创建、编辑、批量调岗、启停用户与分配可委派角色 | 是 |
| `positions.import` | Transfers | 下载模板、预检、确认导入和查看错误报告 | 是 |
| `positions.export` | Transfers | 导出岗位 CSV 和下载结果 | 是 |
| `announcements.manage` | Announcements | 管理本人草稿及附件 | 是 |
| `announcements.publish` | Announcements | 预览受众、发布、预约发布与取消预约 | 是 |
| `announcements.withdraw` | Announcements | 撤回已发布公告（亦可取消预约） | 是 |
| `announcements.receipts` | Announcements | 查看授权范围内的回执与统计 | 是 |
| `roles.read` | Permissions | 查看角色列表、详情与权限目录 | 否 |
| `roles.manage` | Permissions | 创建/编辑角色、配置权限与数据范围（受保护系统角色受限） | 否 |
| `menus.read` | Permissions | 查看菜单与按钮树配置及权限目录 | 否 |
| `menus.manage` | Permissions | 创建、编辑、删除菜单与按钮配置 | 否 |
| `audit.read` | Audit | 只读查询审计事件列表、导出、登录日志、跨模块追踪详情与关联查找（`Auditor` 与 `SystemAdmin` 持有） | 否 |
| `files.manage` | Files | 查看文件存储容量与清理统计 | 否 |
| `jobs.recurring.manage` | Jobs | 管理 Hangfire 定时任务（模板、CRUD、启停、手动触发及 Hangfire 仪表盘） | 否 |
| `monitoring.read` | Monitoring | 查看运行概况、采样触发与告警摘要 | 否 |
| `alerts.handle` | Monitoring | 确认与处置站内告警事件 | 否 |
| `alerts.manage` | Monitoring | 管理站内告警规则与阈值 | 否 |
| `dictionaries.manage` | System | 维护数据字典类型与字典项启停、排序与引用检查 | 否 |
| `settings.manage` | System | 维护非敏感系统参数白名单、分组版本与历史恢复 | 否 |
| `modules.read` | System | 查看运行态模块列表与状态 | 否 |
| `modules.manage` | System | 预览依赖/在途任务并提交运行态模块启停 | 否 |
| `cache.read` | System | 查看缓存运行态指标、分域命中统计与非敏感公共域摘要 | 否 |
| `cache.manage` | System | 执行缓存预热、按目标精准失效与受控清空操作 | 否 |
| `sessions.read` | System | 查看数据范围内的在线会话列表与概览统计 | 是 |
| `sessions.manage` | System | 强制踢下线数据范围内的单条或整账号活跃会话 | 是 |
| `assets.read` | Assets | 查看资产列表与详情 | 是 |
| `assets.manage` | Assets | 新建、编辑与停用资产 | 是 |

---

## 4. API 权限、数据范围、脱敏与状态条件矩阵

> 所有业务路径均以 `/api/v1` 为前缀；所有基于 Cookie 的写操作（`POST`/`PUT`/`PATCH`/`DELETE`，含登录与退出）均强制校验 CSRF Token（`X-CSRF-TOKEN`）。

### 4.1 认证与会话（Auth）

| 方法与路径 | 所需权限 | 数据范围 | 字段脱敏 / 安全约束 | 状态与业务条件 |
| :--- | :--- | :--- | :--- | :--- |
| `GET /api/v1/auth/csrf` | 公开 | 无 | 仅下发反伪造 Cookie 与前端令牌，不返回凭据 | 无 |
| `POST /api/v1/auth/login` | 公开（需 CSRF） | 无 | 登录失败统一返回模糊错误，不区分账号不存在或密码错误；日志不记密码 | 启用登录节流与失败锁定；禁用账号拒绝登录 |
| `POST /api/v1/auth/logout` | 已认证（需 CSRF） | 本人会话 | 清除同源 Cookie 并撤销服务端会话票据 | 无 |
| `POST /api/v1/auth/change-password` | 已认证（需 CSRF） | 本人 | 不在响应或日志中回显新旧密码 | 改密成功后撤销旧会话并轮换安全戳 |
| `GET /api/v1/auth/me` | 已认证 | 本人 | 仅返回用户基础信息、主部门、角色名及有效权限码列表；不返回密码哈希、安全戳、MFA 密钥 | 账号被禁用或会话失效返回 `401` |

### 4.2 仪表盘（Dashboard）

| 方法与路径 | 所需权限 | 数据范围 | 字段脱敏 / 安全约束 | 状态与业务条件 |
| :--- | :--- | :--- | :--- | :--- |
| `GET /api/v1/dashboard/summary` | 已认证 | 待办数按 `expenses.approve` 范围且排除本人；申请汇总按 `expenses.read` 范围 | 不返回无权查看部门的任何计数或金额 | 无 `expenses.*` 权限时对应计数返回 `0` 且不泄露他人数据 |

### 4.3 费用申请（Expenses — 任务 05）

| 方法与路径 | 所需权限 | 数据范围 | 字段脱敏 / 安全约束 | 状态与业务条件 |
| :--- | :--- | :--- | :--- | :--- |
| `GET /api/v1/expenses` | `expenses.read` | `Scope(expenses.read)`（可筛选 `mine=true` 或待审批视图） | 金额以十进制字符串返回；不返回 ORM 内部字段；仅返回必要申请人姓名与部门名 | 分页默认 20 最大 100；排序仅限白名单 + 稳定次级排序 |
| `POST /api/v1/expenses` | `expenses.create` | 强制 `ApplicantId = CurrentUserId`（忽略请求体伪造操作者） | 金额 `> 0` 且在上限内，币种限白名单（`CNY`/`USD`/`EUR`） | 创建后状态固定为 `Draft`；返回 `201` + `Location` |
| `GET /api/v1/expenses/{id}` | `expenses.read` | `Scope(expenses.read)` | 超出范围返回 `404`；不泄露跨部门单据是否存在 | 无 |
| `PATCH /api/v1/expenses/{id}` | `expenses.create` | 仅限本人（`ApplicantId == CurrentUserId`），否则 `404` | 需携带 `rowVersion` 并发令牌 | 仅 `Draft` 状态可编辑；终态修改返回 `409` |
| `POST /api/v1/expenses/{id}/submit` | `expenses.create` | 仅限本人，否则 `404` | 需携带 `rowVersion`；同事务写入 `expense_actions` 与 `audit_events` | 仅 `Draft` → `PendingApproval`；提交时固化 `DepartmentIdSnapshot` |
| `POST /api/v1/expenses/{id}/withdraw` | `expenses.create` | 仅限本人，否则 `404` | 需携带 `rowVersion`；同事务写入动作与审计 | 仅 `PendingApproval` → `Withdrawn`（终态） |
| `POST /api/v1/expenses/{id}/approve` | `expenses.approve` | `Scope(expenses.approve)`，超出范围返回 `404` | **禁止自审**（即使申请人兼任主管，自审返回 `403` `EXPENSE_SELF_APPROVAL_FORBIDDEN`）；需 `rowVersion` | 仅 `PendingApproval` → `Approved`（终态）；并发冲突返回 `409` `EXPENSE_VERSION_CONFLICT` |
| `POST /api/v1/expenses/{id}/reject` | `expenses.approve` | `Scope(expenses.approve)`，超出范围返回 `404` | **禁止自审**；驳回原因必填（`400` 校验）；需 `rowVersion` | 仅 `PendingApproval` → `Rejected`（终态）；并发冲突返回 `409` |
| `GET /api/v1/expenses/{id}/timeline` | `expenses.read` | `Scope(expenses.read)`，超出范围返回 `404` | 仅展示业务动作时间线（操作者姓名、动作、原因、时间），不等同于系统审计表 | 无 |
| `POST /api/v1/expenses/exports` | `expenses.read` + `expenses.export` | `Scope(expenses.read) ∩ Scope(expenses.export)` | CSV 防止公式注入（`=`, `+`, `-`, `@`, `\t`, `\r` 前置单引号转义）；限制导出行数上限 | 返回 `202` + `jobId` 与状态地址；任务执行与结果下载时双重复核当前权限 |
| `POST /api/v1/expenses/imports` | `expenses.create` | 强制 `Self`（仅创建本人 `Draft`） | 禁止导入非 `Draft` 状态；批次与行级去重键防止重启/重试重复写入 | 支持预览校验后入队，返回 `202` + `jobId` |

### 4.4 组织、人员与权限（Organization & Permissions — 任务 02/03）

| 方法与路径 | 所需权限 | 数据范围 | 字段脱敏 / 安全约束 | 状态与业务条件 |
| :--- | :--- | :--- | :--- | :--- |
| `GET /api/v1/departments/tree` | `departments.read` | 全企业组织树（仅返回最小必要字段） | 仅返回 `id`/`parentId`/`name`/`code`/`isActive`/`sortOrder` | 无 |
| `POST /api/v1/departments` | `departments.manage` | 全局 | 部门编码唯一；禁止指定不存在的父部门 | 成功后写入 `audit_events`；返回 `201` + `Location` |
| `PATCH /api/v1/departments/{id}` | `departments.manage` | 全局 | 禁止自父节点与循环引用；存在活跃下属部门或活跃用户时拒绝停用（`409`） | 成功后写入 `audit_events` |
| `GET /api/v1/users` | `users.read` | `Scope(users.read)` | 不返回密码哈希、安全戳、令牌摘要、敏感证件号 | 支持分页、用户名/工号搜索、部门过滤 |
| `GET /api/v1/users/{id}` | `users.read` | `Scope(users.read)` | 超出范围返回 `404`；不返回敏感认证字段 | 无 |
| `POST /api/v1/users` | `users.manage` | `Scope(users.manage)` | 账号唯一；不回传明文密码；不写入日志 | 成功后写入 `audit_events`；返回 `201` + `Location` |
| `PATCH /api/v1/users/{id}` | `users.manage` | `Scope(users.manage)` | 调整部门不回写历史费用单据 | 成功后写入 `audit_events` |
| `POST /api/v1/users/{id}/disable` | `users.manage` | `Scope(users.manage)` | 禁用不物理删除历史记录；立即轮换安全戳并撤销旧会话 | **保护最后一名有效 `SystemAdmin` 不被禁用**（否则 `409`）；写入 `audit_events` |
| `POST /api/v1/users/{id}/enable` | `users.manage` | `Scope(users.manage)` | 恢复账号登录资格 | 写入 `audit_events` |
| `PUT /api/v1/users/{id}/roles` | `users.manage` | `Scope(users.manage)` | 校验可委派角色清单，禁止越权授予超出委派范围的角色 | **禁止剥离最后一名有效 `SystemAdmin` 的系统管理员角色**（`409`）；失效权限缓存并写入 `audit_events` |
| `GET /api/v1/permissions/catalog` | `roles.read` | 全局只读 | 仅返回代码受控注册的权限码、描述与是否支持数据范围 | 无 |
| `GET /api/v1/roles` / `GET /api/v1/roles/{id}` | `roles.read` | 全局只读 | 返回角色元数据、系统保护标记及权限范围配置 | 无 |
| `POST /api/v1/roles` | `roles.manage` | 全局 | 角色名唯一 | 写入 `audit_events`；返回 `201` + `Location` |
| `PATCH /api/v1/roles/{id}` | `roles.manage` | 全局 | 受保护系统角色禁止普通管理员修改关键属性 | 写入 `audit_events` |
| `PUT /api/v1/roles/{id}/grants` | `roles.manage` | 全局 | 仅接受 `PermissionCatalog` 内合法权限码与合法范围；受保护系统角色防越权改写 | 使用并发版本号保护（冲突返回 `409`）；成功后失效权限缓存并写入 `audit_events` |

### 4.5 审计、文件任务与系统配置（Audit / FilesAndJobs / SystemConfig — 任务 06/07/08）

| 方法与路径 | 所需权限 | 数据范围 | 字段脱敏 / 安全约束 | 状态与业务条件 |
| :--- | :--- | :--- | :--- | :--- |
| `GET /api/v1/audit-events` | `audit.read` | 只读（`Auditor` 与 `SystemAdmin` 可查） | 字段允许清单过滤，绝不含密码、Cookie、令牌、MFA 密钥；严禁修改或删除 | 支持 `action`/`traceId`/时间范围过滤，**最大时间跨度 90 天**；强制分页 |
| `GET /api/v1/audit-events/{id}` / `/detail` / `/lookup` | `audit.read` | 只读 | 同上；`/detail` 按关联资源聚合业务与任务执行上下文 | 不存在返回 `404` |
| `GET /api/v1/files/stats` | `files.manage` | 全局只读 | 仅返回存储容量、分类统计与清理摘要，不返回他人文件内容 | 无 |
| `POST /api/v1/files` | 已认证（绑定业务上传场景） | `OwnerId = CurrentUserId` | 私有目录存储，禁止使用原始文件名作物理路径；校验扩展名、大小上限与文件头/内容 | 返回 `201` + `Location`（不暴露公开直链） |
| `GET /api/v1/files/{id}/download` | 绑定文件拥有者或关联业务权限 | 拥有者本人或关联资源授权范围 | 响应保持原始 `Content-Type`（不套 JSON 信封），设置安全下载头 | 下载时实时复核授权；无权或超范围返回 `403`/`404` |
| `GET /api/v1/jobs` / `GET /api/v1/jobs/{id}` | 已认证 | 仅限任务发起人本人（`OwnerId == CurrentUserId`） | 低权限用户不可读取他人任务元数据与错误信息 | 他人任务返回 `404` |
| `POST /api/v1/jobs/{id}/retry` | 已认证 | 仅限任务发起人本人（`Self`） | 重试遵循去重键与幂等语义，避免重复导入 | 仅 `Failed` 允许手动重试，由 `IJobRetryDispatcher` 复核当前权限后重新投递 Hangfire |
| `GET /api/v1/jobs/{id}/result` | 已认证 + 对应导出权限（如 `expenses.read` + `expenses.export`） | 仅限任务发起人本人，且实时复核导出授权 | 若导出权限已被收回或范围缩小且无法确认旧文件仍在范围内，**拒绝下载（403）**并提示重新生成 | 结果必须存在、有效且未过期，缺失访问策略时拒绝下载 |
| `GET /api/v1/dictionaries` / `GET /api/v1/dictionaries/{code}` | 已认证 | 全局只读 | 停用字典项不可用于新表单选择，但历史单据仍可正常反显名称 | 无 |
| `POST /api/v1/dictionaries` / `POST/PATCH .../items` / `GET .../references` | `dictionaries.manage` | 全局 | 字典编码唯一；支持排序、启停与引用检查，停用不物理删除 | 写审计 |
| `GET /api/v1/settings` / `PATCH /api/v1/settings` | GET 需登录，PATCH 需 `settings.manage` | 全局 | 仅开放非敏感白名单参数（如 `SiteName`、`ExportRetentionDays`），严禁保存凭据 | 严格校验参数类型与取值范围，修改写入 `audit_events` |
| `GET /api/v1/notifications` / `GET /api/v1/notifications/unread-count` | 已认证 | 仅限收件人本人（`RecipientId == CurrentUserId`） | 通知标题避免泄露金额等敏感明细；链接跳转后由目标 API 继续鉴权 | 费用提交/审批在同事务中写入通知 |
| `POST /api/v1/notifications/{id}/read` | 已认证 | 仅限收件人本人（`Self`） | 非收件人返回 `404` | 幂等标记已读，返回 `204` |

---

### 4.6 资产台账

资产菜单和按钮默认不参加生产菜单初始化。列表和详情使用 `assets.read`，修改操作按 `assets.manage` 单独计算本人或部门范围。按钮控制页面可见性，服务端始终独立校验操作权限与数据范围。

| 接口 | 权限 | 前端按钮 |
| --- | --- | --- |
| `GET /api/v1/assets`、`GET /api/v1/assets/{id}` | `assets.read` | 无 |
| `POST /api/v1/assets` | `assets.manage` | `btn.assets.create` |
| `PUT /api/v1/assets/{id}` | `assets.manage` | `btn.assets.edit` |
| `POST /api/v1/assets/{id}/deactivate` | `assets.manage` | `btn.assets.deactivate`，仅在用资产显示 |
| `DELETE /api/v1/assets/{id}` | `assets.manage` | `btn.assets.delete` |

### 4.7 岗位批处理与站内公告

下表路径省略 `/api/v1`。`RequirePermission` 同时声明多个码时按任一匹配。需要权限交集的操作由业务服务逐项校验并计算范围交集。超级管理员（`SystemAdmin`）在引导、开发种子、菜单初始化与运行时兜底策略下默认拥有全部已注册权限（`Company` 范围）及已启用模块的默认菜单/按钮；其余普通角色仍按显式授权矩阵校验。菜单可见性不参与一般角色授权计算。

| 编号和操作 | 权限及数据范围 | 服务端约束 |
| --- | --- | --- |
| F02　`POST /users/batches/preview`、`POST /users/batches/{id}/confirm` | `users.manage`，本人批次且每位目标用户均在范围内 | 1 至 100 人。确认时重查版本、目标部门、岗位及最后管理员规则，冲突整批回滚，调岗保留角色 |
| F06-A/B　岗位模板、预览、批次、确认和错误报告 | `positions.import` 与 `positions.manage` 的范围交集 | 文件和预览限本人。执行时重核权限、部门和编码，只新增且不授予角色 |
| F06-C　`POST /exports` | `positions.export` 与 `positions.read` 的范围交集 | 保存筛选及范围快照，执行时重算覆盖范围。已选岗位不完整或超限则失败 |
| F06　`GET /jobs/{id}/result`、任务重试 | 任务所有者及对应的导入或导出权限交集 | 下载和手动重试各自重查当前范围对快照的覆盖。通用文件接口不提供任务结果或报告 |
| F04-A　`GET /announcements` | 四个公告操作各自可见范围的并集 | 仅返回摘要。有管理权限且为作者的可编辑草稿才显示编辑入口 |
| F04-A　创建、编辑、`GET /announcements/{id}` | `announcements.manage`，操作范围内的本人公告 | 仅草稿可改，更新检查版本。附件必须是作者上传的有效文件 |
| F04-A　`POST /announcements/{id}/preview` 和 `publish` | `announcements.publish`，公告和收件人均在范围内 | 部门、角色、指定用户按并集去重，仅含启用用户。空选、空结果和越界拒绝。全员须显式选择且具有公司范围。发布时重算并校验版本及摘要，冻结收件人 |
| F04-B　`POST /announcements/{id}/withdraw` | `announcements.withdraw`，授权范围内的已发布版本 | 撤回终止后续投递，保留历史回执与审计 |
| F04-B　`GET /announcements/{id}/receipts` | `announcements.receipts`，先限制公告，再按发布时的收件人和部门快照应用当前范围 | 汇总与明细同范围，跨页总数一致。只读回执权限不授予编辑详情 |
| F03-C、F04-B　`/me/announcements/{id}`、确认及附件 | 已登录且为该版本已送达的收件人 | 已读与确认分别记录。确认限需确认的有效版本并保留首次时间。读取附件同时验证精确引用及可见性，撤回后详情和原链接均为 `404` |

### 4.8 S3 / S4 平台管理、定时任务、缓存与监控

| 能力 | 接口 / 端点 | 所需权限 |
| :--- | :--- | :--- |
| 菜单与按钮配置 | `GET /api/v1/menus/tree`；`POST`/`PATCH`/`DELETE /api/v1/menus` | 查看需 `menus.read` 或 `roles.read`；增改删需 `menus.manage` |
| 公告预约与取消 | `POST /api/v1/announcements/{id}/schedule`、`/cancel-schedule` | 预约需 `announcements.publish`；取消接受 `announcements.publish` 或 `announcements.withdraw` |
| Hangfire 定时任务管理 | `/api/v1/recurring-tasks/*`（模板、列表、CRUD、`toggle`、`trigger`）及 `/hangfire` | `jobs.recurring.manage`（写操作均校验 CSRF 并写入审计） |
| 文件容量与清理统计 | `GET /api/v1/files/stats` | `files.manage` |
| 设置分组、历史与恢复 | `GET /api/v1/settings/groups`、`PATCH .../groups/{group}`、`GET .../history`、`POST .../revisions/{id}/restore` | `settings.manage`；`GET /api/v1/settings/public` 与 `GET /api/v1/settings/brand-logo` 公开 |
| 模块运行态与启停 | `GET /api/v1/modules`、`POST .../preview`、`PUT .../state` | 查看需 `modules.read`；预览与提交需 `modules.manage`（重新启用不自动扩权） |
| 缓存总览与诊断预览 | `GET /api/v1/cache/overview`、`GET /api/v1/cache/regions/{regionKey}/preview` | `cache.read`（敏感认证域禁止预览，返回 `400 CACHE_PREVIEW_NOT_SUPPORTED`） |
| 缓存失效与预热 | `POST /api/v1/cache/regions/{regionKey}/evict`、`/evict-target`、`/warmup`、`/evict-all`、`/warmup-all` | `cache.manage`（全部操作写入 `audit_events`，受 Cookie + CSRF + 限流保护） |
| 运行概况与采样 | `GET /api/v1/operations/overview`、`POST /api/v1/operations/monitoring/sample` | 概况需 `monitoring.read`；手动采样接受 `monitoring.read` 或 `alerts.manage` |
| 站内告警与规则管理 | `GET /api/v1/alerts`、`GET /api/v1/alerts/{id}`、`POST /api/v1/alerts/{id}/acknowledge`、`GET/PATCH /api/v1/alert-rules` | 列表/详情/规则读取接受 `monitoring.read`/`alerts.handle`/`alerts.manage`；确认处置需 `alerts.handle`；规则修改需 `alerts.manage` |
| 实时推送连接 | SignalR `/hubs/realtime` | 已认证同源会话，按登录用户 ID 投递本人通知与公告事件 |

### 4.9 核心安全、角色运维、系统控制与首装向导（admin-core-ops）

| 能力与端点 | 所需权限与数据范围 | 服务端关键护栏 |
| --- | --- | --- |
| 管理员重置密码 `POST /api/v1/users/{id}/reset-password` | `users.manage`（`Scope(users.manage)`） | 禁止重置本人密码（`400 SELF_PASSWORD_RESET_NOT_ALLOWED`）；非 `SystemAdmin` 不可重置超管；重置后轮转 `SecurityStamp`、撤销该用户全部活跃会话并推送 SignalR `sessions:revoked` |
| 手动解锁账号 `POST /api/v1/users/{id}/unlock` | `users.manage`（`Scope(users.manage)`） | 幂等清零 `LockoutEnd` 与 `AccessFailedCount`，写入 `users.unlock` 审计 |
| 首次登录强制改密拦截 | 已认证（`MustChangePassword == true`） | `MustChangePasswordMiddleware` 拦截除豁免列表外全部 `/api/*` 返回 `403 PASSWORD_CHANGE_REQUIRED`；改密禁复用旧密码（`400 PASSWORD_SAME_AS_CURRENT`） |
| 在线会话管理 `GET /api/v1/sessions`、`POST /api/v1/sessions/{id}/revoke`、`POST /api/v1/users/{userId}/sessions/revoke-all` | `sessions.read` / `sessions.manage`（按用户所属部门数据范围过滤） | 禁止踢自己当前会话（`400 CANNOT_REVOKE_CURRENT_SESSION`）；非超管禁踢 `SystemAdmin`；个人自助端点 `/api/v1/me/sessions*` 仅限本人 |
| 审计导出与登录日志 `POST /api/v1/audit-events/exports`、`GET /api/v1/login-logs*`、`GET /api/v1/me/login-logs` | `audit.read`（`/me/login-logs` 限已认证本人） | 查询与导出强制 ≤ 90 天时间跨度；CSV 防公式注入；执行与下载结果双重复核 `audit.read` |
| 角色运维 `DELETE /api/v1/roles/{id}`、`POST /api/v1/roles/{id}/clone`、`GET/POST/DELETE /api/v1/roles/{id}/members*` | 删除/克隆需 `roles.manage`；成员查看需 `roles.read` + `users.read`；成员增删需 `roles.manage` + `users.manage` | 禁删系统角色与有成员角色（`409 ROLE_IN_USE`）；克隆防非超管提权（`403 ROLE_CLONE_ESCALATION_FORBIDDEN`）；移除成员保护最后一名活跃 `SystemAdmin`（`409 LAST_SYSADMIN_PROTECTED`） |
| 有效权限诊断 `GET /api/v1/permissions/effective?userId=...` | `roles.read` + `users.read`（查本人无需额外范围，查他人按 `Scope(users.read)`） | 复用 `AuthorizationScopeService` 与 `MenuAuthorizationService` 真实逻辑，高亮停用模块拦截态 |
| 系统运维控制（维护模式/动态安全策略/数据保留）`GET /api/v1/settings/client-ip`、`POST /api/v1/system/retention/preview` | `settings.manage` | 维护模式永久放行 `SystemAdmin` 与维护白名单 IP；保存 `AdminIpAllowlist` 强制防自锁（`400 SECURITY_POLICY_SELF_LOCKOUT`）；审计/登录日志保留下限 30 天，绝不删除未读通知或活跃会话 |
| 首装初始化向导 `GET /api/v1/setup/status`、`GET /api/v1/setup/preflight`、`POST /api/v1/setup/complete` | `[AllowAnonymous]`（`complete` 强制 CSRF；非 Dev 须配置 ≥24 位 `SETUP_WIZARD_TOKEN` 并恒定时间校验 `X-Setup-Token`；限流 `5/min`） | 首个 `SystemAdmin` 存在后进程级不可逆锁定，所有预检与提交永久返回 `409 SETUP_ALREADY_COMPLETED` |

## 5. 跨模块验收账号矩阵（Acceptance Accounts）

测试环境通过显式开发种子命令（`dotnet run --project src/server/EnterpriseAdmin.Api -- --seed`）幂等生成以下 7 个标准验收账号、业务部门（`Dept A`、`Dept B`、总部/财务部）及示例待审批申请（Full 版含 `A1`、`B1`）。**严禁将生产账号或密码写入源码，生产环境禁止运行开发种子命令。**

| 验收账号（Username） | 角色（Role） | 主部门 | 费用查看（`expenses.read`） | 费用创建（`expenses.create`） | 费用审批（`expenses.approve`） | 费用导出（`expenses.export`） | 审计查看（`audit.read`） | 组织与平台管理 |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `sysadmin` | `SystemAdmin` | 总部 | **全部已启用模块（`Company` 范围）** | **全部** | **全部（仍禁止自审）** | **全部** | **全部** | **全部系统管理/组织/权限/监控/缓存/审计权限与菜单** |
| `emp.a` | `Employee` | Dept A | `Self`（仅本人） | `Self` | 否 | 否 | 否 | 否 |
| `emp.b` | `Employee` | Dept B | `Self`（仅本人） | `Self` | 否 | 否 | 否 | 否 |
| `mgr.a` | `DeptManager` | Dept A | `Department`（Dept A） | `Self` | `Department`（Dept A，且非本人） | 否 | 否 | `departments.read` |
| `mgr.b` | `DeptManager` | Dept B | `Department`（Dept B） | `Self` | `Department`（Dept B，且非本人） | 否 | 否 | `departments.read` |
| `finance` | `Finance` | 财务部 | `Company`（或显式授予的 `SpecificDepartments`） | 否 | 否 | `Company`（与 `read` 取交集） | 否 | `departments.read` |
| `auditor` | `Auditor` | 总部 | 否 | 否 | 否 | 否 | **是（`Company` 只读）** | 否 |

> **超级管理员与普通角色隔离说明**：`SystemAdmin` 为内置超级管理员，默认拥有全部已启用模块的菜单、按钮与 `Company` 级操作权限（仍受模块启停开关及“禁止自审”等业务约束限制）；`Auditor`（审计员）、`Employee`、`DeptManager`、`Finance` 及自定义角色仍严格按最小权限原则与各自授权矩阵隔离，互不越权。

---

## 6. 敏感字段与保留治理清单（摘要）

| 资源 | 敏感字段 | 允许访问角色 | 禁止落盘/日志要求 | 保留期限与清理责任 |
| :--- | :--- | :--- | :--- | :--- |
| `users` / Identity | `PasswordHash`, `SecurityStamp`, `MfaSecret`, 激活令牌原文 | 仅后端认证服务内部（不对任何 API 暴露） | 严禁进入响应体、审计详情、运行日志 | 账号禁用不物理删除；个人资料脱敏/保留期限**待业务与法务确认** |
| `expense_requests` | `Amount`, `Reason`, 附件发票 | 按 `expenses.read` 数据范围授权的角色 | 运行日志仅记路由/状态/耗时/`traceId`，不记请求体 | 财务凭证保留期限**待财务与法务确认**（支持合规留存例外） |
| `audit_events` | `ActorId`, `ChangesJson`（仅白名单字段） | 持有 `audit.read` 的独立审计员 | 过滤密码、令牌、Cookie、MFA 密钥 | 普通管理员不可改删；归档与清理由受限运维流程执行，期限**待合规确认** |
| `files` | 私有附件与导出 CSV | 绑定业务资源/任务的实时授权用户 | 默认私有存储不暴露公网 | 导出结果文件配置自动过期清理（如 7 天可配） |
