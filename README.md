# 企业级后台管理框架（Enterprise Admin Framework）

基于 **ASP.NET Core + React + TypeScript + PostgreSQL** 构建的模块化单体企业后台管理框架，默认面向单企业、多部门的内部管理场景，首个完整纵向业务切片为「费用申请（Expense Requests）」。

---

## 1. 核心架构与技术栈

| 层级 | 技术选型 | 关键约定 |
| :--- | :--- | :--- |
| **后端** | ASP.NET Core Web API（Controllers）、EF Core + Npgsql、PostgreSQL、ASP.NET Core Identity、内置 OpenAPI | 模块化单体，统一前缀 `/api/v1`，无全局成功信封，错误统一 `application/problem+json` |
| **前端** | React、TypeScript（`strict: true`）、Vite、React Router、TanStack Query、Ant Design | 开发由 Vite 代理 `/api`；生产同源托管 Web 与 `/api/v1`；不使用 `localStorage` 存身份凭据 |
| **安全与授权** | 同源 `HttpOnly` Cookie + CSRF 防护、按操作计算的数据范围（`Self`/`Department`/`SpecificDepartments`/`Company`） | 默认拒绝；先判操作权限（403），再按操作过滤数据范围（超范围返回 404）；禁止自审 |
| **数据规范** | UTC 存储时间、金额 `decimal`/`numeric(18,2)`、乐观并发 `RowVersion` | API 金额以十进制字符串传递，禁用浮点；分页默认 20 最大 100，排序白名单 + 稳定次级排序 |

> API、单测和集成测试统一使用 `.NET 10 LTS`（`net10.0`）。`global.json` 选择本机最新的稳定 10.0 SDK。EF 工具由仓库清单锁定，执行 `dotnet tool restore` 恢复。

### 模块接入

后端按 `Modules/<ModuleName>/` 组织权限、菜单、服务、配置、任务和 EF 映射，前端按 `features/<module>/` 组织页面、API、查询键、按钮和路由。新增模块在 [ModuleCatalog.All](src/server/EnterpriseAdmin.Api/Modules/ModuleManifest.cs) 和 [前端功能列表](src/web/src/app/features.ts) 各登记一次。简单功能参考 Assets，审批与导出参考 Expenses。详见[模块接入清单](docs/module-template.md)。

### 功能模块总览（Batch A + Batch B）
- **认证与账号安全（任务 01）**：ASP.NET Core Identity、同源 `HttpOnly` Cookie、全写操作 CSRF 校验（含登录/退出）、登录节流与失败锁定、改密撤销旧会话。
- **费用申请纵向切片（任务 05）**：草稿创建/编辑、提交（固化部门快照）、主管待办审批/驳回（禁止自审、`RowVersion` 并发保护 409）、撤回、业务时间线与范围化首页汇总。
- **组织、用户与角色授权管理（任务 02/03，Batch B）**：部门树完整 CRUD（防自父节点/循环引用、活跃下属或用户停用保护）；用户 CRUD、启停与角色分配（保护最后一名有效 `SystemAdmin`、可委派角色检查）；角色与按操作数据范围矩阵配置（含变更差异预览与并发版本检查）。
- **审计只读查询（任务 06，Batch B）**：业务操作同事务写入审计，提供受 `audit.read` 保护的只读分页查询（支持 `action`/`traceId`/最大 90 天时间范围筛选），默认不授予 `SystemAdmin`。
- **私有文件、后台任务与导入导出（任务 07，Batch B）**：私有目录存储抽象（无公开直链、类型/大小校验）、基于 PostgreSQL 持久化的 `JobWorkerService`（租约领取与退避重试）、费用 CSV 导出（`read ∩ export` 范围交集、公式注入防护、下载时复核撤权）与草稿导入（批次/行级去重）、任务中心页面。
- **数据字典、系统参数与站内通知（任务 08，Batch B）**：字典启停与排序（停用不影响历史展示）、非敏感系统参数白名单（`SiteName`/`ExportRetentionDays`）修改审计、同事务写入的收件人隔离站内通知与未读角标。

