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
- [ ] 在 `Data/Configurations/` 添加 `IEntityTypeConfiguration<T>`，用数据库约束保证唯一性、非空与外键引用，并为列表查询、数据范围过滤（如 `DepartmentIdSnapshot`、`ApplicantId`、`Status`）与稳定次级排序建立索引。
- [ ] 生成独立 EF Core 迁移：
  ```powershell
  dotnet ef migrations add Add<ModuleName> --project src/server/EnterpriseAdmin.Api
  ```
- [ ] 如涉及破坏性变更，按「先扩展兼容 → 回填验证 → 后清理」三步拆迁。

### 2.2 权限码与数据范围（Permission Codes & Data Scopes）
- [ ] 在 `Modules/Permissions/PermissionCatalog.cs` 中受控注册新权限码（格式 `<resource>.<action>`，如 `leaves.read`、`leaves.create`、`leaves.approve`、`leaves.export`），**禁止**由前端或字典动态造码。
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
- [ ] 导入任务仅允许创建本人草稿，实施批次 + 行级去重，确保 Worker 重启或重试不重复写入。
- [ ] 导出任务在执行时与下载时双重复核权限；CSV 必须转义表格公式注入字符；附件与结果文件走私有存储接口，不暴露公开 URL。

### 2.6 前端页面与交互（Pages & UI）
- [ ] 在 `src/web/src/api/` 补充与 OpenAPI 一致的 TypeScript 类型与接口方法，复用统一 API 客户端（自动携带同源 Cookie、`X-CSRF-TOKEN`、解析 `ProblemDetails`）。
- [ ] 在 `src/web/src/app/` 路由表与侧栏导航中通过代码静态注册路由与所需权限码（禁止数据库下发动态页面代码）。
- [ ] 页面目录置于 `src/web/src/features/<module>/`，覆盖：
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

## 3. 最小接入示例：新建「采购申请（PurchaseRequests）」模块

以下展示新增一个申请类模块的最小目录与代码骨架（复用现有 `IAuthorizationScopeService` 与 `IAuditWriter`，不重复造轮子）：

```text
src/server/EnterpriseAdmin.Api/Modules/Purchases/
├── Entities/
│   ├── PurchaseRequest.cs          # 实体：ApplicantId, DepartmentIdSnapshot, Amount(decimal), Status, RowVersion
│   └── PurchaseAction.cs           # 动作时间线：Action, ActorId, Reason, CreatedAtUtc
├── Dtos/
│   └── PurchaseDtos.cs             # 强类型请求/响应 DTO（金额为 string）
├── Services/
│   └── PurchaseService.cs          # 状态机校验 + 复用 IAuthorizationScopeService + 同事务写入 IAuditWriter
└── Controllers/
    └── PurchasesController.cs      # [Route("api/v1/purchases")] 控制器

src/web/src/features/purchases/
├── PurchaseListPage.tsx            # 列表页（复用 shared 格式化、StatusTag、PermissionGuard）
├── PurchaseFormModal.tsx           # 草稿创建/编辑弹窗
└── PurchaseDetailPage.tsx          # 详情、审批操作与时间线
```

### 权限注册示例（增量添加到 `PermissionCatalog.cs`）
```csharp
public static class PurchasePermissions
{
    public const string Read = "purchases.read";
    public const string Create = "purchases.create";
    public const string Approve = "purchases.approve";
    public const string Export = "purchases.export";
}
```

