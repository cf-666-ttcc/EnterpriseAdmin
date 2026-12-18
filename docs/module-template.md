# 新业务模块接入清单与模板（Module Onboarding Template）

本文档为向企业级后台管理框架新增业务模块（以「请假申请 / 采购申请」等申请类模块为例）提供标准化接入清单与最小接入规范。新增模块必须复用现有公共管线、认证与数据范围授权引擎，**禁止复制粘贴独立的权限校验逻辑或跨模块直接写表**。

---

## 1. 接入前架构检查

- [ ] 确认模块边界：是否属于单企业内部管理模块？写入归属是否完全在模块内部？
- [ ] 确认不跨模块直接写表：如需引用部门或用户信息，通过只读查询或领域服务接口获取，并在提交等关键节点做部门快照（如 `DepartmentIdSnapshot`）。
- [ ] 确认状态机与并发策略：明确哪些状态可编辑、哪些为终态（不可随意修改）；存在并发写入的实体必须增加 `RowVersion` 乐观并发令牌。
- [ ] 确认数据生命周期：逐个定义对象是否可停用、可归档、不可物理删除。

---

## 2. 完整接入清单（9 项必检）

### 2.1 数据库与迁移（Tables & Migrations）
- [ ] 在 `src/server/EnterpriseAdmin.Api/Modules/<ModuleName>/Entities/` 定义实体，统一包含：
  - 主键 `Id`（`Guid`）、`CreatedAtUtc`、`CreatedBy`、`UpdatedAtUtc`、`UpdatedBy`；
  - 并发实体包含 `RowVersion`（PostgreSQL `xmin` 或显式 `int`/`byte[]` 版本号）；
  - 金额字段使用 `decimal` + PostgreSQL `numeric(18,2)`；
  - 时间字段统一 UTC。
- [ ] 在模块的 `Persistence/` 添加 `IEntityTypeConfiguration<T>`，用数据库约束保证唯一性、非空与外键引用，并为列表查询、数据范围过滤（如 `DepartmentIdSnapshot`、`ApplicantId`、`Status`）与稳定次级排序建立索引。
- [ ] 生成独立 EF Core 迁移：
  ```powershell
  dotnet ef migrations add Add<ModuleName> --project src/server/EnterpriseAdmin.Api
  ```
- [ ] 如涉及破坏性变更，按「先扩展兼容 → 回填验证 → 后清理」三步拆迁。

### 2.2 权限码与数据范围（Permission Codes & Data Scopes）
- [ ] 在模块入口 `<ModuleName>Module.cs` 的 `Manifest.Permissions` 声明权限定义（格式 `<resource>.<action>`，如 `leaves.read`、`leaves.create`、`leaves.approve`、`leaves.export`），**禁止**由前端或字典动态造码。
- [ ] 明确每个权限码支持的数据范围（`Self` / `Department` / `SpecificDepartments` / `Company`），并在 `docs/permissions.md` 补充完整矩阵行。
- [ ] 列表、详情、统计、导出、附件下载统一调用公共授权服务（如 `IAuthorizationScopeService`）：
  1. 先校验操作权限码（缺失 → `403`）；
  2. 再针对当前操作计算范围并在 `IQueryable` 层前置过滤（超范围单对象 → `404`）；
  3. 复合操作（如导出）取 `read` 与 `export` 范围交集；
  4. 审批类操作显式禁止自审（`403` + 稳定错误码）。

### 2.3 后端 API 契约（APIs）
- [ ] 控制器路由统一前缀 `/api/v1/<resources>`，返回强类型 DTO（严禁直接返回 EF 实体）。
- [ ] 遵循统一响应契约：
  - 普通查询 `200`；分页 `{ items, page, pageSize, total }`（默认 20，最大 100）；
  - 排序使用字段白名单 + 稳定次级排序（如 `Id`）；
  - 创建返回 `201` + `Location`；异步任务返回 `202` + `jobId` + 状态查询地址；无体成功返回 `204`；
  - 错误统一走 `application/problem+json` + 稳定业务 `code`（如 `<MODULE>_VERSION_CONFLICT`），前端禁止匹配中文文案。
