# 企业级后台管理框架（Enterprise Admin Framework）

基于 **ASP.NET Core + React + TypeScript + PostgreSQL** 构建的模块化单体企业后台管理框架，默认面向单企业、多部门的内部管理场景，首个完整纵向业务切片为「费用申请（Expense Requests）」。

---

## 1. 核心架构与技术栈

| 层级 | 技术选型 | 关键约定 |
| :--- | :--- | :--- |
| **后端** | ASP.NET Core Web API（`.NET 10 LTS`）、EF Core 10 + Npgsql、PostgreSQL 16、ASP.NET Core Identity、FluentValidation、内置 OpenAPI + Scalar | 分层模块化单体，统一前缀 `/api/v1`，无全局成功信封，错误统一 `application/problem+json` |
| **前端** | React 19、TypeScript 5.7（`strict: true`）、Vite 8、React Router 7、TanStack Query 5、Ant Design 6 + ProComponents 3、i18next、SignalR 客户端 | 开发由 Vite 代理 `/api`；生产同源托管 Web 与 `/api/v1`；不使用 `localStorage` 存身份凭据 |
| **平台基础设施** | Hangfire（PostgreSQL 持久化异步与定时任务）、DotNetCore.CAP（Outbox 集成事件总线）、HybridCache、SignalR（`/hubs/realtime`）、OpenTelemetry | 后台任务与集成事件可持久化追踪；指标遵循低基数约束，不携带 `userId`/`traceId` |
| **安全与授权** | 同源 `HttpOnly` Cookie + 全写操作 CSRF 防护、按操作计算的数据范围（`Self`/`Department`/`SpecificDepartments`/`Company`）、动态菜单与按钮控制 | 默认拒绝；先判操作权限（403），再按操作过滤数据范围（超范围返回 404）；禁止自审 |
| **双版本与数据规范** | Full（含示例业务）与 Framework（纯框架）编译期双版本与双迁移集；UTC 存储时间、金额 `decimal`/`numeric(18,2)`、乐观并发 `RowVersion` | API 金额以十进制字符串传递；分页默认 20 最大 100，排序白名单 + 稳定次级排序 |

> API、单测和集成测试统一使用 `.NET 10 LTS`（`net10.0`）。`global.json` 选择本机最新的稳定 10.0 SDK。EF 工具由仓库清单锁定，执行 `dotnet tool restore` 恢复。

### 模块接入与双版本裁剪

后端按 `Modules/<ModuleName>/` 组织权限、菜单、应用用例、领域模型、后台任务与 EF 映射；模块元数据登记于 [ModuleCatalog.All](src/server/EnterpriseAdmin.Api/Modules/ModuleManifest.cs)，DI 与 EF 注册登记于 [ModuleRegistrationCatalog](src/server/EnterpriseAdmin.Api/Modules/ModuleRegistrationCatalog.cs)。前端按 `src/web/src/features/<module>/` 组织页面、API、查询键与路由，登记于 [features.core.ts](src/web/src/app/router/features.core.ts)（Framework 核心模块）或 [features.full.ts](src/web/src/app/router/features.full.ts)（Full 示例模块，入口为 [features.ts](src/web/src/app/router/features.ts)）。简单 CRUD 参考 Assets，审批与导入导出参考 Expenses。详见[模块接入清单](docs/module-template.md)与[后端分层架构设计](docs/backend-layered-architecture.md)。

### 功能模块总览

