# 企业级后台管理框架 — 实施计划（Implementation Plan）

本文档记录项目实施的关键假设、目录规划、任务依赖、分批（Batch A/B/C）交付计划及验收清单，作为架构对齐与进度追踪的基线文档。

## S3 阶段归档（2026-12-17）

Framework 与 Full 已通过 S3 本地验收。本次提交以 S2 `677d5cb` 为起点，作为 S4 开发基线。下列编号对应[测试验收报告](test-and-release-report.md)第 4.3 节的用例，第 5 节记录最终复验结果和发布限制。

- [x] F04、F10（V01–V03）完成预约公告、一次性与周期调度、失败提醒和人员交接。
- [x] F07、F08、F09（V04–V06）完成个性化工作台、中英文与时区支持、品牌设置、字典生命周期和配置历史恢复。
- [x] F14（V07）完成依赖预览、排空、启停与导航刷新。停用时暂停相关计划，重新启用时保留历史并要求确认。

下文 Batch A/B/C 表格保留首版交付时的验证状态。S4 继续推进日志与审计、监控告警、模块开发工具，以及备份恢复与版本回退演练。

---

## 1. 关键假设与范围边界（Key Assumptions）

1. **部署形态与架构**：单企业、多部门内部后台管理框架，采用**模块化单体（Modular Monolith）**架构，单租户设计。部门（`departments`）仅作为组织归属与数据范围维度，不作为多租户隔离边界。
2. **技术栈与运行环境**：
   - **后端**：ASP.NET Core Web API（Controllers 统一风格）、EF Core + Npgsql、PostgreSQL、ASP.NET Core Identity、内置 OpenAPI。
   - **SDK 版本说明**：首版使用 `net9.0`，2026-12-14 已统一升级至 `.NET 10 LTS`（`net10.0`）。
   - **前端**：React + TypeScript（`strict: true`）+ Vite + React Router + TanStack Query + Ant Design（当前环境 Node `v24.8.0` / npm `11.6.0`）。开发期由 Vite 代理 `/api`，生产期由 ASP.NET Core 同源托管静态资源与 `/api/v1`。
3. 首版受本机工具链限制，部分验证未执行。S3 已在本机使用 PostgreSQL 16、Playwright 和 Docker 复验，覆盖范围见上方归档记录。
4. **领域与全局约定**：
   - 文档与 UI 默认使用**简体中文**；代码、表名、列名、权限码、路由与配置键使用**英文**。
   - 时间统一以 **UTC** 存储于数据库，前端按配置时区（默认 `Asia/Shanghai`）格式化展示。
   - 金额数据库采用 `numeric(18,2)`、后端采用 `decimal`、API JSON 契约采用**十进制字符串**（如 `"1250.50"`）传递，严禁使用浮点数进行金额计算。
   - 统一 API 前缀 `/api/v1`，默认不包裹全局成功信封；错误统一返回 `application/problem+json`（含 `type`、`title`、`status`、`code`、`traceId`，校验失败附加 `errors`）。
5. **首版显式不做项**：微服务拆分、低代码表单/通用流程引擎、企业 OIDC/SSO 实盘联调（仅保留扩展点）、外部 SMTP 邮件发送（无邮件配置时采用受控管理员签发的一次性激活链接，不假装发信）、多租户。

---

## 2. 目录结构规划（Directory Layout）

