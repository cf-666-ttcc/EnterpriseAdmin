# F13 模块脚手架与契约接入指南（开发期工具）

本文档说明 EnterpriseAdmin 的 **F13 单实体 CRUD 模块脚手架 CLI**（`scripts/scaffold-module.mjs`）及其本机网页界面（`scripts/scaffold-web/server.mjs`）的使用方式、安全与预检规则、人工注册步骤以及按构建组合更新 OpenAPI / 前端类型的标准流程。

> **定位与边界**：本工具仅面向本地开发与维护者，用于生成**单实体基础 CRUD 模块骨架**。它**不是**低代码平台，不执行动态脚本，不向生产镜像/运行时引入任何写源码端点、菜单或第三方运行依赖（`deploy/Dockerfile` 仅打包 `src/web` 静态产物与 `src/server/EnterpriseAdmin.Api`）。

---

## 1. 开发命令与参数说明

入口脚本：`scripts/scaffold-module.mjs`（纯 Node.js ESM，零外部运行依赖，沿用 `src/web/scripts/*.mjs` 开发脚本风格）。网页界面是独立的本机开发工具，不属于 React 管理后台或生产运行时；服务只监听 `127.0.0.1`，并把网页请求转交给同一 CLI。

### 1.1 本机网页界面

```powershell
node scripts/scaffold-web/server.mjs
```

在终端显示的本机地址（默认 `http://127.0.0.1:4179`）打开页面，填写模块、实体和字段后先预览；通过预检后，再点击“确认生成文件”并接受浏览器确认框才会写入。目标工作区默认为仓库根目录，也可改成隔离目录。按 `Ctrl+C` 停止服务；如需更换端口，可设置 `SCAFFOLD_WEB_PORT`。网页与 CLI 共用校验、模板和排他写入逻辑，预览不写盘；生成不会覆盖已有文件，不连接数据库，也不执行迁移。

### 1.2 子命令

| 子命令 | 行为 | 是否写盘 |
| :--- | :--- | :--- |
| `preview`（默认） | 校验描述文件与目标工作区预检，输出拟新建文件清单、权限/菜单清单、共享文件接入补丁预览及契约入口 | **否** |
| `validate` | 仅执行描述文件规则与目标工作区冲突/路径/符号链接预检 | **否** |
| `generate` | 默认仍为**预览**；**仅当显式传入 `--apply`** 时才在整批预检全部通过后落盘 | 仅 `--apply` 时写盘 |

### 1.3 常用参数

| 参数 | 说明 |
| :--- | :--- |
| `--spec <file>` | 必填。带版本号的本地模块描述 JSON 文件路径。 |
| `--target <dir>` | 目标工作区目录，默认当前目录 `.`。所有写入严格限制在该规范化目录内。 |
| `--template-version <ver>` | 模板版本（默认读取 `spec.templateVersion` 或 `1.0.0`）。当前支持：`1.0.0`。 |
| `--module <key>` | 可选，覆盖 `module.key`。 |
| `--entity <PascalName>` | 可选，覆盖 `entity.name`。 |
| `--apply` | 仅配合 `generate` 使用，显式确认落盘写入。 |
| `--show-patches` | 在文本预览中展开每个共享文件的统一补丁预览（不修改共享文件）。 |
| `--json` | 输出确定性 JSON 报告（适合脚本/CI 检视）。 |
| `--list-templates` / `--list-field-types` | 列出支持的模板版本或有限字段类型集合。 |

### 1.4 参数示例

```powershell
# 1) 默认预览（不写盘），并展开共享文件补丁预览
node scripts/scaffold-module.mjs preview --spec docs/examples/scaffold-sample.spec.json --show-patches

# 2) 仅校验输入与目标工作区预检（不写盘）
node scripts/scaffold-module.mjs validate --spec docs/examples/scaffold-sample.spec.json --target .

# 3) 输出确定性 JSON 预览清单（不写盘）
node scripts/scaffold-module.mjs preview --spec docs/examples/scaffold-sample.spec.json --json

# 4) 明确应用落盘到指定隔离目录（仅新建文件，绝不自动改共享文件）
node scripts/scaffold-module.mjs generate --spec docs/examples/scaffold-sample.spec.json --target ./path/to/isolated-workspace --apply
```

