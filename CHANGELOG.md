# Changelog

本文档记录 `EnterpriseAdmin` 项目自初始化以来的全部功能演进、架构重构、问题修复与工程化改进，格式遵循 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/) 规范。

---

## [Unreleased]

### 2026-12-19 — 管理核心运维能力（admin-core-ops Phases 1–7）与表格操作列修复

#### Added（新增）
- **管理核心运维能力（`admin-core-ops` Phases 1–7）**（`b56547e`）
  - **Phase 1 数据模型与双版本迁移**（`14103ba`）：新增 `user_sessions`、`login_logs` 表，扩展 `users.MustChangePassword` 与 `audit_events.ClientIp`，提交 `20261218134322_AddAdminCoreOps`（Full）与 `20261218134523_FrameworkAddAdminCoreOps`（Framework）。
  - **Phase 2 密码重置、强制改密与账号解锁**（`44f3fb3`）：新增 `ResetPasswordModal`、`ForceChangePasswordPage` 与 `MustChangePasswordMiddleware`（未改密会话拦截返回 `403 PASSWORD_CHANGE_REQUIRED`），补充 `btn.users.reset_password` 与 `btn.users.unlock`。
  - **Phase 3 在线会话管理与强制踢下线**（`fd5d13c`）：新增 `SessionsPage`（`menu.sessions`、`btn.sessions.revoke`）与个人中心 `ProfileSessionsPanel`，并接入缓存治理域。
  - **Phase 4 审计增强、异步 CSV 导出与登录日志**（`4447223`）：扩展 `AuditQueryFilter` 多维筛选与来源 `ClientIp`，新增 `AuditExportJob`（`btn.audit.export`）、`LoginLogsController` / `LoginLogWriter`、`LoginLogsPage`（`menu.login_logs`）及个人中心 `ProfileLoginHistoryPanel`。
  - **Phase 5 角色运维与生效权限诊断**（`d00ceee`）：新增 `RoleManagementService`、`RoleCloneModal`、`RoleMembersDrawer`（成员变更轮换 `SecurityStamp` 使旧会话失效）、`EffectivePermissionService` 与 `EffectivePermissionsDrawer`，补充 `btn.roles.delete` / `btn.roles.clone` / `btn.roles.members`。
  - **Phase 6 维护模式、动态安全策略与数据保留**（`7b8f912`）：新增 `MaintenanceModeMiddleware` / `MaintenancePage`（非管理员返回 `503 SERVICE_IN_MAINTENANCE`）、`SecurityPolicyProvider`（`system.security-policy` 缓存域）、`DynamicPasswordValidator`、`IpAllowlistMiddleware`（含防自锁校验）、`DataRetentionService` / `DataRetentionController` 及 `SettingsPage` 配置入口。
  - **Phase 7 首次运行初始化向导与双版契约同步**（`6cded6b`）：新增 `SetupController`、`SetupWizardService` 与 `SetupWizardPage`，持久化初始化完成状态；同步更新 `docs/permissions.md`、`docs/api-contract.md`、Full / Framework 双版 OpenAPI 生成类型、中英双语 i18n 与对应单元测试。
- **表格操作列统一收敛组件 `TableRowActions`**
  - 新增 `src/web/src/shared/components/TableRowActions.tsx`、`common.moreActions` 中英双语词条与 `src/web/test/shared/TableRowActions.test.tsx`，默认最多展示 3 个内联按钮，其余收进省略号（`•••`）下拉菜单（菜单内确认改用 `App.useApp().modal.confirm`，避免下拉关闭卸载 `Popconfirm`）。

#### Changed & Fixed（变更与修复）
- **表格固定列表头错位与操作列自适应列宽修复**
  - 修复 `ResizableTable.tsx` 内联 `position: style?.position ?? 'relative'` 覆盖 Ant Design `6.7.4` `.ant-table-cell.ant-table-cell-fix` 类 `position: sticky` 导致固定列表头随横向滚动错位的问题；改为在 `index.css` 仅对 `:not(.ant-table-cell-fix)` 表头应用 `position: relative`，并补充 `AdminTable.test.tsx` 回归测试。
  - 新增 `.table-row-actions` 单行紧凑样式，将 `UsersPage`、`RolesPage`、`CacheManagementPage`、`FilesPage`、`AnnouncementsPage`、`AssetListPage` 接入 `TableRowActions`（为 `RolesPage`、`AnnouncementsPage` 补齐 `fixed: 'right'`）。
  - 在 `UsersPage`、`PositionsPage`、`FilesPage`、`SessionsPage`、`RecurringJobsPage`、`RolesPage`、`CacheManagementPage`、`AnnouncementsPage`、`AssetListPage`、`SettingsPage`、`MenusPage` 统一使用 `scroll={{ x: 'max-content' }}` 并移除操作列硬编码宽度以按内容自适应（为原无宽度的 `ellipsis` 文本列补充合理宽度上限），同时放宽 `AuditLogPage`（`90 → 110`）与 `AuditDetailDrawer`（`72 → 84`）的单按钮列宽。