### 交付文档导航
- 实施计划、目录结构与分批验收清单：[docs/implementation-plan.md](docs/implementation-plan.md)
- API 权限矩阵、数据范围、脱敏与验收账号：[docs/permissions.md](docs/permissions.md)
- 数据模型 ER 图、约束、对象生命周期与隐私保留矩阵：[docs/data-model.md](docs/data-model.md)
- API 契约、`ProblemDetails` 错误码与版本演进策略：[docs/api-contract.md](docs/api-contract.md)
- 日志中心架构、8 类日志采集、全链路 Trace 追踪与数据保留说明：[docs/logging-center.md](docs/logging-center.md)
- 生产部署、迁移/回退、可观测性、安全门禁与恢复演练手册：[docs/operations-runbook.md](docs/operations-runbook.md)
- 第 12 节验收矩阵与第 13 节生产交付前遗漏检查报告：[docs/test-and-release-report.md](docs/test-and-release-report.md)
- 新业务模块接入清单与最小模板：[docs/module-template.md](docs/module-template.md)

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
| 11 | 终结点映射：`/health/live`、`/health/ready`、`/openapi/v1.json`（仅开发或受权）、`/api/v1/*` | 存活与就绪探针分离（数据库不可用仅影响 `/health/ready` 返回 `503`）；业务控制器在应用层执行数据范围过滤与业务校验。 |
| 12 | SPA Fallback（显式排除 `/api`、`/health`、`/openapi`） | 仅将前端路由回退到 `index.html`；未知 `/api/*` 路由始终返回 `404 application/problem+json`，绝不返回 HTML。 |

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
- 权限目录、角色与数据范围授权（`SystemAdmin` 默认无费用/审计权限）
- 示例待审批费用单据 `A1`（Dept A）与 `B1`（Dept B）

### 步骤 5：启动后端与前端
终端 1（后端 API，默认监听 `http://localhost:5010`）：
```powershell
dotnet run --project src/server/EnterpriseAdmin.Api
```
本地开发可访问：
- 存活探针：`http://localhost:5010/health/live`
- 就绪探针：`http://localhost:5010/health/ready`
- OpenAPI 文档（仅开发环境）：`http://localhost:5010/openapi/v1.json`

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

## 6. 当前环境验证状态

2026-12-14 复验：.NET 10 Release 构建无警告，单测 76/76、PostgreSQL 16 集成测试 13/13、Playwright 本机 Chrome 5/5。Docker 构建在解析 `node:24-alpine` 时失败。详见 [验收报告](docs/test-and-release-report.md)。

以下为早期 Batch A/B/C 历史记录，不代表当前环境。

| 验证项目 | 状态 | 说明 |
| :--- | :--- | :--- |
| Batch A & B 后端解决方案编译（`dotnet build`） | **已实现且验证** | 0 warnings, 0 errors（目标框架 `net9.0`，本机 `.NET SDK 9.0.300`） |
| Batch A & B 后端单元测试（`dotnet test`） | **已实现且验证** | 42/42 单元测试通过 + 1/1 门控集成测试通过 |
| Batch A & B 前端严格类型检查与生产构建（`tsc --noEmit` / `vite build`） | **已实现且验证** | 0 TypeScript 错误，`vite build`（3112 modules）通过（Node `v24.8.0` / npm `11.6.0`） |
| Batch C 后端可观测性、启动 Fail-Fast 与验收矩阵单测 | **交付回归中** | 由 `backend-dev` 执行 `dotnet build` & `dotnet test` 回归 |
| Batch C Playwright E2E 规格与安全门禁 CI（`.github/workflows/ci.yml`） | **已实现未验证（本地未安装 Docker/PostgreSQL）** | 规格与 CI 流水线已就绪，待具备 PostgreSQL / CI 环境实盘运行 |
| PostgreSQL 空库迁移（`dotnet ef database update`） | **未验证（本地未安装 Docker/PostgreSQL）** | 待具备 PostgreSQL 环境或 CI 中验证 |
| 显式种子命令（`dotnet run -- --seed`） | **未验证（本地未安装 Docker/PostgreSQL）** | 待连接 PostgreSQL 后验证幂等性 |
| `/health/live` 与 `/health/ready` 断库恢复验证 | **未验证（本地未安装 Docker/PostgreSQL）** | 待运行实例并断开数据库验证 |
| 真实 PostgreSQL 集成测试、并发审批 409 与 Worker 租约恢复 | **未验证（本地未安装 Docker/PostgreSQL）** | 集成测试受 `TEST_POSTGRES_CONNECTION` 环境变量控制 |
| Docker 镜像构建与 `docker-compose.yml` 启动 | **未验证（本地未安装 Docker/PostgreSQL）** | `deploy/Dockerfile` 与 `deploy/docker-compose.yml` 已就绪 |
| 非生产环境备份恢复演练（RPO/RTO 实测） | **未实现（待非生产环境演练）** | 演练手册与记录表见 `docs/operations-runbook.md` |
