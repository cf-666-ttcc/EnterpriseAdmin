# EnterpriseAdmin 项目开发规则

本文件描述本仓库当前采用的架构模式，以及新增和修改代码时必须遵守的边界。它适用于整个仓库；更深目录中的 `AGENTS.md` 可以补充局部约定。详细设计以 `docs/backend-layered-architecture.md` 和 `docs/module-template.md` 为准。部分模块仍在渐进迁移，新增代码应遵守目标边界，旧代码按可验证的小切片逐步收敛。

若任务对应 `plans/` 中的计划，应先读该计划；计划中的长期不变量补充本规则，阶段清单和历史状态只描述当时执行情况，不能代替对当前 Git 状态、测试结果或环境的重新检查。

## 架构基线

- 后端是单个 ASP.NET Core 项目承载的 **Modular Monolith（模块化单体）**，按 `src/server/EnterpriseAdmin.Api/Modules/<ModuleName>/` 组织业务模块，由宿主在编译期组合。不要为了“分层”擅自拆微服务、增加项目程序集或引入运行时插件机制。
- 前端是 React + TypeScript 应用，按 `src/web/src/features/<feature>/` 组织业务功能；`app/` 管应用组合，`api/` 管公共 API 客户端与契约，`shared/` 只放多个功能真正共用的 UI、hook 和工具。
- 部署和 PostgreSQL 数据库当前保持集中式。Full 与 Framework 是必须兼容的两种模块/迁移配置；不能只验证其中一种后就认为改造完成。

## 后端分层与模块边界

- 依赖方向为 `Host/Composition Root -> Presentation -> Application -> Domain`。Infrastructure/Adapters 实现 Application 定义的端口，并可依赖 Application 与 Domain；Application 和 Domain 不得反向依赖 Infrastructure。
- Controller 是 HTTP 适配层：负责路由、绑定、授权元数据、CancellationToken 传递和 HTTP DTO/状态码映射。新 Controller 不得依赖 `AppDbContext`、EF Core，不得编排事务或承载业务流程。
- Application 按用例组织 Commands、Queries 或职责清楚的服务，负责授权与数据范围、用例编排、事务边界及结果映射。按稳定的变化原因拆分职责，不按行数机械拆类，也不把多个写路径重新塞进一个“大服务”。
- Domain 只放实体、值对象、状态转换和纯业务策略；不得依赖 ASP.NET Core、EF Core、存储/队列/缓存 SDK 或其他模块的内部类型。
- Infrastructure/Persistence 负责 EF 映射以及文件、缓存、CAP、Hangfire 等技术适配。不要为了隔离而给每个实体增加通用 Repository，也不要无明确需求引入 Mediator/CQRS 框架。
- `ModuleManifest` 只声明权限、菜单、依赖等模块元数据；模块 DI 与 EF 模型注册通过 `ModuleRegistrationCatalog` 和模块注册入口组合。新增模块/服务时同步更新注册与相关架构测试。
- 模块之间只依赖目标模块明确公开的 `Contracts`。同步用例使用窄接口，异步联动沿用 CAP 集成事件/Outbox。不得引用其他模块的 Controller、内部 Service、Persistence 类型或 Domain 实体，也不得通过共享 `AppDbContext` 绕开模块契约。确需兼容旧边界时，例外必须精确到类型/文件、写明原因并由架构测试覆盖。
- Manifest 中声明的依赖必须与代码引用和架构测试一致。不要把 Manifest 声明当作编译依赖隔离的替代品。
- 按一个用例组织多个业务输入时，使用语义明确且归属本模块的 Command/Query/Request DTO；不要创建通用 `Args`/`Params` 杂物袋。`CancellationToken`、DI 服务、`HttpContext`、扩展接收者和框架/第三方回调要求的参数不包装进业务 DTO；调整 HTTP 入参时保持 Route/Query/Body 来源和 OpenAPI 形状不变。
- 模块目录按复杂度采用，不为形式整齐创建空的 Application/Domain/Infrastructure 目录。优先延续触及模块的现有命名与布局，在职责确实清楚时逐步归位。

## 数据、权限与 API 不变量

