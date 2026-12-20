# EnterpriseAdmin 后端分层架构设计

**状态：** 目标设计，按模块渐进落地
**范围：** `src/server/EnterpriseAdmin.Api` 后端
**架构决策：** 保持模块化单体；先收紧逻辑分层和模块边界，不拆微服务，也不立即拆多个项目。

## 1. 设计结论

当前后端已经有不错的业务模块骨架，但模块内部的应用逻辑、EF Core 数据访问和 HTTP 入口仍有交叉。推荐把它演进为**分层模块化单体（Layered Modular Monolith）**：部署与数据库先维持现状，在每个业务模块内明确 API、Application、Domain、Infrastructure 的职责，并用架构测试守住依赖方向。

逻辑依赖方向如下：

```mermaid
flowchart TB
    Host[Host / Composition Root<br/>Program.cs、模块注册、Middleware]
    Api[Presentation / API<br/>Controllers、HTTP DTO、绑定与响应]
    App[Application / Use Cases<br/>Commands、Queries、Handlers、编排]
    Domain[Domain / 业务模型<br/>Entities、业务规则、状态转换]
    Infra[Infrastructure / Adapters<br/>EF Core、文件、缓存、CAP、Hangfire]
    Api --> App
    App --> Domain
    Infra --> App
    Infra --> Domain
    Host --> Api
    Host --> Infra
```

图中依赖表达的是代码引用方向：Application 依赖自己的 Domain 和稳定的端口接口；Infrastructure 实现这些接口；Host 负责把 API、模块和基础设施组合起来。Application 不直接引用 Infrastructure 实现。

## 2. 当前架构评估

### 已有基础

- 后端由一个 `EnterpriseAdmin.Api` ASP.NET Core 项目承载，业务代码集中在 `Modules/<ModuleName>`，是编译期组合的模块化单体。
- 多数模块已有 `Controllers`、`Dtos`、`Entities`、`Persistence`、`Services` 等目录；Organization、Expenses 等模块还区分了 `Domain`、`Contracts` 或 `Validators`。
- `ModuleManifest` 集中声明模块权限、菜单、依赖、作业类型等纯业务元数据；`ModuleRegistrationCatalog` 集中负责各模块的 DI 服务注册与 EF 模型配置；`ModuleCatalog` 在启动时组合模块并验证清单。它是静态模块注册机制，不是运行时插件系统。
- 模块间已有一些显式契约，例如 Organization 的 `IPositionOperations`、Jobs 的 `IFileReferences`，也使用 CAP 集成事件处理异步业务联动。
- `ArchitectureTests` 已对部分命名空间依赖、控制器 EF 依赖和受控数据范围做约束。近期修改还在持续把服务中的查询和命令拆开。
- System 设置目录、设置组与历史读取分别通过 Application-owned query result 和本模块 Persistence reader 实现；`SystemSettingsService` 保留授权、分页归一及组写入/恢复事务，HTTP DTO 映射由 Controller 负责。
- Organization 用户命令按职责由 `UserLifecycleService`、`UserRoleAssignmentService`、`UserCredentialService` 处理；`UserWriteService` 负责批次预览/确认并复用生命周期 apply helper。Identity 规则由模块内 `UserIdentityPolicy` 共享，用户 summary 映射由 `UserSummaryMapper` 共享。
- `Common` 已承载日志/异常、中间件、缓存、实时通信、集成事件和可观测性等平台能力；`ServiceCollectionExtensions` 是主要的宿主注册入口。

### 主要边界问题