```text
e:\Demo\
├── EnterpriseAdmin.sln                       # 后端解决方案
├── README.md                                 # 项目总览、请求管线、本地开发与迁移说明
├── .env.example                              # 开发/测试/生产环境变量模板（不含真实凭据）
├── .github/
│   └── workflows/
│       └── ci.yml                            # GitHub Actions CI（锁文件安装、构建、测试、检查）
├── deploy/
│   ├── docker-compose.yml                    # 本地开发用 PostgreSQL Compose（仅限本地）
│   └── Dockerfile                            # 生产多阶段构建镜像（Web + API 同源托管）
├── docs/
│   ├── implementation-plan.md                # 本文档：假设、目录、依赖、Batch A/B/C 与验收清单
│   ├── permissions.md                        # API 权限矩阵、数据范围、脱敏、状态条件与验收账号
│   ├── module-template.md                    # 新业务模块接入清单与最小接入模板
│   ├── data-model.md                         # ER 图、唯一性约束/索引、对象生命周期与隐私保留矩阵
│   ├── api-contract.md                       # /api/v1 响应契约、ProblemDetails 错误码与版本策略
│   ├── operations-runbook.md                 # 部署、迁移/回退、密钥轮换、可观测性、门禁与恢复演练手册
│   └── test-and-release-report.md            # 第 12 节验收矩阵与第 13 节上线前遗漏检查报告
├── src/
│   ├── server/
│   │   └── EnterpriseAdmin.Api/              # 模块化单体 Web API
│   │       ├── Common/                       # ProblemDetails、异常处理器、分页/排序、CSRF、健康检查、关联 ID
│   │       ├── Data/                         # AppDbContext、实体配置、Migrations、显式 --seed 命令
│   │       └── Modules/
│   │           ├── Auth/                     # 任务 01：Identity、Cookie 会话、CSRF、登录/改密/MFA
│   │           ├── Organization/             # 任务 02：部门树、用户档案与启停
│   │           ├── Permissions/              # 任务 03：权限目录、角色、按操作的数据范围授权引擎
│   │           ├── Expenses/                 # 任务 05：费用申请状态机、审批、时间线、仪表盘汇总
│   │           ├── Audit/                    # 任务 06：审计事件写入与只读查询
│   │           ├── FilesAndJobs/             # 任务 07（Batch B）：私有文件存储、PG 队列 Worker、导入导出
│   │           └── SystemConfig/             # 任务 08（Batch B）：数据字典、非敏感参数、站内通知
│   └── web/                                  # React + TypeScript + Vite 前端应用
│       ├── src/
│       │   ├── api/                          # fetch 客户端（Cookie/CSRF/ProblemDetails）、OpenAPI 契约与生成类型
│       │   ├── app/                          # 启动引导、router/、providers/、layout/、pages/（ErrorBoundary/403/404）
│       │   ├── features/                     # 业务模块（统一分 pages/、components/、api/、types/、constants/、utils/）
│       │   │   ├── auth/                     # 登录页、改密弹窗
│       │   │   ├── dashboard/                # 首页待办与范围汇总
│       │   │   └── expenses/                 # 费用列表、表单、详情、审批待办、时间线
│       │   └── shared/                       # components/、guards/、hooks/、i18n/、utils/（金额/时间/导航/图标）
└── tests/
    ├── EnterpriseAdmin.UnitTests/            # xUnit 单元测试（状态机、权限/范围计算、金额校验、错误映射）
    ├── EnterpriseAdmin.IntegrationTests/     # 真实 PostgreSQL 集成测试（由 TEST_POSTGRES_CONNECTION 控制）
    └── e2e/                                  # Playwright 端到端测试（Batch C）
```

> **模块隔离原则**：每个模块拥有自己的写入逻辑，严禁跨模块直接写对方数据表，也不为每张表机械套一层通用仓储（Generic Repository）。

---

## 3. 任务依赖关系（Task Dependencies）

```mermaid
flowchart TD
    T00["任务 00：项目骨架、管线、ProblemDetails、健康检查、CI"]
    T01["任务 01：Identity 登录、Cookie 会话、CSRF、账号安全"]
    T02["任务 02：组织部门、用户档案与角色归属"]
    T03["任务 03：权限码目录、角色与数据范围授权引擎"]
    T04["任务 04：前端启动流、AdminLayout、API 客户端与通用交互"]
    T05["任务 05：费用申请纵向切片（草稿/提交/审批/驳回/撤回/时间线）"]
    T06["任务 06：审计事件写入与只读查询"]
    T07["任务 07：私有文件、PG 持久化队列 Worker、导入导出"]
    T08["任务 08：数据字典、非敏感系统参数、站内通知"]
    T09["任务 09：集成测试、Playwright E2E、可观测性、部署/回退/恢复演练"]

    T00 --> T01
    T00 --> T04
    T01 --> T02
    T01 --> T03
    T02 --> T03
    T03 --> T05
    T04 --> T05
    T01 --> T06
    T03 --> T06
    T05 --> T06
    T03 --> T07
    T05 --> T07
    T06 --> T07
    T05 --> T08
    T06 --> T08
    T05 --> T09
    T06 --> T09
    T07 --> T09
    T08 --> T09
```

---

## 4. 分批实施计划（Batch A / B / C）

每条纵向切片遵循统一顺序：**数据与迁移 → 后端业务与权限 → 页面 → 测试 → 文档**。

### Batch A：首条可运行、可测试业务链路（已完成）
覆盖 **任务 00 + 任务 01 + 任务 02/03/04 最小切片 + 任务 05 + 任务 06（审计写入）**。