### 2026-12-18 — 缓存治理（Cache Management）与 S4 交付合并（F11 / F12 / F13）

#### Added（新增）
- **缓存运行态治理与分域失效（Cache Governance）**（`c6a4fb7`）
  - 后端新增 `CacheOptions`、`IAppCache`（基于 `HybridCache` / `IMemoryCache`）、`ICacheTelemetryTracker`、`ICacheBackendDiagnostics` 与 `ICacheRegionRegistration`，并将认证授权、模块状态、系统字典/参数拆分为 `AuthCacheRegions`、`ModuleCacheRegion`、`SystemCacheRegions`。
  - 新增 `CacheController`、`CacheManagementService` 与 `CacheDtos`，提供概览统计、公共域只读预览（禁止预览敏感认证域）、域预热、按目标精准失效及受控全量清空，全部管理动作写入 `audit_events` 审计日志。
  - 新增 `cache.read` / `cache.manage` 权限（同步更新 `docs/permissions.md`）、`menu.cache` / `btn.cache.manage` 菜单键，以及前端 `CacheManagementPage`（`CacheOverviewCards`、`CacheRegionPreviewDrawer`、`CacheTargetEvictModal`）与 `CacheManagementUnitTests` / `CacheManagementIntegrationTests` / `CacheManagementPage.test.tsx`。
- **F11 跨模块审计追踪与执行历史（Audit Trace & Execution History）**（`d214c2c`、`docs/audit-detail-integration.md`）
  - 扩展 `JobExecution` 尝试记录与 `AnnouncementScheduleRun`，引入 `SafeErrorSummary` 脱敏错误摘要，规范批处理/任务失败不泄漏原始异常详情并保证事务回滚无成功审计残留。
  - 新增 `AuditTraceContracts`、`AuditTraceService`、`AuditJobTraceReader`、`PositionImportAuditTraceProvider` 与 `AnnouncementAuditTraceProvider`，支持按 `eventId` / `refType` / `refId` 串联任务尝试、结果产物、定时公告版本与权限隔离。
  - 前端升级 `AuditLogPage` 与 `AuditDetailDrawer`，支持深链接直达、关联链展示与 `Restricted` / `ModuleDisabled` 安全占位。
  - 新增双版本迁移：`20261218074537_AddAuditTraceExecutionHistory`（Full）与 `20261218074802_FrameworkAddAuditTraceExecutionHistory`（Framework）。
- **F12 运行概况监测与站内告警中心（Monitoring & Alerting）**（`b956346`、`44b0250`）
  - 新增 `MonitoringModule`、`MonitoringController`、`AlertsController`、`MonitoringSamplerService`、`MonitoringQueryAndAlertService`、`MonitoringSnapshotStore` 与 `RuntimeHttpMetricsStore`，支持冷启动未知（`NotCollected`）、零流量（`NoTraffic`）、依赖异常保留陈旧样本不刷新时间、可执行/退避积压区分、告警去重、确认与恢复闭环。
  - 告警触发/恢复自动写入 `AlertIncident` 审计事件并通过 `AuditCorrelationRefDto` 打通 **F12 → F11 审计详情跳转**（仅对 `audit.read` 开放链接）。
  - 前端新增 `MonitoringOverviewPage`、`AlertsPage`、`AlertDetailDrawer`、`AlertRuleEditModal` 与 `SignalStatusTag`，配置 `monitoring.read` / `alerts.handle` / `alerts.manage` 权限及菜单。
  - 新增双版本迁移：`20261218080011_AddMonitoringAlerts`（Full）与 `20261218075923_FrameworkAddMonitoringAlerts`（Framework）。
- **F13 单实体模块脚手架（Module Scaffold CLI）**（`5ac35c8`、`44b0250`）
  - 新增 `scripts/scaffold-module.mjs` 与 `scripts/scaffold/`（`constants`、`validator`、`templates/backend`、`templates/frontend`、`patches`），支持默认 dry-run 预览、确定性代码生成、冲突/越界防护与文档 `docs/module-scaffold.md` / `docs/examples/scaffold-sample.spec.json`。