---

## 2. 描述文件格式与支持的有限字段类型

当前模板版本 `1.0.0` 仅支持模板能可靠端到端处理的有限字段类型集合（拒绝 `json`、`file`、`enum`、`relation`、`array`、`script` 等超出单实体 CRUD 范围的类型）：

| `type` | C# 实体类型 | C# DTO / JSON 类型 | PostgreSQL 映射 | 前端表单与展示 | 支持属性 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `string` | `string` | `string` | `varchar(maxLength)` | `Input` | `maxLength` (1–2000)、`searchable`、`sortable`、`unique` |
| `text` | `string` | `string` | `varchar(maxLength)` | `Input.TextArea` | `maxLength` (1–4000)、`searchable`（列表默认隐藏） |
| `int` | `int` | `int` | `integer` | `InputNumber` (`precision=0`) | `min`、`max`、`sortable`、`unique` |
| `decimal` | `decimal` | `string`（两位十进制字符串，沿用仓库金额约定） | `numeric(18,2)` | `Input` + 服务端 `InvariantCulture` 解析校验 | `min`、`max`、`sortable` |
| `bool` | `bool` | `bool` | `boolean` | `Switch` + 图标/文案双表达 `Tag` | `required`、`editable`、`showInList` |
| `date` | `DateOnly` | `DateOnly` (`YYYY-MM-DD`) | `date` | `DatePicker` | `sortable` |
| `datetime` | `DateTime` (UTC) | `DateTime` (ISO UTC) | `timestamp with time zone` | `DatePicker showTime` + `useDisplayFormat().formatDateTime` | `sortable` |

系统自动内置且禁止业务字段重名的受管属性：`Id`、`DepartmentId`、`Department`、`OwnerUserId`、`IsActive`、`RowVersion`、`CreatedAtUtc`、`UpdatedAtUtc`，以及软删除字段（`softDelete: true` 时）`IsDeleted`、`DeletedAtUtc`、`DeletedByUserId`。

---

## 3. 安全默认、防破坏预检与确定性保证

### 3.1 安全默认约束（模板硬性拦截）

- **禁止匿名访问**：控制器强制 `[Authorize]` + `[ModuleOwner("<moduleKey>")]` + `[RequirePermission(...)]`，描述文件中 `security.allowAnonymous: true` 会被预检拒绝。
- **禁止默认全组织范围**：强制 `dataScope.mode = "department-and-owner"` 与 `DepartmentId` + `OwnerUserId` 映射；查询统一走 `ApplyDataScope`，创建校验 `scope.CanAccess(...)`，缺失数据范围映射或尝试 `defaultScope: "Company"` 会被拒绝。
- **禁止自动给角色授权**：生成的 `ModuleManifest` 固定 `BuiltInRoleMenus: null` 且全部菜单/按钮 `EnabledInProductionMenuByDefault: false`，尝试配置 `security.autoGrantRoles` 会被拒绝。
- **同事务审计与并发保护**：实体实现 `IVersionedEntity`（`RowVersion` 乐观并发 `409`）与可选 `ISoftDeletable`（命名过滤 `QueryFilterNames.SoftDelete`）；服务在业务 `SaveChangesAsync` 同事务中调用 `IAuditWriter.Stage`。

### 3.2 写入前整批预检与失败语义