| 序号 | 模块/任务 | 关键交付项 | 状态 |
| :--- | :--- | :--- | :--- |
| A1 | 任务 00（骨架与契约） | `EnterpriseAdmin.sln`、`/api/v1`、12 阶段请求管线、`AddProblemDetails` + `GlobalExceptionHandler`、`/health/live` & `/health/ready`、关联 ID、JSON 日志、OpenAPI、限流、CSRF、显式 `--seed`、`.env.example`、`deploy/`、`.github/workflows/ci.yml`、`README.md` | 已实现且编译通过 |
| A2 | 任务 01（认证与会话） | ASP.NET Core Identity、HttpOnly Cookie 会话、登录节流与锁定、`/auth/csrf`、`/auth/login`、`/auth/logout`、`/auth/change-password`、`/auth/me` | 已实现且编译通过 |
| A3 | 任务 02/03（组织与权限最小切片） | `departments`、`users`、`roles`、`role_permission_grants`；服务端授权与按操作数据范围过滤（`Self`/`Department`/`SpecificDepartments`/`Company`）；目录与只读查询接口 | 已实现且单测通过 |
| A4 | 任务 04（前端骨架） | Vite + React + TS strict + Ant Design；启动流（`/auth/me` → 权限 → 路由）、`AdminLayout`、CSRF/ProblemDetails API 客户端、403/404/ErrorBoundary、首页范围汇总 | 已实现且构建通过 |
| A5 | 任务 05（费用申请切片） | `expense_requests`、`expense_actions`；状态机（Draft/PendingApproval/Approved/Rejected/Withdrawn）、禁止自审、`RowVersion` 并发控制（409）、提交时固化部门快照；我的申请/表单/详情/待办审批/时间线页面 | 已实现且单测通过 |
| A6 | 任务 06（审计写入） | `audit_events` 同事务写入登录、费用流转、用户/角色变更审计，过滤凭据与敏感字段 | 已实现且单测通过 |
| A7 | 单元测试与文档 | xUnit 单测 31/31 通过 + 门控集成测试 1/1 通过；前端 `tsc --noEmit` 0 错误、`vite build`（3103 modules）通过；交付 `docs/`、`README.md`、`deploy/`、CI | 已实现且验证 |

### Batch B：后台管理完备化、审计查询、异步文件任务与系统辅助（已完成）
覆盖 **任务 02/03/04 完整管理界面 + 任务 06 审计查询 + 任务 07 + 任务 08**。

| 序号 | 模块/任务 | 关键交付项 | 状态 |
| :--- | :--- | :--- | :--- |
| B1 | 任务 02 完整管理（组织与用户） | `POST /api/v1/departments`、`PATCH /api/v1/departments/{id}`（防自父节点与循环引用，有活跃下属或用户拒绝停用，写审计）；`POST /api/v1/users`、`GET/PATCH /api/v1/users/{id}`、`POST /api/v1/users/{id}/disable\|enable`、`PUT /api/v1/users/{id}/roles`（保护最后一名有效 `SystemAdmin` 不被禁用或剥离角色、可委派角色检查、写审计）；前端 `DepartmentsPage`、`UsersPage` | 已实现且单测/构建通过 |
| B2 | 任务 03 完整管理（角色与授权） | `POST /api/v1/roles`、`GET/PATCH /api/v1/roles/{id}`、`PUT /api/v1/roles/{id}/grants`（并发版本检查、受保护系统角色防越权修改、写审计）；前端 `RolesPage`（权限树 + 按操作数据范围矩阵编辑器 + 变更差异预览） | 已实现且单测/构建通过 |
| B3 | 任务 06 审计只读查询 | `GET /api/v1/audit-events`（分页，支持 `action`/`traceId`/时间范围过滤且最大跨度 90 天，需 `audit.read`）、`GET /api/v1/audit-events/{id}`；前端 `AuditLogPage` 与详情抽屉 | 已实现且构建通过 |
| B4 | 任务 07 文件、后台任务与导入导出 | 实体 `StoredFile`（`files`）、`BackgroundJob`（`jobs`，含租约/重试/去重键/结果文件）；`IFileStorage` + `LocalFileStorage`（私有目录、禁止原文件名作物理路径、类型/大小/内容校验）；`POST /api/v1/files`、`GET /api/v1/files/{id}/download`、`POST /api/v1/expenses/exports`（202 + `read ∩ export` 范围交集 + CSV 公式注入防护）、`POST /api/v1/expenses/imports`（预览校验 + 仅建本人草稿 + 批次/行级去重）、`GET /api/v1/jobs`、`GET /api/v1/jobs/{id}`、`POST /api/v1/jobs/{id}/retry`、`GET /api/v1/jobs/{id}/result`（下载时复核权限，撤权拒绝）；`JobWorkerService` 租约领取与退避重试；前端 `JobsPage` 及费用页导出/导入入口 | 已实现且单测/构建通过（DB 运行未验证） |
| B5 | 任务 08 字典、参数与站内通知 | 实体 `DictionaryType`、`DictionaryItem`、`SystemSetting`、`Notification`；`GET /api/v1/dictionaries/{code}`、`GET/POST /api/v1/dictionaries`、`POST/PATCH /api/v1/dictionaries/{code}/items`（停用项不影响历史展示）；`GET/PATCH /api/v1/settings`（非敏感参数白名单 `SiteName`/`ExportRetentionDays`/`DefaultTimezone`，类型范围校验 + 审计）；`GET /api/v1/notifications`、`GET /api/v1/notifications/unread-count`、`POST /api/v1/notifications/{id}/read`（仅收件人可读；费用审批/驳回同事务写通知）；前端 `DictionariesPage`、`SettingsPage`、`NotificationsPopover`、`NotificationsPage` | 已实现且单测/构建通过 |
| B6 | Batch B 单元测试与文档 | 后端 `dotnet build` 0 warnings/0 errors，`dotnet test` 42/42 单测 + 1/1 门控集成测试通过；前端 `tsc --noEmit` 0 错误、`vite build`（3112 modules）通过；同步更新 `docs/implementation-plan.md`、`docs/permissions.md`、`README.md` | 已实现且验证 |