- **认证、个人中心与账号安全**：ASP.NET Core Identity、同源 `HttpOnly` Cookie、全写操作 CSRF 校验（含登录/退出）、登录节流与失败锁定、改密撤销旧会话；个人资料/头像、多语言与时区偏好。
- **组织架构、岗位与批量调动**：部门树完整 CRUD（防自父节点/循环引用、活跃下属或用户停用保护）；岗位管理与 CSV 模板/预览/批量导入导出；用户 CRUD、批量调岗、启停与角色分配（保护最后一名有效 `SystemAdmin`、可委派角色检查）。
- **RBAC 权限与动态菜单**：角色与按操作数据范围矩阵配置（含变更差异预览与并发版本检查）、菜单与按钮树管理；`SystemAdmin` 默认拥有全部已启用模块的菜单与权限（仍受模块启停开关与“禁止自审”等业务规则约束），普通角色按最小权限矩阵严格隔离。
- **跨模块审计追踪**：业务操作同事务写入只读 `audit_events`，支持 `action`/`traceId`/时间范围筛选，并可向下钻取关联业务详情与任务执行历史。
- **私有文件、Hangfire 任务中心与定时任务**：私有目录存储抽象（无公开直链、签名/类型/大小校验、文件生命周期与容量统计）；基于 **Hangfire + PostgreSQL** 的异步任务（导出/导入/投递）与可视化定时任务（`/jobs/recurring`），配合 **DotNetCore.CAP** Outbox 保证数据库写入与集成事件原子发布。
- **系统治理、公告与实时通知**：数据字典启停与引用检查、分组系统参数与版本恢复、运行态模块启停与排空、HybridCache 缓存运行态监控/预热/精准失效、公告草稿/受众预览/预约发布/撤回/回执确认，以及基于 **SignalR** 的实时站内通知推送。
- **运行监控与站内告警**：运行概况（HTTP 延迟/错误率、任务与系统健康采样）、告警规则阈值配置与告警事件确认处置。
- **示例业务模块（仅 Full 版）**：费用申请完整纵向切片（草稿/提交部门快照/待办审批驳回/禁止自审/`RowVersion` 409 并发保护/撤回/时间线/CSV 导入导出）与资产台账单实体 CRUD 示例。
- **开发期模块脚手架**：零外部依赖的单实体 CRUD 脚手架 CLI（`scripts/scaffold-module.mjs`）与本机 Web 界面（`scripts/scaffold-web/server.mjs`）。

### 交付文档导航
- 已完成功能全景说明：[docs/feature-manual.md](docs/feature-manual.md)
- 后端分层架构设计：[docs/backend-layered-architecture.md](docs/backend-layered-architecture.md)
- API 权限矩阵、数据范围、脱敏与验收账号：[docs/permissions.md](docs/permissions.md)
- 数据模型 ER 图、约束、对象生命周期与隐私保留矩阵：[docs/data-model.md](docs/data-model.md)
- API 契约、`ProblemDetails` 错误码与版本演进策略：[docs/api-contract.md](docs/api-contract.md)
- 审计详情跨模块集成指南：[docs/audit-detail-integration.md](docs/audit-detail-integration.md)
- 生产部署、迁移/回退、可观测性、安全门禁与恢复演练手册：[docs/operations-runbook.md](docs/operations-runbook.md)
- 新业务模块接入清单与最小模板：[docs/module-template.md](docs/module-template.md)
- 单实体模块脚手架 CLI 与本机网页工具：[docs/module-scaffold.md](docs/module-scaffold.md)
- 实施计划与验收清单：[docs/implementation-plan.md](docs/implementation-plan.md)
- 验收矩阵与发布验证报告：[docs/test-and-release-report.md](docs/test-and-release-report.md)

---

## 2. HTTP 请求管线顺序与设计理由（任务 00.3）

后端 `Program.cs` 严格按以下顺序编排中间件，任何调整都需评估对安全边界、错误响应与可观测性的影响：