1. **API 项目同时承担所有层。** Controllers、业务服务、EF 配置、数据库迁移、外部集成实现都在同一个 Web 项目中；目录分层没有程序集级别的编译约束。
2. **应用服务直接依赖共享 `AppDbContext`。** 这对当前单体和跨实体事务有实用价值，但也让用例与 EF Core 耦合，并使模块只能靠约定维护数据所有权。
3. **Controller 已收敛为纯 Presentation 适配层（持续守卫）。** `ArchitectureTests` 已全面禁止 `Modules.*.Controllers` 依赖 `EnterpriseAdmin.Api.Data` 与 `Microsoft.EntityFrameworkCore`；Auth、Audit、Permissions、Jobs、System 等入口已迁入 `Application` / 用例服务，后续新增接口须严格遵守此约束。
4. **Application 与 Domain 仍在渐进拆分。** 部分模块已有独立的 `Application` / `Domain` / `Commands` / `Queries`，System 设置读路径已有 query/reader 边界，但其他模块中 `Services` 仍可能同时包含编排与持久化细节。
5. **模块元数据与基础设施注册已完成初步解耦。** `ModuleManifest` 已收敛为纯业务元数据，DI 与 EF 模型注册已迁移至 `ModuleRegistrationCatalog`（保留编译期静态组合）。
6. **跨模块声明和真实代码引用需要共同治理。** Manifest 的 `Dependencies` 与部分架构测试已提供基础，但共享 `AppDbContext` 仍允许一个模块直接读取或修改其他模块的 DbSet。
7. **账号模型与 Identity 框架有直接耦合。** Organization 的 `ApplicationUser` 继承 ASP.NET Core Identity 类型；这是当前认证与 EF 集成的一部分，后续若扩展领域模型，应避免让更多业务规则依赖 Identity 实现类型。

## 3. 目标层与职责

| 层 | 本项目中的职责 | 允许依赖 | 不应承担 |
|---|---|---|---|
| Host / Composition Root | `Program.cs`、HTTP pipeline、模块发现与组合、宿主配置 | API、模块注册入口、Infrastructure | 业务规则、业务查询 |
| Presentation / API | Controllers、路由/Query/Body 绑定、认证授权元数据、HTTP 状态码和响应映射 | 本模块 Application；公共 API 契约 | `AppDbContext`、EF 查询、事务协调和业务流程 |
| Application / Use Cases | 命令/查询用例、权限与数据范围编排、事务边界、调用模块端口、结果映射 | 本模块 Domain、应用端口、其他模块公开 Contracts | Controller/HttpContext、EF Core 实现、Hangfire/CAP 具体 API |
| Domain | 实体、值对象、状态机、领域规则、纯业务策略与领域事件 | BCL、稳定的领域类型 | EF Core、ASP.NET Core、存储/队列/缓存 SDK |
| Infrastructure / Adapters | `AppDbContext`、EF 映射、文件/缓存/实时通信/消息队列/定时任务适配器 | Application 端口、Domain、第三方 SDK | 直接决定 HTTP 契约或替代用例层执行业务流程 |

`Common` 不作为新的“万能层”。只放多个模块确实共享且不属于单一业务域的技术契约/平台能力；业务归属明确的代码应留在其模块中。`Audit`、`Jobs`、`System` 等已经有自己的业务模块，不应因为它们提供共享能力就把全部实现搬入 `Common`。

## 4. 建议的模块内部结构

保留现有 `Modules/<Name>` 作为业务边界，逐步将职责明确的文件归位。目录名可以分批演进，不要求一次性全量改名：

```text
Modules/<Name>/
  Api/                 # Controllers、HTTP 请求/响应 DTO
  Application/         # Commands、Queries、Handlers、应用接口、用例验证
  Domain/              # Entities、值对象、规则、状态机、领域事件
  Infrastructure/      # EF 映射、外部服务适配器、模块内持久化实现
  Jobs/                # 后台任务入口/适配器；实际用例调用 Application
  Contracts/           # 仅当其他模块需要调用时，放稳定的公开契约
  ModuleRegistration.cs # 本模块的 DI 与基础设施注册入口
```

映射到当前代码时：