### 服务端范围过滤与审批复用示例
```csharp
// 1. 列表查询：先检权限（由 [RequirePermission("purchases.read")] 拦截 403），再按操作应用数据范围
var scope = await _scopeService.GetEffectiveScopeAsync(currentUserId, PurchasePermissions.Read, ct);
var query = _scopeService.ApplyScope(_db.PurchaseRequests.AsNoTracking(), scope, x => x.ApplicantId, x => x.DepartmentIdSnapshot);

// 2. 审批动作：独立计算 purchases.approve 范围，绝不复用 purchases.read 范围
var approveScope = await _scopeService.GetEffectiveScopeAsync(currentUserId, PurchasePermissions.Approve, ct);
var entity = await _scopeService.ApplyScope(_db.PurchaseRequests, approveScope, x => x.ApplicantId, x => x.DepartmentIdSnapshot)
    .FirstOrDefaultAsync(x => x.Id == id, ct);

if (entity is null) return NotFound(); // 超出审批范围统一返回 404
if (entity.ApplicantId == currentUserId) return Problem(statusCode: 403, code: "PURCHASE_SELF_APPROVAL_FORBIDDEN");
```

---

## 4. 实操参考样板：「资产台账（Assets）」模块

仓库已内置最小样板模块 **Assets（资产台账）**，用于验证新增业务模块**无需改动 Identity、数据范围核心、主布局或授权核心**，仅在规定位置注册即可完成接入（默认不在生产菜单中开启）。

### 4.1 新增文件清单
- 后端实体：`src/server/EnterpriseAdmin.Api/Modules/Assets/Entities/AssetItem.cs`
- 后端 DTO：`src/server/EnterpriseAdmin.Api/Modules/Assets/Dtos/AssetDtos.cs`
- 后端控制器：`src/server/EnterpriseAdmin.Api/Modules/Assets/Controllers/AssetsController.cs`（分页列表、详情、新建、编辑、停用；复用 `IAuthorizationScopeService`、`IAuditWriter`、`RowVersion` 并发与 `ApiException` ProblemDetails）
- 数据库迁移：`src/server/EnterpriseAdmin.Api/Migrations/*_AddAssetsModule.cs`
- 前端 API：`src/web/src/api/assets.ts`
- 前端页面：`src/web/src/features/assets/AssetListPage.tsx`
- 单元测试：`tests/EnterpriseAdmin.UnitTests/AssetsModuleTests.cs`（覆盖缺权限 403、跨部门读允许/跨部门改 404、乐观并发 409、停用与同事务审计、默认不在生产菜单开启）

### 4.2 规定注册点（共 4 处，不改平台核心）
1. **权限目录**：`src/server/EnterpriseAdmin.Api/Modules/Permissions/PermissionCatalog.cs` 注册 `assets.read`、`assets.manage`。
2. **模块清单**：`src/server/EnterpriseAdmin.Api/Modules/ModuleManifest.cs` 在 `ModuleCatalog.All` 注册 `"assets"` 模块及默认菜单/按钮（样板设置 `EnabledInProductionMenuByDefault: false`）。
3. **DbContext**：`src/server/EnterpriseAdmin.Api/Data/AppDbContext.cs` 注册 `DbSet<AssetItem> Assets` 与表约束。
4. **前端路由与组件注册表**：`src/web/src/app/routes.tsx` 在 `REGISTERED_COMPONENT_KEYS` 与 `<Routes>` 中注册 `AssetListPage` 与 `/assets`。

### 4.3 迁移、契约生成与验证命令
```powershell
# 1. 生成迁移并检查无遗漏模型变更
dotnet ef migrations add Add<ModuleName> --project src/server/EnterpriseAdmin.Api --configuration Release
dotnet ef migrations has-pending-model-changes --project src/server/EnterpriseAdmin.Api -c AppDbContext --configuration Release

# 2. 运行全量单元测试（自动执行 ModuleManifestValidator 跨端校验 + 权限/范围/并发测试）
dotnet test -c Release tests/EnterpriseAdmin.UnitTests/EnterpriseAdmin.UnitTests.csproj --no-restore

# 3. 实时 OpenAPI 契约生成与前端类型检查（启动 API 后）
npm --prefix src/web run api:generate -- http://127.0.0.1:5000/openapi/v1.json
npm --prefix src/web run typecheck
```