1. **命名与保留字校验**：校验 `module.key`、`module.namespace`、`entity.name`、`entity.pluralName`、`apiResource`、`tableName`、`errorPrefix`、`routePath`、`componentKey`、`permissionPrefix` 及全部字段名，拦截 C# / TypeScript / JavaScript / PostgreSQL 保留字与系统内置标识。
2. **目标工作区冲突扫描**：读取目标工作区已有 `Modules/`、`features/`、`*Module.cs` 与 `routes.ts`，拦截与已有或平行分支模块的撞名、路由冲突、组件键冲突和权限码冲突。
3. **路径与符号链接隔离**：拒绝绝对路径、`..` 越界、Windows 保留设备名（`CON`/`NUL` 等），并从规范化 `--target` 根目录逐级 `lstat` 检查每一个父目录片段，**拒绝任何符号链接/目录联接间接写到工作区外**。
4. **拒绝覆盖与原子排他创建**：预检发现任何目标文件（含大小写碰撞）已存在即整批拒绝；实际落盘使用 `wx` 排他创建标志，绝不覆盖已有手写文件。
5. **不吞异常、不盲删**：写入中途发生 I/O 异常时立即中止，向调用方明确报告**已写清单（`writtenFiles`）**、**失败文件（`failedFile`）**和**未写清单（`unwrittenFiles`）**，返回非零退出码，绝不自动删除已有文件。
6. **确定性输出**：同一描述文件与模板版本每次生成的字节内容完全一致，**不混入当前时间、随机编号或本机绝对路径**。

---

## 4. 生成产物清单（每个单实体模块）

脚手架只在模块自有目录下创建新文件，**不触碰任何共享聚合文件**：

### 后端（`src/server/EnterpriseAdmin.Api/Modules/<ModuleNamespace>/`）

| 文件 | 职责 |
| :--- | :--- |
| `<ModuleNamespace>Module.cs` | F14 `ModuleManifest`（权限定义、菜单/按钮、`EnabledInProductionMenuByDefault: false`、`BuiltInRoleMenus: null`、DI 与 EF 配置回调） |
| `Entities/<EntityName>.cs` | 实体模型（`IVersionedEntity`，可选 `ISoftDeletable`，无 MVC 依赖） |
| `Persistence/<EntityName>Configuration.cs` | EF Core `IEntityTypeConfiguration<T>`（表名、长度/精度、索引、外键 `Restrict`、命名 `SoftDelete` 过滤） |
| `Persistence/AppDbContext.<ModuleNamespace>.cs` | `AppDbContext` partial `DbSet<T>` 扩展（无需直接编辑共享 `Data/AppDbContext.cs`） |
| `Dtos/<EntityName>Dtos.cs` | 摘要/详情 DTO 与带 DataAnnotations 校验的请求 record（无 EF Core 依赖） |
| `Services/<EntityName>Scope.cs` | 基于 `ApplyDataScope` 的操作级数据范围查询封装 |
| `Services/<EntityName>Service.cs` | 完整列表（白名单排序 + `Id` 次级排序）、详情、创建、编辑、启停（与可选软删）服务，同事务 `IAuditWriter.Stage` |
| `Controllers/<PluralName>Controller.cs` | `/api/v1/<apiResource>` REST 控制器（`[Authorize]`、`[ModuleOwner]`、`[RequirePermission]`、`201`/`204`） |

### 前端（`src/web/src/features/<moduleKey>/`）

| 文件 | 职责 |
| :--- | :--- |
| `routes.ts` | 路由、懒加载组件、`moduleKey` 元数据，以及 feature 级 i18n 与菜单/权限显示名登记 |
| `types/index.ts` | 前端 DTO 与请求类型定义（供 OpenAPI 编译期契约断言对齐） |
| `api/index.ts` | 复用 `openapiClient` + `unwrapOpenApi` 的强类型请求方法 |
| `api/queryKeys.ts` | TanStack Query 键工厂 |
| `constants/buttonCodes.ts` | 与后端 `ModuleManifest` 一致的按钮编码常量 |
| `locales/zh-CN.ts`、`locales/en-US.ts` | 键名与占位符 100% 对齐的中英文词条（兼容 `check-i18n.mjs`） |
| `pages/<ComponentKey>.tsx` | 复用 F05 `SearchForm`、`AdminTable`、`EditDrawer`、`DetailDrawer`、`DepartmentTreeSelect` 与 `applyApiFormError` 的页面骨架 |