### Batch C：生产级测试、可观测性、安全门禁与运维交付（收尾交付中）
覆盖 **任务 09**。

| 序号 | 模块/任务 | 关键交付项 | 状态 |
| :--- | :--- | :--- | :--- |
| C1 | 可观测性与启动 Fail-Fast | `AppMetrics.cs`（低基数 `Meter("EnterpriseAdmin.Api")`，无 `userId` 标签）、`/health/ready` 增加私有存储可写性探针、`StartupConfigValidator.cs` 生产配置强校验 | 交付中 |
| C2 | 验收矩阵单测、PG 集成测试与 Playwright E2E | `AcceptanceMatrixTests.cs`（覆盖第 12 节全部 6 条断言）、`StartupConfigValidatorTests.cs`、扩展 `PostgresIntegrationTests.cs`（由 `TEST_POSTGRES_CONNECTION` 门控）、`tests/e2e/` Playwright 规格与类型检查 | 交付中（实时 DB/E2E 未验证） |
| C3 | 安全发布门禁 CI 与完整交付文档 | 升级 `.github/workflows/ci.yml`（新增 NuGet/npm 漏洞扫描、Gitleaks 机密扫描与 Playwright E2E 作业）；交付 `docs/data-model.md`、`docs/api-contract.md`、`docs/operations-runbook.md`、`docs/test-and-release-report.md` | 已实现（CI 待远端运行验证） |

---

## 5. 验收清单与当前验证状态（Acceptance Checklist）

状态定义：`已实现且验证` / `已实现未验证` / `未实现` / `不适用及原因`。