| 顺序 | 中间件 / 阶段 | 设计理由 |
| :--- | :--- | :--- |
| 1 | `UseForwardedHeaders`（仅在反向代理后启用且配置受信任代理/网络） | 必须在依赖协议（HTTPS）、Host 或客户端 IP（限流、审计）之前解析真实来源，且仅信任白名单代理，防止伪造 `X-Forwarded-*` 头。 |
| 2 | 请求关联 ID（`X-Correlation-ID` / `traceId`）与结构化 JSON 请求日志 | 放在最外层异常处理之外，确保即使后续抛出未预期异常，日志仍能完整记录最终 HTTP 状态码、路由模板、耗时与 `traceId`（不记录请求体、Cookie、授权头与敏感查询值）。 |
| 3 | `UseExceptionHandler`（`IExceptionHandler` + `ProblemDetails`）与 API 范围 `StatusCodePages` | 统一捕获路由与业务管线中的已识别与未预期异常，补齐空错误体（401/403/404 等）为 `application/problem+json`；客户端不见堆栈、SQL 或内部路径；客户端取消不记 500；已开始写响应时不追加第二个 JSON 体。 |
| 4 | `UseHttpsRedirection` / `UseHsts`（生产按部署配置启用） | 强制传输加密，保护 `Secure` Cookie 与凭据。 |
| 5 | 静态文件（生产托管 `wwwroot` 前端构建产物） | 静态资源与健康检查不受 API JSON 契约和 CSRF 拦截影响。 |
| 6 | `UseRouting` | 解析终结点路由模板，供后续授权、限流与结构化日志读取准确路由信息。 |
| 7 | `UseAuthentication` | 解析同源 `HttpOnly` Cookie 会话并校验安全戳/会话有效性，必须先于授权与按用户限流。 |
| 8 | `UseAuthorization` | 执行操作权限校验；API 未登录返回 `401`（不重定向 HTML 登录页），缺操作权限返回 `403`。 |
| 9 | `UseRateLimiter` | 置于路由选择与认证之后，既能针对不同端点（登录、导入、导出、一般查询）配置不同限额，也能对已认证请求按用户维度限流，超限返回 `429` + `Retry-After`。 |
| 10 | CSRF 校验（Anti-Forgery，针对 Cookie 认证的写操作） | 在业务控制器执行前拦截缺失或无效 `X-CSRF-TOKEN` 的写请求（含登录与退出）。 |
| 11 | 终结点映射：`/health/live`、`/health/ready`、`/openapi/v1.json` 与 `/scalar`（仅开发或受权）、`/api/v1/*`、`/hangfire`、`/hubs/realtime` | 存活与就绪探针分离（数据库不可用仅影响 `/health/ready` 返回 `503`）；Hangfire 仪表盘受认证与权限过滤器保护；业务控制器在应用层执行数据范围过滤与业务校验。 |
| 12 | SPA Fallback（显式排除 `/api`、`/hubs/realtime`、`/hangfire`、`/health`、`/openapi`、`/scalar`） | 仅将前端路由回退到 `index.html`；未知 `/api/*` 路由始终返回 `404 application/problem+json`，绝不返回 HTML。 |

> **CORS 与部署形态说明**：项目默认采用**单实例同源部署**，默认**不启用 CORS**，使用进程内限流（登录/导出/导入/通用 API）与本地持久化卷存储私有文件及 Data Protection 密钥；若未来扩展至多副本部署，需切换为分布式限流（如 Redis）并共享持久化 Data Protection 密钥与对象存储。

---

## 3. 本地开发快速启动

### 前置依赖
- `.NET SDK 10.0.x`
- `Node.js 22+`（本机验证版本 `v24.8.0` / `npm 11.6.0`）
- `Docker` 与 `Docker Compose`（或本地已安装的 `PostgreSQL 16+`）

### 步骤 1：准备环境变量
复制模板并按本地开发环境填写（**切勿提交真实 `.env` 文件**）：
```powershell
Copy-Item .env.example .env
```

### 步骤 2：启动本地 PostgreSQL（仅限本地开发）
```powershell
docker compose -f deploy/docker-compose.yml up -d
```
> `deploy/docker-compose.yml` 仅面向本地开发，禁止将样例密码复用到测试或生产环境。

### 步骤 3：从空库执行数据库迁移
```powershell
dotnet ef database update --project src/server/EnterpriseAdmin.Api
```
> 若首次需要安装 EF CLI 工具：`dotnet tool install --global dotnet-ef`。

### 步骤 4：显式运行开发种子数据（幂等）
```powershell
dotnet run --project src/server/EnterpriseAdmin.Api -- --seed
```
该命令将幂等初始化：
- 两个业务部门：`Dept A`、`Dept B`（及总部/财务部）
- 7 个跨模块验收账号：`sysadmin`、`emp.a`、`emp.b`、`mgr.a`、`mgr.b`、`finance`、`auditor`（账号密码通过 `SEED_DEFAULT_PASSWORD` 环境变量或本地开发默认配置注入，不硬编码生产凭据；重复运行不产生重复记录）
- 权限目录、角色与数据范围授权（`SystemAdmin` 默认具备全部已启用模块的菜单与 `Company` 级权限；其余普通角色按最小权限矩阵隔离）
- 示例待审批费用单据 `A1`（Dept A）与 `B1`（Dept B）

