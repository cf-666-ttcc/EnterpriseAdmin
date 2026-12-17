# 企业级后台管理框架｜已完成功能说明文档

> 本文档面向项目交付、验收与二次开发团队，汇总当前仓库（批次 A / B / C 全部完成并经真实 PostgreSQL 与浏览器全栈实测）已落地的全部功能模块、权限模型、运行方式与验证记录。

---

## 1. 系统概览与技术架构

本系统为面向**单企业、多部门内部管理**的企业级后台管理框架，采用**前后端分离 + 同源部署**架构，首个完整纵向业务为「费用申请」。

| 层次 | 技术栈与关键选型 | 说明 |
| :--- | :--- | :--- |
| **后端 API** | ASP.NET Core 10 Web API、EF Core 10 + Npgsql、ASP.NET Core Identity、OpenAPI | 模块化单体，统一 `/api/v1` 前缀，无全局成功信封，错误统一 `application/problem+json` |
| **数据库** | PostgreSQL 16（EF Core 迁移管理） | UTC 时间存储，金额采用 `decimal(18,2)` / API 十进制字符串传递 |
| **前端应用** | React、TypeScript（`strict: true`）、Vite、React Router、TanStack Query、Ant Design 5 | 开发期由 Vite 代理 `/api` 与 `/health` 至 `http://localhost:5010`，生产同源提供静态资源与 API |
| **测试体系** | xUnit（单元测试 + 真实 PostgreSQL 集成测试）、Playwright（E2E 套件） | 覆盖状态机、权限与数据范围组合、并发冲突、租约恢复与正反向业务链路 |

---

## 2. 已完成功能模块清单

### S3 平台操作

- 在工作台用 `Ctrl+K` 搜索菜单。收藏和标签按账号隔离。自定义首页对应的模块停用后，登录时回到工作台并提示原因。
- 在个人中心切换语言和时区。岗位日期筛选及 CSV 导出均按应用有效时区解释自然日，包含起点并排除次日零点。
- 在公告预览中选择预约发布。系统在实际发布时确定收件人。全部已读后，要求确认的公告仍需单独确认。
- 在运行管理的计划管理页查看触发记录、重试失败任务或移交负责人。系统配置支持按组查看差异、填写变更原因和恢复历史。停用字典项后，已有岗位保留历史显示。
- 在模块管理页预览依赖和在途任务。停用后等待排空。重新启用后进入计划管理，核对并手动恢复需要继续执行的计划。

### 2.1 公共基础设施与安全管线（任务 00）
- **统一响应与错误契约**：普通查询 `200`、分页 `{ items, page, pageSize, total }`（默认 20，最大 100）、创建 `201 + Location`、异步入队 `202 + jobId + statusUrl`、无返回体 `204`；所有错误（含 400 模型校验、401/403/404/409/429/500）统一返回 `application/problem+json`，携带稳定错误码 `code` 与 `traceId`，API 永不重定向至 HTML 登录页。
- **12 阶段请求管线**：转发头处理 → 请求关联 ID（`CorrelationIdMiddleware`）→ 低基数请求指标（`RequestMetricsMiddleware`）→ 全局异常处理（`GlobalExceptionHandler`）→ 空状态码归一化 → HSTS → 路由 → 限流（含登录防爆破限流）→ 认证 → 授权 → CSRF 校验（`CsrfValidationMiddleware`）→ 端点映射。
- **健康探针与 OpenAPI**：`/health/live`（存活）与 `/health/ready`（PostgreSQL 连通性 + 私有文件目录可写性）分离；开发环境提供 `/openapi/v1.json`。
- **启动即验证（Fail-Fast）**：生产环境强制校验数据库连接串、拒绝示例占位密码并要求持久化 `DATA_PROTECTION_KEYS_DIR`。
- **低基数可观测指标**：内置 `Meter("EnterpriseAdmin.Api")`，记录 HTTP 延迟直方图、错误计数、后台任务成功/失败数与队列积压，不含 `userId` 等高基数标签。