- [ ] 写操作绑定请求取消令牌 `CancellationToken` 并透传给 EF Core 与外部存储；高风险写操作启用版本检查或显式幂等键（按操作者与操作隔离）。
- [ ] 金额在 JSON DTO 中序列化为十进制字符串。
- [ ] 验证 `/openapi/v1.json` 正确输出新端点、枚举与错误响应。

### 2.4 审计日志（Audit）
- [ ] 明确模块必记审计事件（创建/提交/审批/驳回/撤回/导出/状态变更）。
- [ ] 成功业务审计与业务数据修改在**同一数据库事务**中提交，确保事务回滚不留下成功审计。
- [ ] 拒绝与失败事件（如越权审批、自审拦截）通过独立于业务回滚的审计通道记录。
- [ ] 变更明细严格走字段允许清单，过滤任何凭据与敏感个人信息。

### 2.5 异步任务与私有文件（Async Jobs & Files，如适用）
- [ ] 耗时导出/批量导入统一接入 PostgreSQL 持久化任务队列，接口返回 `202` + `jobId`。
- [ ] 按业务定义导入写入方和幂等规则。费用导入仅允许创建本人草稿，岗位导入调用 Organization 的契约整批新增。验证 Worker 重试不会重复写入。
- [ ] 导出任务在执行时与下载时双重复核权限；CSV 必须转义表格公式注入字符；附件与结果文件走私有存储接口，不暴露公开 URL。

### 2.6 前端页面与交互（Pages & UI）
- [ ] 在 `src/web/src/features/<module>/` 按统一子目录分类补充 `types/index.ts`、`api/index.ts`、`api/queryKeys.ts` 与 `constants/buttonCodes.ts`，对照 OpenAPI 检查类型与接口方法，复用统一 API 客户端（自动携带同源 Cookie、`X-CSRF-TOKEN`、解析 `ProblemDetails`）。
- [ ] 在功能的 `routes.ts` 声明路径、组件键、所需权限和惰性导入。在 `app/router/features.ts`（或 `features.core.ts` / `features.full.ts`）引入该声明。侧栏读取已授权的数据库菜单。
- [ ] 页面与局部组件分别置于 `src/web/src/features/<module>/pages/` 与 `components/`，覆盖：
  - 列表页（URL 同步筛选/分页、空态/加载态/错误态、状态标签图标+文案非纯颜色表达）；
  - 创建/编辑表单（`400 errors` 字段映射、无自动重试非幂等写操作）；
  - 详情与时间线页（操作按钮按权限与状态动态控制，危险操作二次确认，`409` 提示刷新）；
  - 统一使用 `shared/` 中的金额与时区格式化工具，验证桌面与 iPad 横屏布局。

### 2.7 自动化测试（Tests）
- [ ] **单元测试**（`tests/EnterpriseAdmin.UnitTests/`）：状态机合法与非法流转、禁止自审、金额/边界校验、权限与数据范围组合（含「全公司查看 + 本部门审批」交叉隔离）。
- [ ] **集成测试**（`tests/EnterpriseAdmin.IntegrationTests/`）：真实 PostgreSQL 迁移、范围过滤与 `total` 计数隔离、双人并发审批 `409`、同事务审计写入、下载撤权拦截。
- [ ] **E2E 测试**（`tests/e2e/`）：至少一条完整正向主链路 + 一条跨部门隔离/无权访问反向路径。

### 2.8 可观测性与配额（Monitoring & Quotas）
- [ ] 确认端点已纳入统一请求日志（方法、路由模板、状态码、耗时、`traceId`，不含请求体与敏感头）与延迟/错误率指标，**不**在指标标签中放入 `userId` 等高基数字段。
- [ ] 若包含异步任务或导出，配置导入行数上限、导出体量上限、文件大小上限，并纳入任务失败率与队列积压告警。

### 2.9 文档同步（Documentation）
- [ ] 更新 `docs/permissions.md`（权限码、接口矩阵、敏感字段与保留说明）。
- [ ] 更新 `docs/implementation-plan.md` 与 `README.md`（如新增环境变量或种子数据）。