#### Changed & Fixed（变更与修复）
- **S4 集成缺陷修复、主干合并与契约同步**（`44b0250`、`0e41f65`）
  - 修复 `scripts/scaffold/templates/backend.mjs` 唯一约束校验模板插值缺 `$` 导致的 `CS0103` 编译失败，并在 `docs/module-scaffold.md` 补充 `Migrations` / `FrameworkMigrations` 双快照字母序同步说明。
  - 修复 `MonitoringSamplerService` `app_jobs_aggregate` 分组排序在 EF Core PostgreSQL 下的 LINQ 翻译异常，以及 `MonitoringOverviewPage.tsx` 硬编码导致的 `check:i18n` 失败。
  - 修复 `PositionCsv` 空白行产生虚假列错误、`JobResultTests` 对齐 `SafeErrorSummary`、`AnnouncementDetailModal` 回执乐观更新及 `RecentAnnouncementsCard` 错态隔离，更新 `s2.spec.ts` 与 `s3-acceptance.spec.ts` 匹配最新定时任务与查询控件。
  - 将缓存管理（`c6a4fb7`）与 `s4/integration`（`44b0250`）合并至 `main`（`0e41f65`），解决 `features.core.ts` 与 `menuDefaults.ts` 冲突并重新导出/同步 Full 与 Framework 两套 OpenAPI 规范、`openapi*.generated.ts` 及 `contractCheck.ts`，更新 `docs/test-and-release-report.md` 验收记录。
- **`SystemAdmin` 全量菜单、按钮与权限策略调整**（`66886e3`）
  - 放开 `SodPolicyValidator` 中对 `SYSTEMADMIN` 的默认菜单限制，`ProductionAdminBootstrap.SystemAdminPermissions` 改为覆盖当前版本全量 `PermissionCatalog.AllCodes`，`ProductionMenuInitializer` 自动为 `SYSTEMADMIN` 绑定全部 `ProductionDefaultMenus`。
  - 在 `AuthorizationScopeService` 与 `MenuAuthorizationService` 新增 `SystemAdmin` 运行时兜底：持有 `SYSTEMADMIN` 角色时自动拥有全部已注册权限（`Company` 范围）与全部启用模块下的活跃菜单/按钮（仍受模块启停开关及“禁止自审”等业务约束），同步更新 `docs/permissions.md` 与对应单测/集成测试。

### 2026-12-18 — 基础设施标准化、Hangfire/CAP 迁移与 SignalR 实时通知

#### Added（新增）
- **SignalR 实时通知推送**（`eb8d35e`）
  - 后端新增 `AppRealtimeHub`、`SignalRRealtimePublisher` 与 `RealtimeExtensions`，并增加 EF Core 拦截器 `NotificationCommitInterceptor`（仅在 `SaveChanges` 或显式事务提交成功后推送未读通知，避免事务回滚产生脏推送）。
  - `NotificationsController` 标记单条/全部已读后同步向当前用户推送 `readChanged` 事件。
  - 前端引入 `@microsoft/signalr`（`^11.0.0`），新增 `src/web/src/shared/realtime/`（`RealtimeProvider`、`realtimeClient`、`useRealtime`）与 `useNotificationsRealtime`；`NotificationsPopover` 在连接活跃时取消固定轮询，仅在断线时保留 30 秒兜底刷新。
  - 补充 `RealtimeTests`、`RealtimeIntegrationTests` 与前端 `realtime.test.tsx`。
- **Hangfire 定时任务管理与 Dashboard**（`dc9176b`、`35027db`、`060f6a9`）
  - 新增 `RecurringTasksController`、`RecurringTaskService` 与 `/hangfire` 仪表板（通过 `HangfireDashboardAuthFilter` 鉴权），支持通过配置文件与 `appsettings.schema.json` 管理 `HangfireOptions` 与 `EventBusOptions`。
  - 前端新增 `RecurringJobsPage` 与 `RecurringTaskModal`，任务中心（`JobsPage`）为系统管理员提供 Hangfire Dashboard 快捷入口，并补充 `RecurringJobsPage.test.tsx`。
- **后端标准化公共库接入**（`5fb8a69`）
  - 引入 `FluentValidation.DependencyInjectionExtensions`（`12.2.0`）、`Scalar.AspNetCore`（`3.5.2`）、`Microsoft.Extensions.Caching.Hybrid`（`10.11.1`）、`CsvHelper`（`34.1.0`）、`FileSignatures`（`7.3.0`）与 `Testcontainers.PostgreSql`（`4.17.0`）。