| 编号 | 验收项 | 所属批次 | 当前状态 | 备注 / 证据 |
| :--- | :--- | :--- | :--- | :--- |
| AC-01 | 后端 `dotnet build EnterpriseAdmin.sln` 无错误通过 | Batch A | 已实现且验证 | 0 warnings, 0 errors（`net9.0`） |
| AC-02 | 后端 `dotnet test EnterpriseAdmin.sln` 单元测试通过（状态机、权限/范围、金额、ProblemDetails） | Batch A | 已实现且验证 | 31/31 单测通过 + 1/1 门控集成测试通过 |
| AC-03 | 前端 `tsc --noEmit` 严格类型检查与 `vite build` 通过 | Batch A | 已实现且验证 | `tsc --noEmit` 0 错误；`vite build`（3103 modules）通过 |
| AC-04 | 空库执行 `dotnet ef database update` 首次迁移成功 | Batch A | 未验证（本地未安装 Docker/PostgreSQL） | 已在 README 与 CI 中提供标准命令 |
| AC-05 | 显式种子命令 `dotnet run -- --seed` 幂等创建 A/B 部门、验收账号与 A1/B1 示例数据 | Batch A | 未验证（本地未安装 Docker/PostgreSQL） | 需连接 PostgreSQL 实例验证 |
| AC-06 | `/health/live` 与 `/health/ready` 分离；断开数据库仅影响 `/health/ready`（503） | Batch A | 未验证（本地未安装 Docker/PostgreSQL） | 需运行实例并断开数据库验证 |
| AC-07 | A 主管可读 A1，读/审批 B1 返回 404；财务审批返回 403；列表 `total` 与仪表盘不含 B1 | Batch A | 单测已验证 / PG 集成未验证（本地未安装 Docker/PostgreSQL） | `ScopeEvaluatorTests` & `ExpenseServiceInMemoryTests` 已通过 |
| AC-08 | 双主管并发审批 A1：恰好一次 200，另一次 409 `EXPENSE_VERSION_CONFLICT` | Batch A | 未验证（本地未安装 Docker/PostgreSQL） | 已实现 `RowVersion` 并发令牌，待真实 PG 并发测试 |
| AC-09 | 禁用账号后旧会话访问 API 返回 401；撤权后仍有效会话返回 403 | Batch A/B | 未验证（本地未安装 Docker/PostgreSQL） | 需运行时集成测试验证 |
| AC-10 | 组织/用户/角色完整 CRUD（部门防循环、最后一名 `SystemAdmin` 保护、可委派角色校验、角色授权并发版本检查） | Batch B | 已实现且单测/构建通过 | `BatchBUnitTests.cs`（42/42 单测通过）& 前端 0 TS 错误 |
| AC-11 | 审计事件只读分页查询（`audit.read`、最大 90 天时间跨度、`traceId` 检索） | Batch B | 已实现且构建通过 | `AuditEventsController.cs` & `AuditLogPage.tsx`，默认不授予 `SystemAdmin` |
| AC-12 | 私有文件、后台任务 Worker、CSV 导入（仅本人草稿 + 去重）与导出（`read ∩ export`、防公式注入、撤权后拒绝下载） | Batch B | 单测已验证 / DB 运行未验证（本地未安装 Docker/PostgreSQL） | `BatchBUnitTests.cs` 覆盖公式转义与范围交集；Worker 租约恢复待 PG 环境验证 |
| AC-13 | 数据字典（停用不影响历史）、非敏感系统参数白名单审计、站内通知（同事务写入 + 仅收件人可读） | Batch B | 已实现且单测/构建通过 | `SystemSettingValidator`、`DictionariesController`、`NotificationsController` 及前端页面 |
| AC-14 | Docker 多阶段镜像构建与 `docker-compose.yml` 干净环境启动 | Batch A/C | 已实现未验证（本地未安装 Docker/PostgreSQL） | 配置文件已交付于 `deploy/` |
| AC-15 | Playwright 端到端主链路与反向隔离路径回归 | Batch C | 已实现未验证（本地未安装 Docker/PostgreSQL） | 规格交付于 `tests/e2e/` 并接入 `.github/workflows/ci.yml` |
| AC-16 | 非生产环境备份恢复演练（RPO/RTO 实测）与漏洞/机密扫描门禁 | Batch C | 门禁已配置于 CI / 恢复演练未执行 | 详见 `docs/operations-runbook.md` 与 `docs/test-and-release-report.md` |

---

## 6. 生产交付前遗漏检查框架

在进入生产发布评审前，必须逐项补齐以下核对记录（不可用单一“通过”代替证据）：

- **配置与账户**：确认无默认生产密码；缺失必需配置时启动阶段 Fail-Fast；管理员邀请、MFA 恢复、离职禁用、密钥轮换均有实测记录。
- **数据与隐私**：按资源清单确认敏感字段（详见 `docs/permissions.md`）、保留期限（由业务与法务确认，不凭空填写）、可访问角色与清理责任人；支持合规留存例外。
- **文件与后台任务**：低权限账号不可读取他人任务元数据或文件；权限缩小后旧产物不可下载；私有文件与备份默认不暴露公网。
- **发布责任**：明确数据迁移、备份恢复、告警响应、漏洞处置与应急回退的具名负责人；测试环境通过不等于生产部署完成。
- **模块扩展验证**：按照 `docs/module-template.md` 规范，以新建最小申请类模块验证接入流程，不复制现有权限实现。