- 对受控数据的列表、详情、统计、导出和文件操作，必须先计算当前操作者/部门范围，并在 SQL 查询执行前应用过滤；不要先取出数据再在内存中过滤。查询应保留投影、只读场景的 `AsNoTracking`、CancellationToken、稳定排序和分页上限。
- 写用例必须保留现有权限检查、数据范围、RowVersion/并发处理、审计和事务语义。业务数据与成功审计/通知按现有事务路径提交；拒绝审计与 CAP Outbox 保持各自现有机制。不要改变提交后缓存失效、SignalR 或事件发布的时序。
- Identity 表映射、RowVersion、软删除、文件引用、任务租约/重试和调度语义都是既有行为契约；重构这些路径时必须保留并用行为测试验证。
- Query cache 必须按用户/权限上下文隔离；Realtime 更新应维持正确失效，同时避免重复请求。Full-only 功能不得进入 Framework 产物或路由；共享模块在两种配置中的 schema 行为必须一致。
- HTTP 路由、JSON 字段、状态码、稳定错误码、权限码和 OpenAPI 都是兼容契约。除非任务明确要求，不要改变它们；有意修改时同步更新契约和相关测试。前端根据稳定错误码处理，不根据本地化错误文案分支。
- EF 实体配置归属业务模块；迁移由当前共享 `AppDbContext` 的迁移集合维护。纯架构/维护重构不顺带修改 schema；确有 schema 需求时单独评估并验证 Full/Framework 两套迁移，不得只更新一个版本。
- 涉及数据库、事务、迁移或 Outbox 的变更，必须用专用 PostgreSQL 测试数据库运行集成测试。不要连接或复用业务开发数据库；`[PostgresFact]` 被 Skip 不算通过。

## 前端功能边界

- 业务页面、组件、类型、API 函数、query keys、路由声明和本地化资源归属到相应 feature，并沿用该 feature 的现有目录习惯；按需增加子目录，不要求所有 feature 具有相同目录或空壳文件。服务端状态使用 TanStack Query；query key 由数据所属 feature 定义并复用，不由调用页面重复拼接。
- HTTP 请求走 `src/web/src/api/client.ts` 及现有 API 层，复用 Cookie、CSRF、ProblemDetails 和类型契约处理；不要在页面里散落 `fetch` 或复制请求基础设施。
- Feature 路由在本 feature 的 `routes.ts` 声明并惰性加载，再由 `app/router/features.core.ts` / `features.full.ts` 组合。路径、组件键和权限码须与后端模块/OpenAPI 一致；不要绕过服务端菜单与权限守卫。
- 页面负责查询、权限、命令和导航编排；可独立说明的纯展示职责放进组件。提取组件时保持状态和 query cache 的单一 owner，不复制编辑状态或服务端缓存。
- Feature 默认不得导入其他 feature 的内部实现。确有需要时只依赖其公开 barrel/API，并在 `src/web/scripts/check-feature-boundaries.mjs` 登记精确调用方、目标和理由；不要扩大为宽泛 allowlist。`shared/` 绝不能依赖 feature。

## 验证门禁

- 后端行为或模块边界变更至少运行相关单测，并按影响范围验证 Full 与 Framework Release 构建/单测。涉及数据库行为时还要运行两种配置的 PostgreSQL 集成测试。
- 前端变更至少运行相关 Vitest、lint 和 typecheck；涉及路由/feature 声明时运行 Full 与 Framework module checks；涉及文案时运行 i18n 检查。架构边界检查包含在 `npm --prefix src/web run lint` 中。
- 代表性命令（仓库根目录）：

```powershell
dotnet build EnterpriseAdmin.slnx --configuration Release -p:IncludeExampleModules=true -p:MigrationSet=Full
dotnet test tests/EnterpriseAdmin.UnitTests/EnterpriseAdmin.UnitTests.csproj --configuration Release -p:IncludeExampleModules=true
dotnet build EnterpriseAdmin.slnx --configuration Release -p:IncludeExampleModules=false -p:MigrationSet=Framework
dotnet test tests/EnterpriseAdmin.UnitTests/EnterpriseAdmin.UnitTests.csproj --configuration Release -p:IncludeExampleModules=false
dotnet test tests/EnterpriseAdmin.IntegrationTests/EnterpriseAdmin.IntegrationTests.csproj --configuration Release -p:IncludeExampleModules=true -p:MigrationSet=Full
dotnet test tests/EnterpriseAdmin.IntegrationTests/EnterpriseAdmin.IntegrationTests.csproj --configuration Release -p:IncludeExampleModules=false -p:MigrationSet=Framework
npm --prefix src/web run lint
npm --prefix src/web run test
npm --prefix src/web run typecheck
npm --prefix src/web run typecheck:framework
npm --prefix src/web run check:modules
npm --prefix src/web run check:modules:framework
npm --prefix src/web run check:i18n
npm --prefix src/web run build
npm --prefix src/web run build:framework
```

- 对 PostgreSQL 集成测试，先将 `TEST_POSTGRES_CONNECTION` 指向隔离测试数据库，再按 `IncludeExampleModules=true/false` 与 `MigrationSet=Full/Framework` 分别运行 `tests/EnterpriseAdmin.IntegrationTests/EnterpriseAdmin.IntegrationTests.csproj`。
- 最终检查 `git diff --check`。保留执行前已有的工作区改动，不使用 `git reset`、`git restore` 或 `git clean` 清理不属于本任务的内容。
- 开始修改前检查当前分支、HEAD、staged/unstaged/untracked 状态；不要用 reset/restore/clean、覆盖式生成或批量暂存处理归属不明的改动。测试写操作只进入专用隔离环境。