### 2.2 登录、会话与账号安全（任务 01）
- **认证机制**：基于 ASP.NET Core Identity + 同源 `HttpOnly`、`SameSite=Lax` Cookie 会话，前端不在 `localStorage` 存储凭据。
- **CSRF 防护**：通过 `GET /api/v1/auth/csrf` 获取防伪令牌，所有写操作（含登录、退出、改密）强制校验 `X-CSRF-TOKEN`。
- **账号安全策略**：密码复杂度策略、连续失败锁定（5 次锁定 15 分钟）、登录失败不区分账号不存在或密码错误。
- **即时会话失效**：`SecurityStampValidatorOptions.ValidationInterval = TimeSpan.Zero`，禁用账号、修改密码或变更角色后旧会话立即失效。
- **前端体验**：支持登录页（`/login`）、修改密码弹窗、401 自动清理用户态与 TanStack Query 缓存并跳转登录页、403 独立无权限页（无登录死循环）。

### 2.3 组织架构与用户管理（任务 02）
- **部门管理（`/organization/departments`）**：
  - 部门树查询、新建部门、编辑部门与启停控制。
  - 严格防止自父节点与循环引用；存在活跃子部门或活跃用户时拒绝停用。
- **用户管理（`/organization/users`）**：
  - 分页列表、按用户名/姓名检索、按部门筛选，展示所属部门、角色标签、启停状态与创建时间。
  - 支持新建用户、编辑资料、启用/停用（含影响提示弹窗）与分配角色。
  - **防误锁保护**：禁止停用最后一名有效 `SystemAdmin`，禁止移除最后一名有效 `SystemAdmin` 的系统管理员角色；分配角色时校验委派权限范围。
  - 所有组织与用户变更均写入审计日志。

### 2.4 RBAC 角色权限与数据范围（任务 03）
- **权限目录**：所有权限码在代码层集中注册（`PermissionCatalog`），默认拒绝。
- **四级数据范围**：支持 `Self`（仅本人）、`Department`（本部门）、`SpecificDepartments`（指定部门）、`Company`（全公司），并支持显式 `IncludeSubDepartments`（是否包含下级部门）。
- **按操作独立算范围**：服务端先校验操作权限，再计算该操作下的数据范围并前置过滤数据库查询（列表、总数、详情、统计、导出一致）。
  - 严禁以某角色的「全公司查看」扩大另一角色的「本部门审批」。
  - 导出作为复合操作，自动取 `expenses.read` 与 `expenses.export` 的范围交集。
  - 缺操作权限返回 `403`，超出数据范围返回 `404`（不泄露对象存在性）。
- **角色与授权界面（`/permissions/roles`）**：支持角色列表、新建/编辑角色、权限与数据范围矩阵配置抽屉及变更差异预览；提交带 `RowVersion` 并发控制，受保护系统角色防越权篡改。

### 2.5 费用申请完整纵向业务（任务 05）
- **核心数据与精度**：金额使用 `decimal(18,2)` 存储并以十进制字符串传递，支持币种白名单（`CNY` / `USD` / `EUR`），提交时固化申请人所属部门快照（后续调岗不回写历史单据）。
- **严格状态机**：
  - `Draft`（草稿）：仅本人可编辑、提交。
  - `PendingApproval`（待审批）：符合范围的主管可审批通过或驳回（驳回必填原因）；申请人可在审批前撤回。
  - `Approved` / `Rejected` / `Withdrawn` 为终态，不可再修改。
  - **禁止自审**：即便申请人兼任主管，也不可审批自己的申请。
- **并发与事务一致性**：使用 `RowVersion` 乐观并发保护，两名主管同时审批同一单据时仅一人成功、另一人收到 `409 EXPENSE_VERSION_CONFLICT`；单据状态变更、操作时间线、成功审计与站内通知同事务提交。
- **前端页面**：
  - **工作台（`/`）**：按当前用户数据范围展示待办数量、个人状态统计与可见人民币总额。
  - **费用申请列表（`/expenses`）**：支持筛选、分页、新建/编辑草稿、导出 CSV 与导入草稿。
  - **待我审批（`/expenses/pending`）**：主管专属待审批队列，支持快速查看、通过与驳回。
  - **申请详情与时间线（`/expenses/:id`）**：展示基本信息、状态标签、按权限与状态动态呈现的操作按钮及完整审批时间线。