---

## 5. 端到端接入与契约更新流程

下表区分**工具自动完成**与**维护者人工判断/确认**的边界：

| 阶段 | 工具自动完成 | 维护者必须人工完成与判断 |
| :--- | :--- | :--- |
| **1. 生成（Generate）** | 校验输入、预检路径与冲突、按 `--apply` 生成 16 个模块自有骨架文件，输出共享文件补丁预览 | 确认模块归属版本（`framework` 还是 `full`/`optional`）、字段类型、可编辑性与唯一约束 |
| **2. 审查（Review）** | 生成标准分层、数据范围、乐观并发与审计骨架 | 审查业务规则、跨实体约束、脱敏/审计白名单、错误码语义、索引选择性与前端交互文案 |
| **3. 后端注册（Backend Registration）** | 输出精确文件位置与补丁预览（不自动改写） | 手动登记到 `ModuleManifest.cs`（框架版）或 `ExampleModulesRegistration.cs` + `EnterpriseAdmin.Api.csproj`（可选/Full 版），并按需同步 `ArchitectureTests.cs` 范围守护清单 |
| **4. 前端注册（Frontend Registration）** | 输出精确文件位置与补丁预览（不自动改写） | 手动登记到 `features.core.ts`（框架版）或 `features.full.ts` + `tsconfig.framework.json` exclude（可选/Full 版），并更新 `contractCheck*.ts` 与 i18n 校验配置 |
| **5. 审核迁移与菜单授权（Migration & Governance）** | **不访问数据库、不自动执行迁移**；输出迁移参考命令与安全提示 | 审查真实实体映射后，按目标 `MigrationSet` 手工执行 `dotnet ef migrations add` 并审核生成的迁移脚本；部署时单独执行迁移与 `--init-menus --preview`；在角色管理中显式授权并配置数据范围 |
| **6. 按构建组合更新契约（Contract Update）** | 输出沿用现有工具的构建期 OpenAPI 与类型生成命令 | 按实际选入的构建组合运行既有 `OpenApiGenerateDocumentsOnBuild` 与 `generate-openapi.mjs`；合并后统一运行全量契约与跨构建一致性校验 |

### 5.1 菜单初始化、源码入选与授权的三重边界

- **源码入选**由构建组合决定（`IncludeExampleModules` / `MigrationSet`、`features.core.ts` vs `features.full.ts`、`tsconfig.framework.json`）。**未选入某构建组合的模块，该组合的源码、OpenAPI 快照、生成类型、前端路由/菜单和任务声明均不得引用它。**
- **菜单初始化（`--init-menus`）** 仅根据当前构建组合的 `ModuleCatalog` 同步数据库菜单记录，且脚手架默认 `EnabledInProductionMenuByDefault: false`；菜单初始化既不等于源码入选，也不等于给任何角色授权。
- **权限授权**由管理员在角色与数据范围界面显式分配，或经独立安全评审纳入内置策略。

### 5.2 数据库迁移与排除未发布样例的安全规则

1. 脚手架预览与生成阶段**绝不连接数据库，也绝不执行 `dotnet ef` 迁移**。
2. 审核实体映射、索引与外键后，按模块所属构建组合生成迁移：
   - **仅 Full / 可选模块**（注意：因项目内同时存在 `Data/FrameworkMigrations/AppDbContextModelSnapshot.cs`，按字母序会先被 `ef migrations add` 写入；生成迁移后若命中 `FrameworkMigrations` 快照，需将更新同步至 `Data/Migrations/AppDbContextModelSnapshot.cs` 并还原 `FrameworkMigrations` 快照，再复核 `has-pending-model-changes`）：
     ```powershell
     dotnet ef migrations add Add<ModuleNamespace> --project src/server/EnterpriseAdmin.Api --context AppDbContext --output-dir Data/Migrations
     ```
   - **框架核心模块（双迁移集）**：需按仓库既有双构建迁移规范分别更新 `Data/FrameworkMigrations`（`-p:IncludeExampleModules=false -p:MigrationSet=Framework`）与 `Data/Migrations`（Full），并在独立测试库复核模型一致性。