---

## 3. 从现有模块开始

资产台账适合参考 CRUD、数据范围和并发控制。费用模块展示审批、通知、导入与导出。两者共享同一个 API、数据库上下文和迁移历史。每次接入新模块，只需在下表两处汇总清单。业务实现、对应测试、文档和必要的迁移仍由模块负责。

| 组合入口 | 登记内容 | 现有示例 |
| --- | --- | --- |
| `src/server/EnterpriseAdmin.Api/Modules/ModuleManifest.cs` | 在 `ModuleCatalog.All` 引入静态声明 | `AssetsModule.Manifest`、`ExpensesModule.Manifest` |
| `src/web/src/app/router/features.ts` | 在 `features` 引入功能声明 | `assetsFeature`、`expensesFeature` |

### 3.1 后端模块

1. 在 `Modules/<ModuleName>/` 编写入口。参考 `Assets/AssetsModule.cs`，定义常量和 `PermissionDefinition`，菜单和按钮引用同一常量。`PermissionCatalog` 由清单派生，重复权限或未知菜单权限将阻止启动。
2. 按需在 `RegisterServices` 注册服务及配置，在 `ConfigureModel` 调用 `ApplyConfiguration`。实体可从 `db.Set<TEntity>()` 查询。用 `Data/Migrations/` 下的统一快照检查模型。只搬映射时不生成迁移。
3. 列表和详情参照 `Expenses/Services/ExpenseQueries.cs`，独立计算每项操作的数据范围。审批与写入参照 `ExpenseService.cs`。调用 `IAuditWriter.Stage` 和 `IInbox.Stage` 暂存审计和通知，由业务用例一起提交。
4. 使用 `AddOptions<T>().BindConfiguration(...)` 绑定模块自己的配置节。可在线修改的非敏感参数通过 DI 注册 `SettingDefinition`，包含键、默认值、类型、说明和校验函数。示例见 `Jobs/Configuration/ExportsOptions.cs` 和 `Jobs/JobsModule.cs`。对运行时参数使用 `SystemSettingValidator.GetValueAsync`，管理页用同一份定义计算显示值。
5. 明确初始菜单和角色策略。`EnabledInProductionMenuByDefault` 只决定是否参加生产初始化。资产及其按钮默认为关闭。修改内置角色的默认授权时，单独审阅 `ProductionMenuInitializer`、种子和引导逻辑。先用 `--init-menus --preview` 查看差异。

### 3.2 后台任务

以采购导出为例，在业务模块内实现 `IJobHandler` 与 `IJobResultAccess`，在模块的 `RegisterServices` 中调用 `services.AddJobHandler<PurchaseExportHandler>(PurchaseExportHandler.JobType)`。

- 业务端点负责校验请求和权限，通过 `JobQueue.EnqueueAsync` 入队。可选去重键按所有者与任务类型隔离。旧批次优先返回时使用 `FindExistingAsync`。
- `ExecuteAsync` 按当前授权计算范围并暂存业务数据、成功审计与必要的快照。导出返回 `JobFile` 和定位到开头、可获取长度的流。无结果文件的处理器返回 `null`。普通处理器不自行提交数据库变更。
- `JobWorkerService` 调度轮询与清理，`JobProcessor` 领取租约、保存结果文件、提交任务终态并处理重试。确定无法重试的错误使用 `PermanentJobException`。任务名称和 JSON 是已持久化的契约。
- `AuthorizeRetryAsync` 复核手动重试权限。生成文件的处理器还要实现 `IJobResultAccess.EvaluateDownloadsAsync`，按同一用户和任务类型批量复核当前权限及每条历史范围，返回以任务 ID 为键的 `JobResultDecision`。整组权限撤销返回 403，单条拒绝在对应项中提供 `Denial`。实际下载通过 `AuthorizeDownloadAsync` 再次复核，成功后使用 `ActorName` 写审计。未注册类型及缺少访问策略的结果不会发布。
- Worker 在落盘前用独立作用域登记 `Staging` 结果，`RelatedResourceId` 保存任务 ID 和本次租约版本。文件写入和发布持有该行锁，任务成功时一起切换为 `Active` 并只保留任务 ID。清理程序回收失效尝试的专属文件及临时文件，保留有效租约、正式结果和仍被引用的文件。