### 2.6 只读审计日志（任务 06）
- **必记事件**：覆盖登录/退出、用户启停与角色变更、部门变更、角色授权变更、费用创建/提交/审批/驳回/撤回/导出、字典与系统参数修改。
- **脱敏与只读**：采用字段允许清单记录脱敏变更 JSON，绝不记录密码、Cookie、令牌等凭据；审计记录仅提供只读查询接口，普通管理员不可修改或删除。
- **审计查询页（`/audit`）**：需 `audit.read` 权限，支持按动作、TraceId、时间范围（单次上限 90 天）分页检索，点击「详情」可在抽屉查看完整元信息与脱敏变更详情。

### 2.7 私有文件、后台任务与导入导出（任务 07）
- **私有文件存储**：通过 `IFileStorage` 抽象（本地开发使用私有目录 `LocalFileStorage`），以 GUID 作为物理对象键（不使用原文件名），校验大小与扩展名，下载时实时复核业务授权。
- **PostgreSQL 持久化任务队列 + 后台 Worker**：租约到期时，尚有执行次数的任务可重新领取；最后一次超时会转为失败，允许手动重试，旧 Worker 不能再提交结果。
- **费用 CSV 导出**：`POST /api/v1/expenses/exports` 返回 `202` 入队，内置 CSV 公式注入防护（对 `=`、`+`、`-`、`@` 等前缀安全转义）；执行时与下载结果时均复核当前权限，撤权后原结果不可下载。
- **导出上限**：筛选结果超过 `Exports:MaxRows`（默认 50000，有效范围 100 至 50000）时任务直接失败，不生成部分文件、不自动重试。缩小筛选范围后新建导出。
- **费用草稿导入**：`POST /api/v1/expenses/imports` 仅创建本人草稿。批内行号须为不重复的正整数。按任务 ID 和行号去重，不在事由里写入标记，重试保留人工修改。
- **任务中心（`/jobs`）**：展示当前用户提交的异步任务状态、进度、尝试次数，支持失败重试与结果文件下载。

### 2.8 数据字典、系统参数与站内通知（任务 08）
- **数据字典（`/system/dictionaries`）**：支持字典类型与字典项维护、排序及启停；停用项不再允许新选择，但历史记录仍正常展示。默认预置 `expense_category`（`cloud` / `travel` / `marketing`）。
- **系统参数（`/system/settings`）**：仅开放白名单非敏感参数（`SiteName`、`ExportRetentionDays`、`DefaultTimezone`），强校验类型与取值范围，变更写审计，禁止保存凭据。
- **站内通知（顶栏通知铃铛 + `/notifications`）**：费用审批结果同事务写入通知，严格仅收件人可读，支持未读角标计数与标记已读。

---

## 3. 预置角色与开发测试账号

通过 `dotnet run --project src/server/EnterpriseAdmin.Api -- --seed` 幂等生成以下 7 个验收账号（默认密码：`DevSeed!2026`，可通过环境变量 `SEED_DEFAULT_PASSWORD` 覆盖）：

| 用户名 | 显示名称 | 所属部门 | 角色 | 默认权限与数据范围 |
| :--- | :--- | :--- | :--- | :--- |
| `sysadmin` | 系统管理员 | 总公司 | `SystemAdmin` | 部门/用户/角色/字典/参数管理（全公司）；**默认无费用与审计权限** |
| `emp.a` | A部门员工 | 研发部（A部门） | `Employee` | 费用查看与创建（仅本人） |
| `emp.b` | B部门员工 | 市场部（B部门） | `Employee` | 费用查看与创建（仅本人） |
| `mgr.a` | A部门主管 | 研发部（A部门） | `DeptManager` | 费用查看与审批（A部门，不可自审）、费用创建（本人）、部门查看（A部门） |
| `mgr.b` | B部门主管 | 市场部（B部门） | `DeptManager` | 费用查看与审批（B部门，不可自审）、费用创建（本人）、部门查看（B部门） |
| `finance` | 财务专员 | 总公司 | `Finance` | 费用查看与导出（全公司，`read ∩ export`）；**无审批权限** |
| `auditor` | 审计专员 | 总公司 | `Auditor` | 审计日志只读查询（全公司） |