- `Controllers` 保留 HTTP 适配职责；`Dtos` 按用途分为 HTTP DTO 与 Application 的 Command/Query。不要为了目录整齐改变 JSON 字段、Query 参数名或 OpenAPI。
- 现有 `Services` 按用例逐步拆成 `Commands`、`Queries` 或清晰命名的 Handler/Service。一个模块可以继续使用普通类，不要求引入 MediatR/CQRS 框架。
- `Entities` 和真正的业务策略归入 `Domain`；只做请求字段校验的 Validator 属于 API/Application 边界，不要让 Domain 引用 FluentValidation 或 ASP.NET 验证设施。
- `Persistence` 中的实体配置归入 `Infrastructure`；`Jobs` 中 Hangfire/CAP 调度入口属于 Infrastructure 适配器，调用对应模块的 Application 用例。
- 只有跨模块稳定使用的类型放入 `Contracts`。公开业务 DTO/接口应小而稳定，不暴露另一个模块的实体、EF 查询或具体 Service。

短期仍可将这些目录编译在 `EnterpriseAdmin.Api` 中；分目录、改 namespace 和拆项目是不同阶段，不必绑定在一次重构中。

## 5. 模块与基础设施边界

### 模块内依赖

模块内部遵循 `Api -> Application -> Domain`。Infrastructure 实现 Application 定义的持久化或外部服务端口；组合根将实现注入到用例中。Domain 不应通过属性、基类或方法签名泄露 EF/MVC/Hangfire 类型。

### 模块间依赖

- 调用方只能引用被调用模块明确公开的 `Contracts`，不能引用对方的 Controller、内部 Service、Persistence 类型或 Domain 实体。
- 模块依赖方向应同时写在 Manifest 的 `Dependencies` 和架构测试中；Manifest 元数据本身不够阻止编译引用。
- 同进程且需要立即返回结果的调用使用窄接口，例如 `IPositionOperations`；异步、可重试或解耦的通知使用已有集成事件模式。
- 不通过跨模块 `AppDbContext` DbSet 访问来绕过契约。若业务流程确实跨模块，放在一个明确的 Application 编排用例中。

### 数据与事务

阶段一继续使用单个 PostgreSQL 数据库与 `AppDbContext`，兼容 Identity、现有 Full/Framework 迁移集以及需要原子提交的工作流。EF 实体配置由对应模块负责，迁移继续由宿主的共享上下文集中维护；由用例定义保存/事务边界。

不为所有实体添加通用 Repository。EF Core 已提供工作单元和查询组合能力；只在需要隔离技术细节、稳定跨模块接口或替换外部数据源时，为具体用例定义有语义的端口。查询应保留投影、`AsNoTracking`、取消令牌、稳定排序和分页上限。

对于“数据库写入 + 发布事件”，保持当前 CAP/outbox 的原子语义。逐步避免让 Application 公共接口直接收取 `AppDbContext`；可为这类用例定义应用级事务/事件发布端口，并由 EF/CAP 适配器实现。此项必须在现有事务、重试和 Outbox 集成测试保护下迁移。

### 模块清单与基础设施注册

继续使用编译期模块目录与纯元数据 `ModuleManifest`（权限、菜单、依赖、版本与可选模块等业务元数据），由 `ModuleRegistrationCatalog` 静态调用各模块的 `RegisterServices` 与 `ConfigureModel` 入口。此举不引入动态程序集扫描或运行时加载。

## 6. 目标规则与质量门禁

架构测试按真实程序集或类型依赖进行，逐步补齐以下约束：

1. Domain 不依赖 ASP.NET Core、EF Core、Hangfire、CAP、`EnterpriseAdmin.Api` 的其他层。
2. Application 不依赖 Controller、`HttpContext`、EF Core、`AppDbContext` 或第三方基础设施 SDK。
3. Controller 不依赖 EF Core、不执行 `SaveChangesAsync`；HTTP 绑定和响应转换留在 Presentation。
4. Infrastructure 可以依赖应用端口和领域类型，但 Application/Domain 不依赖 Infrastructure。
5. 跨模块引用只允许目标模块公开的 Contracts，并且调用方关系与 Manifest 声明一致。
6. 受控数据集的所有查询继续在 SQL 执行前应用用户/部门范围；为允许全局读取的用例保留显式、可审查的例外。