可恢复任务需要明确的数据库提交点。处理器负责调用业务服务。`PositionImportService.CommitAsync` 在同一事务提交岗位、批次完成时间、逐行结果映射、文件引用释放和成功审计。租约接管时若已提交，按 `WrittenJson` 重建结果。`DeliveryService.DeliverAsync` 每批最多投递 100 人，锁定公告复核撤回状态，将站内通知与送达标记一起提交。接管后仅处理未送达的冻结收件人。两类任务均由 `JobProcessor` 记录最终状态。普通任务仍随任务完成一起提交。

- 文件用途通过 DI 注册 `FilePurpose`，由模块确定扩展名、暂存时间和本人通用下载能力。业务用例在自己的事务中通过 `IFileReferences` 认领、释放或核对精确资源引用。未知用途默认拒绝。失败源文件的保留策略由业务模块注册 `FailedSourceRetention`。任务结果只走任务下载入口。
- 通知通过 System 的 `IInbox` 暂存和标记已读。提供回执的模块注册 `INotificationReceipts`，声明待确认及需保留的通知。System 负责通知查询和清理，无扩展时普通收件箱仍可工作。共用的审计元数据键 `jobId` 由 Jobs 注册。

### 3.3 前端功能

采购场景只需在功能目录声明页面和任务显示名称。下面是示例，采购功能未随本项目交付。

```ts
import { page } from '@/app/router/featureRoute';

export const purchasesFeature = {
  routes: [
    page('/purchases', 'PurchaseListPage', 'purchases.read', () => import('./pages/PurchaseListPage')),
  ],
  jobLabels: { PurchaseExport: '采购申请导出' },
};
```

组件键对应页面具名导出，权限为 `null` 表示无额外回退权限要求。已配置的数据库菜单继续由 `MenuRouteGuard` 校验。隐藏详情页也需要声明路由。公共的 `api/client.ts` 负责 JSON 序列化与 CSRF，请传入对象。新增 DTO 可在功能目录添加类型断言，复用 `api/openapi.generated.ts`。

### 3.4 在仓库根目录复验

先还原 .NET 工具、项目和前端依赖。单元测试把已验证的菜单和任务类型导出到测试输出目录中的 `module-contract.json`。后续检查需要使用同一构建配置。

```powershell
dotnet test tests/EnterpriseAdmin.UnitTests/EnterpriseAdmin.UnitTests.csproj --configuration Release --no-restore --verbosity minimal
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet ef migrations has-pending-model-changes --project src/server/EnterpriseAdmin.Api --context AppDbContext --configuration Release --no-build
npm --prefix src/web run check:modules -- Release
npm --prefix src/web run typecheck
npm --prefix src/web run lint
npm --prefix src/web run build
```

`check:modules` 用 Vite 加载实际页面，逐项核对路径、组件键、权限与任务名称，并检查静态路由和参数路由的匹配优先级。接口变更另按 CI 的实时 OpenAPI 步骤更新契约。数据库测试及浏览器测试使用专用测试库，详见 README。

## 跨模块 Contracts

- 模块对外事件与调用接口放在 `Modules/<Module>/Contracts/`。事件使用不可变 record 和带版本号的稳定名称，载荷只包含处理所需的标识与快照。消费方通过 DI 注册处理器，禁止直接引用其他业务模块的 Controller、实体或写入服务。
- Controller 负责路由、权限声明与 HTTP 响应。Service 负责操作范围和事务，Query 负责只读投影。编辑端回传上一次读取的字符串 rowVersion，收到 409 后刷新。
- 实体、领域、服务和持久化层不得依赖 MVC，DTO 不得依赖 EF Core。新增业务模块应扩充 ArchitectureTests 中的模块隔离用例。CI 随单元测试执行这些规则。
- 在 ModuleManifest 声明内置角色菜单。菜单控制展示，PermissionCatalog 决定授权，范围校验仍须落在操作层。