---

## 4. 本地运行与验证命令

### 4.1 数据库迁移与种子初始化
```powershell
$env:ConnectionStrings__DefaultConnection="Host=localhost;Port=5432;Database=enterprise_admin;Username=postgres;Password=<你的密码>"

# 应用迁移（自动建库）
dotnet tool run dotnet-ef database update --project src/server/EnterpriseAdmin.Api

# 幂等写入开发测试数据
dotnet run --project src/server/EnterpriseAdmin.Api -- --seed
```

### 4.2 启动前后端服务
```powershell
# 终端 1：启动后端 API（默认 http://localhost:5010）
$env:ConnectionStrings__DefaultConnection="Host=localhost;Port=5432;Database=enterprise_admin;Username=postgres;Password=<你的密码>"
dotnet run --project src/server/EnterpriseAdmin.Api

# 终端 2：启动前端 Vite（默认 http://localhost:5173，自动代理 /api 与 /health 至 :5010）
cd src/web
npm run dev
```

### 4.3 运行测试
```powershell
# 单元测试 + 真实 PostgreSQL 集成测试
$env:TEST_POSTGRES_CONNECTION="Host=localhost;Port=5432;Database=enterprise_admin;Username=postgres;Password=<你的密码>"
dotnet test EnterpriseAdmin.sln

# 前端类型检查与生产构建
cd src/web
npm run typecheck
npm run build
```

---

## 5. 已执行的验证记录

2026-12-14 的 .NET 10、PostgreSQL 16 和浏览器复验结果见[验收报告](test-and-release-report.md)。下表为升级前历史记录。

| 验证类别 | 覆盖内容 | 结果 |
| :--- | :--- | :---: |
| **后端编译** | `EnterpriseAdmin.sln`（3 个项目） | **通过**（0 警告，0 错误） |
| **后端单元测试** | 状态机、金额校验、权限与数据范围组合、验收矩阵 6 条断言、CSV 公式注入、Fail-Fast 配置 | **通过**（49/49） |
| **真实 PostgreSQL 集成测试** | 真实数据库连通性/模型校验、后台任务租约超时恢复 | **通过**（2/2） |
| **数据库迁移与种子** | `InitialCreate` 空库建表 + 连续两次 `--seed` 幂等校验 | **通过** |
| **前端类型检查与构建** | `tsc --noEmit` + `vite build` | **通过**（0 错误） |
| **浏览器 5 角色全栈实测** | `sysadmin`（含 403 边界与全部管理页）、`emp.a`（建单提交）、`mgr.a`（A/B 隔离与审批）、`finance`（全公司查看与 CSV 异步导出）、`auditor`（审计查询与详情抽屉） | **全部通过** |
| **Playwright E2E 类型检查** | `tests/e2e` TypeScript 编译检查（独立浏览器批量脚本执行待 CI/容器环境运行） | **类型检查通过** |

---

## 6. 关联工程文档索引

- 项目入口说明：[README.md](../README.md)
- 实施计划与验收清单：[implementation-plan.md](./implementation-plan.md)
- 权限矩阵与数据范围规范：[permissions.md](./permissions.md)
- 数据模型与隐私保留矩阵：[data-model.md](./data-model.md)
- `/api/v1` API 契约规范：[api-contract.md](./api-contract.md)
- 生产部署、可观测与恢复手册：[operations-runbook.md](./operations-runbook.md)
- 新业务模块接入清单：[module-template.md](./module-template.md)
- 测试与生产交付前遗漏检查报告：[test-and-release-report.md](./test-and-release-report.md)