当前 `ArchitectureTests` 已检查 Application 跨模块只引用 `Contracts`，并禁止 Domain 引用其他模块；Auth 的四条历史依赖按文件和 namespace 精确登记，新增依赖会触发失败。前端跨 feature 的对应门禁见 `src/web/scripts/check-feature-boundaries.mjs`。

现有文本扫描可作为过渡检查；新规则优先使用架构库的类型依赖分析或 Roslyn 语法分析，避免通过脆弱的源码子串判断是否调用 EF 或是否应用数据范围。

## 7. 渐进实施顺序

### 阶段 A：稳住现有分层

- 以当前工作区和已有维护性计划为基线，不覆盖已有未提交改动。
- 补齐 API->Application、Application->Domain/Ports、Infrastructure->Application 的架构测试。
- 将 Auth、Audit、Permissions、Jobs、System 中 Controller 直接访问 EF 的端点逐个归入应用用例；每次迁移保持路由、状态码、权限、数据范围、审计和事务语义。

### 阶段 B：模块内拆分应用用例

- 延续当前 Command/Query 拆分，将同时包含读写流程的大服务按稳定用例拆分。
- 优先选择有清楚边界和行为测试的模块；保留跨实体事务协调在 Application 层。
- 不按文件行数机械拆类；只有当用例、生命周期或变化原因可以独立说明时才拆分。

### 阶段 C：收敛模块边界

- 为每个跨模块依赖登记公开 Contract，并将 Manifest 依赖和架构测试对齐。
- 审核共享 `AppDbContext` 的跨模块访问，先迁移真正的跨域读写，再根据实际需要引入窄查询/操作端口。
- 拆分纯模块元数据与 DI/EF 注册，继续静态编译组合。

### 阶段 D：按实际收益决定程序集拆分

只有当团队并行开发、独立发布或边界错误频繁需要更强编译隔离时，再考虑分成 Host、BuildingBlocks.Contracts、业务模块 Application/Domain/Infrastructure 项目。拆分前需验证 Identity 表映射、共享事务、Full/Framework 双迁移集、可选模块裁剪和模块集成测试；不能把“多项目”当作分层本身。

## 8. 验收与验证

- 每一阶段都通过 Full 与 Framework 两套构建和单元测试。
- 涉及 PostgreSQL、迁移、事务或 Outbox 的阶段，在专用 PostgreSQL 测试环境运行集成测试；跳过的测试不算通过。
- 变更 API 边界时对照维护的 OpenAPI/路由契约；数据库模型变更时检查双迁移集和 `has-pending-model-changes`。
- 代表性验证命令（仓库根目录）：

```powershell
dotnet build EnterpriseAdmin.slnx --configuration Release -p:IncludeExampleModules=true -p:MigrationSet=Full
dotnet test tests/EnterpriseAdmin.UnitTests/EnterpriseAdmin.UnitTests.csproj --configuration Release -p:IncludeExampleModules=true
dotnet build EnterpriseAdmin.slnx --configuration Release -p:IncludeExampleModules=false -p:MigrationSet=Framework
dotnet test tests/EnterpriseAdmin.UnitTests/EnterpriseAdmin.UnitTests.csproj --configuration Release -p:IncludeExampleModules=false
dotnet test tests/EnterpriseAdmin.IntegrationTests/EnterpriseAdmin.IntegrationTests.csproj --configuration Release -p:IncludeExampleModules=true
```

## 9. 不纳入本设计的事项

- 不拆微服务、不要求立即新增 `.csproj`，不改变部署拓扑。
- 不引入通用 Repository、Mediator/CQRS 框架或统一成功响应封套。
- 不改变现有 API 契约、权限和数据范围规则，不为分层新增数据库迁移。
- 不以抽象为目标隔离所有 EF 查询；先明确依赖边界，再针对真实变化点加端口。