- **前端公共库与 Vitest 单测体系**（`8a612d4`）
  - 引入 `openapi-fetch`（`^0.13.5`）、`i18next`（`^24.2.3`）、`react-i18next`（`^15.4.0`）、`papaparse`（`^5.5.2`）与 `@dnd-kit/*`（工作台拖拽排序）。
  - 搭建 `vitest`（`^5.1.2`）+ `@testing-library/react` + `jsdom` 测试体系。
- **Playwright E2E 稳定性工具链**（`befd6e6`）
  - 新增多上下文隔离 fixture（`tests/e2e/fixtures/contexts.ts`）、稳定性巡检脚本（`run-stability.mjs`）、trace 校验脚本（`verify-trace.mjs`）及结果解析测试（`playwright-results.mjs` / `playwright-results.test.mjs`）。
  - `playwright.config.ts` 开启 `failOnFlakyTests: true` 并输出 JSON 测试报告。

#### Changed（变更与重构）
- **后台任务、事件总线与调度基础设施迁移**（`dc9176b`、`060f6a9`、`35027db`）
  - 后端使用 **Hangfire**（`1.8.25` + PostgreSQL / InMemory）与 **DotNetCore.CAP**（`10.1.0` + PostgreSQL / InMemory / RabbitMQ）全面替代自研后台任务引擎、Outbox 派发器与调度器。
  - 更新 `Migrations` 与 `FrameworkMigrations` 双版本数据库迁移（`HangfireAndCapMigration`、`AddRecurringTasks` 等），并同步 Full 与 Framework 两套 OpenAPI 规范及 `openapi-typescript` 生成类型与 `contractCheck.ts`。
- **前端结构拆分与构建分包调优**（`8a612d4`、`abb2a58`）
  - 按功能域重组前端目录，将根级 `Auth`、`Brand`、`LayoutSettings`、`UserPreferences` 拆分为独立的 `*Context.tsx` 与 `*Provider.tsx` 以符合 React Fast Refresh 规范。
  - 将资产、文件、模块管理、公告/通知、组织部门、菜单/角色权限、字典/系统参数页面中的大型弹窗抽离为独立组件（补充 `AnnouncementDraftModal.test.tsx`），并优化 `vite.config.ts` 分包配置与代理规则。
- **容器构建与运维文档更新**（`4e4ba0a`、`a50e9fd`）
  - `deploy/Dockerfile` 支持 `INCLUDE_EXAMPLE_MODULES`（切换 Full / Framework 双版本构建）与 `NODE_IMAGE` 镜像源参数，并同步更新 `.dockerignore` 与 `deploy/verify-production-image.sh`。
  - 更新 `.github/workflows/ci.yml` 门禁检查、`README.md`、`docs/operations-runbook.md`、`docs/implementation-plan.md`、`docs/module-template.md`，新增 `docs/test-and-release-report.md`。

#### Removed（移除）
- 移除前后端自研 `Schedules` 模块（含 `CronScheduleCalculator`、`ScheduleProcessor`、`ScheduleService`、`SchedulesPage` 等）以及 `JobProcessor`、`JobWorkerService`、`OutboxDispatcherService`、`ModuleStateProvider` 等旧版自研队列/调度组件，同时移除 `Cronos` 与 `CronExpressionDescriptor` 依赖（`dc9176b`、`35027db`）。

---

## 2026-12-16 ~ 2026-12-17 — 双版本架构（Framework / Full）与 S1–S3 核心业务能力

#### Added（新增）
- **S0 双版本裁剪与核心基础设施**（`f1da4a2`、`3ba3bc5`、`fc3c91a`、`f165930`）
  - 实现基于 `IncludeExampleModules` 条件编译、双迁移集（`Migrations` / `FrameworkMigrations`）与双前端特性注册表（`features.core.ts` / `features.ts`）的 **Framework（核心框架版）** 与 **Full（含示例模块完整版）** 双版本体系。
  - 交付 **F01 个人中心**：用户资料、头像上传引用与 JSON Schema 偏好校验，支持跨设备暗色主题与时区持久化同步。
  - 交付 **F02 岗位与调动管理**：`Position` 实体、岗位配置及人员调动履历 `UserAssignmentHistory`。
  - 交付 **F03 文件中心**：`FileCenterService` 私有文件生命周期管理与引用计数清理。
  - 交付 **F08/F09 站点默认设置**：全局默认时区/语言配置及前端统一格式化能力。
  - 在 CI 中加入双版本编译、迁移、契约检查与 E2E 门禁，更新运维手册。
- **S2 岗位批量流转、用户批处理与站内公告**（`677d5cb`）
  - 支持权限作用域内的岗位 CSV 校验预览、原子导入、筛选导出与任务结果文件跨重启追踪下载。
  - 支持版本化用户批量更新。
  - 新增 `Announcements` 站内公告模块，支持受众快照冻结、幂等去重投递、强制阅读回执与可撤回附件。