3. **排除未发布的生成样例**：仅移除其未合入/未发布的源码、构建包含项与未发布契约引用；对于**已经应用过的迁移与真实模块表/业务数据**，开发工具**严禁**自动删表、自动回滚迁移或清理历史数据（应遵循 `docs/operations-runbook.md` 中的存量数据生命周期与演进流程）。

### 5.3 按构建组合更新 OpenAPI 与前端类型（复用既有工具）

本仓库已有完整的构建期 OpenAPI 导出与 TypeScript 生成链路（`src/web/scripts/generate-openapi.mjs` + `openapi-typescript`），**不另建第二套契约格式**：

```powershell
# Full 组合（含示例/可选模块）
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:OpenApi__Enabled = 'true'
dotnet build src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj -c Release -p:IncludeExampleModules=true -p:MigrationSet=Full -p:OpenApiGenerateDocumentsOnBuild=true
npm --prefix src/web run api:generate -- ../server/EnterpriseAdmin.Api/obj/openapi/EnterpriseAdmin.Api.json
npm --prefix src/web run typecheck

# Framework 组合（无示例模块，未选入的可选模块不得出现在 openapi.framework.json 与 openapi.framework.generated.ts 中）
dotnet build src/server/EnterpriseAdmin.Api/EnterpriseAdmin.Api.csproj -c Release -p:IncludeExampleModules=false -p:MigrationSet=Framework -p:OpenApiGenerateDocumentsOnBuild=true
npm --prefix src/web run api:generate:framework -- ../server/EnterpriseAdmin.Api/obj/openapi/EnterpriseAdmin.Api.json
npm --prefix src/web run typecheck:framework
```

> **关于 `check:modules` 的重要说明**：`src/web/scripts/check-modules.mjs` 依赖单元测试编译运行后导出的 `module-contract.json` 与 `module-contract.framework.json`。在仅开发阶段**不要通过伪造或手写该 JSON 产物来假装契约校验通过**；全量契约生成、单元测试导出与双构建跨端一致性校验统一留在集成分支合并后的验证阶段执行：
>
> ```powershell
> dotnet test tests/EnterpriseAdmin.UnitTests/EnterpriseAdmin.UnitTests.csproj -c Release --verbosity minimal
> npm --prefix src/web run check:modules -- Release
> npm --prefix src/web run check:modules:framework -- Release
> npm --prefix src/web run check:i18n
> ```

---

## 6. 临时示例与预览说明（仅演示，未注册进任何构建）

仓库随文档提供了一份明确标注为临时示例的输入文件：[`docs/examples/scaffold-sample.spec.json`](examples/scaffold-sample.spec.json)（模块 `sample-contracts`，实体 `SampleContract`）。

- **严禁将此临时示例注册进框架版或生产构建**；它未写入 `ModuleManifest.cs`、`ExampleModulesRegistration.cs`、`features.core.ts`、`features.full.ts` 或任何菜单/权限/迁移表中。
- 执行以下命令可无副作用地查看完整计划与共享文件补丁预览：

```powershell
node scripts/scaffold-module.mjs preview --spec docs/examples/scaffold-sample.spec.json --show-patches
```

预览将输出：
- 16 个计划新建文件（8 个后端 `.cs` + 8 个前端 `.ts/.tsx`），全部位于模块自有目录；
- 权限码 `sample_contracts.read` / `sample_contracts.manage`（均开启数据范围，无自动角色绑定）及 5 个菜单/按钮编码（`EnabledInProductionMenuByDefault: false`）；
- 待人工确认的共享文件补丁预览（`ExampleModulesRegistration.cs`、`EnterpriseAdmin.Api.csproj`、`features.full.ts`、`tsconfig.framework.json`、`contractCheck.examples.ts`、`check-i18n.mjs`、`ArchitectureTests.cs`）；
- 迁移命令参考与 OpenAPI / TypeScript 契约入口。