### 步骤 5：启动后端与前端
终端 1（后端 API，默认监听 `http://localhost:5010`）：
```powershell
dotnet run --project src/server/EnterpriseAdmin.Api
```
本地开发可访问：
- 存活探针：`http://localhost:5010/health/live`
- 就绪探针：`http://localhost:5010/health/ready`
- OpenAPI 文档与 Scalar UI（仅开发环境）：`http://localhost:5010/openapi/v1.json`、`http://localhost:5010/scalar`
- Hangfire 仪表盘（需权限）：`http://localhost:5010/hangfire`

终端 2（前端 Vite 开发服务，代理 `/api` 至 `http://localhost:5010`）：
```powershell
cd src/web
npm ci
npm run dev
```

---

## 4. 构建与测试命令

```powershell
# 后端构建与单元测试
dotnet build EnterpriseAdmin.slnx
dotnet test EnterpriseAdmin.slnx

# 使用可创建 schema 的专用 PostgreSQL 16 测试库。未配置时本地跳过，CI 失败。
if ([string]::IsNullOrWhiteSpace($env:TEST_POSTGRES_CONNECTION)) { throw '请配置隔离测试库' }
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ConnectionStrings__DefaultConnection = $env:TEST_POSTGRES_CONNECTION
dotnet tool restore
dotnet ef database update --project src/server/EnterpriseAdmin.Api
dotnet test tests/EnterpriseAdmin.IntegrationTests/EnterpriseAdmin.IntegrationTests.csproj

# 前端类型检查、Lint 与生产构建
cd src/web
npm ci
npm run check:modules -- Debug
npm run typecheck
npm run lint
npm run build
```

---

## 5. 生产容器构建（同源托管）

`deploy/Dockerfile` 采用多阶段构建：先构建 React 静态产物，再编译 ASP.NET Core API 并将前端产物打入 `wwwroot`，由单一容器同源提供 Web 与 `/api/v1`。

```powershell
# 默认构建（Full 版）
docker build -f deploy/Dockerfile -t enterprise-admin:local .

# 框架版（不含示例模块）
docker build -f deploy/Dockerfile --build-arg INCLUDE_EXAMPLE_MODULES=false -t enterprise-admin:framework .

# Docker Hub 受限时显式切换 Node 镜像源（AWS Public ECR）
docker buildx build --load --build-arg NODE_IMAGE=public.ecr.aws/docker/library/node:24-alpine -f deploy/Dockerfile -t enterprise-admin:local .
```

> 详细构建失败分类、恢复默认路径与完整启动验收命令见 [docs/operations-runbook.md](docs/operations-runbook.md)。
>
> **生产迁移规范**：生产环境**不得**在应用启动时自动执行 `Database.Migrate()`，应以独立发布步骤使用专用迁移账户执行迁移（应用运行账户保持最小权限），并提前评估回退边界（回滚代码不等于回滚数据）。

---

## 6. 验证与发布门禁

仓库 CI（[.github/workflows/ci.yml](.github/workflows/ci.yml)）与本地验收覆盖以下门禁：
- **后端构建与测试**：Full（`IncludeExampleModules=true, MigrationSet=Full`）与 Framework（`IncludeExampleModules=false, MigrationSet=Framework`）双版本编译、`NetArchTest` 架构边界测试、单元测试、EF 无待处理模型变更检查与 PostgreSQL 16 集成测试。
- **前端与契约**：ESLint、i18n 键一致性检查（`check:i18n`）、前后端模块契约检查（`check:modules` / `check:modules:framework`）、Vitest 单测、双版本 TypeScript 严格检查与生产构建，以及构建期 OpenAPI 快照与生成类型无漂移验证。
- **安全与端到端**：NuGet / npm 高危漏洞审计、机密扫描、多阶段生产镜像冒烟（`deploy/verify-production-image.sh`）与 Playwright 全栈 E2E。

详细的历史阶段实测结果、问题记录与待办演练项（如非生产 RPO/RTO 恢复演练）均以[验收与发布报告](docs/test-and-release-report.md)为准。