- **S3 定时公告、参数版本与模块生命周期**（`0855106`）
  - 新增预约发布公告、系统参数修订历史与回滚、运行时模块启停生命周期预览与校验、可定制工作台看板及中英文双语界面。

#### Fixed（修复）
- **全链路国际化与本地化一致性修复**（`7742cf2`）
  - 将业务工作流提示、服务端错误与系统通知改为结构化 `MessageKey` + 参数存储（覆盖双版本迁移），并在切换语言时保留用户表单输入。

---

## 2026-12-15 — Ant Design Pro 架构集成与单实例后端升级

#### Added & Changed（新增与变更）
- **Ant Design Pro 组件体系全面接入**（`6ce635e`、`f1d1bef`、`35f9abe`）
  - 使用 `ProLayout`、`ProTable`、`ProDescriptions`、`PageContainer`、`ModalForm`、`LoginForm` 与 `SettingDrawer` 统一各页面视觉规范与提交状态管理，登录后按路由树校验安全回跳路径。
- **单实例后端能力升级与数据护栏**（`c941e87`、`f637f1b`、`89c32d6`）
  - 引入共享授权缓存（`AuthCache`）、可观测性请求指标中间件、作用域查询护栏、软删除全局过滤、并发乐观锁校验与权限拒绝审计。
  - 修复 `ImportMigrationTests` 降级后对 `expense_requests` 表的 SQL 校验方式。
- **工程与开发配置**（`84b4027`、`4a8aa84`）
  - 解决方案文件从 `.sln` 迁移至 `.slnx` 格式，并添加项目级 `local-databases.json` 本地开发库配置。

---

## 2026-12-14 — 模块化单体重构、动态 RBAC 与生产部署演练

#### Added & Changed（新增与变更）
- **模块化单体重构与模板模块**（`7c23982`、`dcfba2e`）
  - 按业务域梳理模块边界与 `ModuleManifest` 清单校验，新增 `Assets` 作为标准业务模块模板。
- **数据库驱动动态菜单与权限树**（`d41d900`、`879da1c`、`fcea89c`）
  - 实现数据库存储的菜单/按钮配置与动态权限树，新增幂等生产菜单初始化器，完善 `MenusPage` 表单生命周期与操作列交互。
- **前端依赖升级与构建修复**（`bf7e00c`、`2598d4c`）
  - 升级 `antd` 至 v6、`vite` 至 `8.4.2`，将 `REGISTERED_COMPONENT_KEYS` 拆出以符合 `eslint-plugin-react-refresh` 规则。
- **生产部署演练与 CI 修复**（`f265892`、`cf0b320`、`a72af13`、`4702617`）
  - 完善 `.NET 10` 生产 EF 迁移演练、DataProtection 持久化配置、反向代理 Forwarded HTTPS 头信任及密钥归档权限；加固费用导入校验与过期任务恢复。

---

## 2026-12-12 ~ 2026-12-13 — 框架初始化与全栈安全/并发专项治理

#### Added（新增）
- **框架初始化**（`a818c3d`）
  - 完成 EnterpriseAdmin 全栈基线搭建（ASP.NET Core + PostgreSQL + React + TypeScript），涵盖身份认证、组织部门与用户、RBAC 角色权限、系统字典/参数、站内通知、审计日志、费用示例与后台任务基础设施。
- **前端静态检查与 OpenAPI 契约管线**（`13d8e38`）
  - 引入 ESLint 9 Flat Config 与 OpenAPI → TypeScript 自动化类型校验管线。

#### Security & Fixed（安全与修复）
- **全栈安全、并发、性能与架构整改**（`5ab1b9f`）
  - **安全与认证**：修复登录/导入/导出限流策略覆盖、强制 RFC 9457 `application/problem+json` 错误响应、登出轮转 `SecurityStamp` 与绝对会话超时、封堵 `FilesController` 导出绕过与路径遍历、封堵 SoD 角色自提权及跨部门根节点越权。
  - **并发与数据一致性**：为 `BackgroundJob` 增加 `RowVersion` 并发令牌、修复批量更新后的 `ChangeTracker` 脏状态、新增导入去重部分唯一索引、为 `UsersController` 变更包裹事务并规范审计时间 UTC 查询与 UTF-8 截断。
  - **性能与架构**：拆解 `Program.cs` 为强类型配置选项（`.env.example`）、补充数据库性能索引、缓存部门树并消除导入/设置查询的 N+1 问题，补充真实 PostgreSQL 集成测试。
