# 测试验收矩阵与生产交付前遗漏检查报告（Test & Release Readiness Report）

本文档严格按照项目规范第 12 节（首条业务链路验收矩阵）与第 13 节（生产交付前遗漏检查）逐项留存证据，**不使用单一“通过”代替证据**。

> **状态评级标准**：`已实现且验证` / `已实现未验证` / `未实现` / `不适用及原因`。

## S3 归档结论（2026-12-17）

**本地阶段验收通过，生产发布待审批。** [S3 交付清单](implementation-plan.md#s3-阶段归档2026-12-17)覆盖 F04、F07、F08、F09、F10、F14。双版最终复验共 433/433 项通过，含 243 项单元测试、125 项真实 PostgreSQL 集成测试和 65 项 Playwright 测试。迁移与并发证据见第 5.1 节。

| 后续工作 | 验证要求 |
| --- | --- |
| S4 回归稳定性 | 最终 Playwright 使用单 worker 和 `--trace=off`。在默认 trace 配置下复查 Framework 超时及归档损坏，保留失败记录。 |
| S4 镜像构建 | 本地通过的构建使用 ECR。复查 Docker Hub 默认 `node:24-alpine` 元数据拉取，并验证默认构建路径。 |
| 上线前恢复演练 | 联合还原数据库、私有文件和 Data Protection 密钥，验证版本回退，记录实测 RPO/RTO。 |
| 上线前安全与审批 | 处理密钥静态加密告警，完成管理员 MFA、一次性激活、恢复码、外部安全扫描和业务及运维签字。远程 CI 暂停，恢复后补录结果。 |

## 2026-12-14 复验

- SDK 10.0.405，Release 构建 0 警告、0 错误。单测 76/76，原先复制导入算法的内存用例改由真实 Worker 集成测试覆盖。
- PostgreSQL 16 集成测试 13/13。双 HTTP 请求同步保存返回 200 和 409，最终只有一条审批动作、成功审计和通知。另覆盖租约回收及失败计数、手动重试、导入重放与并发唯一性、导出 0/99/100/101 行、用户及授权写操作。写测试使用隔离 schema，完成后检查无遗留。缺少连接时本地显示 13 项跳过，模拟 CI 按预期失败。
- 空库迁移成功，EF 未检测到待迁移模型更改。旧版样本库中，可重放任务存在歧义时迁移回滚；已完成任务样本中仅回填唯一匹配的 1 行，保留 1 行已编辑事由和 2 行重复标记，总计 4 行、48.00 元。
- 真实 OpenAPI 连续生成两次哈希相同，离线生成类型与实时结果相同；404 与旧版快照差异均触发非零退出。前端和 E2E 类型检查、前端 Lint 与生产构建通过。Playwright 在本机 Chrome 上 5/5 通过。
- `ImportMigrationTests` 在独立 schema 上运行实际 EF 升降级，覆盖全角空格、损坏载荷、歧义归属、丢失标记、版本冲突、恢复前缀后 1000/1001 字符和人工编辑至上限。降级阻断后索引、来源列、事由、版本和迁移历史均保留。
- `dotnet publish` 通过。Docker 构建未通过：拉取 `node:24-alpine` 元数据时返回 `not found`。未执行远程 GitHub Actions、生产发布或灾备恢复演练。

第 1 至 3 节保留 .NET 9 首版记录和当时的环境限制。第 4 节记录 S3 首轮验收。当前阻塞状态和本地复验结果见第 5 节。

---

## 1. 第 12 节：首条业务链路验收矩阵

前提：测试环境通过显式命令 `dotnet run -- --seed` 幂等生成 `Dept A`、`Dept B`、6 个验收账号（`sysadmin`、`emp_a`、`emp_b`、`mgr_a`、`mgr_b`、`finance`）及已提交申请 `A1`/`B1`（密码不写死于生产配置）。

| 编号 | 验收断言 | 单元测试 / 内存验证状态 | 真实 PostgreSQL / E2E 状态 | 证据与代码路径 |
| :--- | :--- | :--- | :--- | :--- |
| M-01 | A 主管读取 A1 成功，读取 B1 返回 `404`；列表 `total` 与仪表盘计数不包含 B1 | **已实现且验证**（内存服务 + 范围单测） | **已实现未验证（本地未安装 Docker/PostgreSQL）** | `tests/EnterpriseAdmin.UnitTests/AcceptanceMatrixTests.cs`、`ScopeEvaluatorTests.cs`、`ExpenseServiceInMemoryTests.cs`；E2E 脚本 `tests/e2e/specs/security-isolation.spec.ts` |
| M-02 | A 主管请求审批 B1 返回 `404`；财务请求审批同一对象返回 `403`；两次失败均不改变单据状态 | **已实现且验证**（内存服务单测） | **已实现未验证（本地未安装 Docker/PostgreSQL）** | `tests/EnterpriseAdmin.UnitTests/AcceptanceMatrixTests.cs`、`ExpenseService.cs`；E2E 脚本 `tests/e2e/specs/security-isolation.spec.ts` |
| M-03 | 两个授权主管同时审批 A1，恰好一次成功、另一次返回 `409 EXPENSE_VERSION_CONFLICT`；仅一条成功审批动作与审计 | **已实现且验证**（并发令牌单测） | **已实现未验证（本地未安装 Docker/PostgreSQL）** | `ExpenseRequest.RowVersion` 乐观并发令牌；`AcceptanceMatrixTests.cs`；PG 集成测试 `tests/EnterpriseAdmin.IntegrationTests/PostgresIntegrationTests.cs`（由 `TEST_POSTGRES_CONNECTION` 门控） |
| M-04 | 财务对授权范围生成导出文件；收回导出权限后，原下载地址拒绝访问（`403`）；任务执行时已撤权则不生成可下载内容 | **已实现且验证**（逻辑单测） | **已实现未验证（本地未安装 Docker/PostgreSQL）** | `JobsController.cs`（`GET /jobs/{id}/result` 复核）、`JobWorkerService.cs`（`read ∩ export` 复核）、`AcceptanceMatrixTests.cs`、`BatchBUnitTests.cs` |
| M-05 | 独立测试账号验证：禁用账号后访问受保护 API 返回 `401`；操作权限被移除后，仍有效会话返回 `403` | **已实现且验证**（授权/状态逻辑单测） | **已实现未验证（本地未安装 Docker/PostgreSQL）** | `UsersController.cs`（禁用轮换安全戳）、`AcceptanceMatrixTests.cs`、`tests/e2e/specs/security-isolation.spec.ts` |
| M-06 | 两个异步 Worker 对同一导入批次模拟失败和恢复，最终数据库有效草稿数等于有效、不重复上传行数 | **已实现且验证**（批次/行级去重单测） | **已实现未验证（本地未安装 Docker/PostgreSQL）** | `JobWorkerService.cs`（`LeaseUntilUtc` 租约 + `DeduplicationKey`）、`AcceptanceMatrixTests.cs`、`PostgresIntegrationTests.cs` |

---

## 2. 第 13 节：生产交付前的遗漏检查（逐项评级）

| 类别 | 检查项 | 评级 | 具体证据 / 现状与阻塞说明 |
| :--- | :--- | :--- | :--- |
| **配置与账户** | 无默认生产账号密码；配置缺失启动 Fail-Fast 不放宽权限 | **已实现且验证（单测） / 容器运行未验证** | `StartupConfigValidator.cs` + `StartupConfigValidatorTests.cs` 校验生产非空连接串、拒绝占位密码、要求持久化 Data Protection 密钥；`.env.example` 无真实凭据 |
| **配置与账户** | 管理员邀请、一次性激活链接、MFA 注册/恢复与令牌轮换实测 | **未实现（Batch B+ 扩展项）** | 首版已实现 Identity 登录/锁定/改密/安全戳轮换与禁用撤销；TOTP MFA 注册、一次性激活链接与恢复码流程尚未实现，**上线生产前必须补齐并实测** |
| **配置与账户** | 离职禁用账号撤销旧会话与最后一名 `SystemAdmin` 保护 | **已实现且验证（单测） / 实时会话集成未验证** | `UsersController.cs` + `BatchBUnitTests.cs` 验证最后管理员不可禁用/剥离角色且禁用轮换安全戳；实时 Cookie 会话撤销待 PostgreSQL 环境验证 |
| **数据与隐私** | 按资源列出敏感字段、保留期限、可访问角色和清理责任（不凭空填写法务期限） | **已实现且验证（文档交付）** | 详见 `docs/data-model.md` 第 4 节与 `docs/permissions.md` 第 6 节；合规保留期明确标为 `待业务与法务确认` 并注明支持合规留存例外 |
| **数据与隐私** | 运行日志与审计不含密码、Cookie、令牌、MFA 密钥等凭据 | **已实现且验证（代码审查 + 单测） / 运行时抽查未验证** | `AuditWriter.cs` 采用白名单字段过滤；请求日志仅记方法/路由/状态/耗时/`traceId`；上线前需在真实运行环境抽查日志样本 |
| **文件与后台任务** | 低权限账号无法读取他人任务元数据或私有文件 | **已实现且验证（单测） / 集成未验证** | `JobsController.cs` 严格按 `OwnerId == CurrentUserId` 过滤，他人返回 `404`；`FilesController.cs` 私有目录 + 下载实时鉴权 |
| **文件与后台任务** | 权限缩小或撤权后旧导出产物不可下载；防 CSV 公式注入 | **已实现且验证（单测） / 集成未验证** | `CsvSecurityHelper.cs` 转义 `=,+,-,@,\t,\r`；`JobsController.cs` 下载前重算 `read ∩ export`；`BatchBUnitTests.cs` & `AcceptanceMatrixTests.cs` 覆盖 |
| **文件与后台任务** | 多 Worker 重试/重启不重复写入；私有文件与备份不暴露公网 | **已实现未验证（本地未安装 Docker/PostgreSQL）** | 租约与去重逻辑已实现并经单测验证；真实多 Worker 故障恢复与持久化卷隔离待 PostgreSQL/容器环境演练 |
| **可观测性与恢复** | 低基数指标（无 `userId`）、`/health/live` 与 `/health/ready` 分离 | **已实现且验证（构建/单测） / 断库恢复未验证** | `AppMetrics.cs` 使用 `Meter("EnterpriseAdmin.Api")` 记录方法/路由/状态类与任务指标；`/health/ready` 检查 DB + 私有存储；断库恢复待实测 |
| **可观测性与恢复** | 数据库/私有文件/Data Protection 密钥非生产恢复演练（RPO/RTO 实测） | **未实现（待非生产环境演练）** | 演练流程与记录表已交付于 `docs/operations-runbook.md` 第 5 节，尚未在真实基础设施执行恢复演练 |
| **安全门禁与 CI** | 锁文件安装、漏洞与机密扫描门禁、后端/前端/E2E 流水线 | **已实现未验证（本地无 Git/Docker/CI 运行器）** | 已配置 `.github/workflows/ci.yml`（含 `dotnet list package --vulnerable`、`npm audit --audit-level=high`、机密扫描与 Playwright E2E 作业），待推送仓库后由 GitHub Actions 首次运行验证 |
| **发布责任** | 数据迁移、备份恢复、告警、漏洞处置与应急回退负责人登记 | **已实现未验证（模板已备，待具名）** | 责任登记表见 `docs/operations-runbook.md` 第 8 节，需在上线评审前由团队具名签字 |
| **模块扩展** | `docs/module-template.md` 9 项新模块接入清单与最小申请类示例 | **已实现且验证（文档交付）** | 详见 `docs/module-template.md`，含 `PurchaseRequests` 最小示例复用 `IAuthorizationScopeService` |

---

## 3. 分批交付汇总（遵循第 14 节固定格式）

### Batch A + B + C 综合状态
1. **已实现和涉及路径**：
   - 后端模块化单体：`EnterpriseAdmin.sln`、`src/server/EnterpriseAdmin.Api/`（任务 00–08 核心能力 + 任务 09 指标/就绪探针/启动 Fail-Fast 校验）。
   - 前端管理应用：`src/web/`（React + TS strict + Vite + Ant Design，覆盖登录、改密、首页汇总、费用申请全流程、组织/用户/角色管理、审计查询、任务中心/导入导出、字典、参数、站内通知）。
   - 测试工程：`tests/EnterpriseAdmin.UnitTests/`、`tests/EnterpriseAdmin.IntegrationTests/`、`tests/e2e/`（Playwright 规格与配置）。
   - 部署、CI 与文档：`deploy/Dockerfile`、`deploy/docker-compose.yml`、`.env.example`、`.github/workflows/ci.yml`、`README.md`、`docs/implementation-plan.md`、`docs/permissions.md`、`docs/module-template.md`、`docs/data-model.md`、`docs/api-contract.md`、`docs/operations-runbook.md`、`docs/test-and-release-report.md`。
2. **已执行的验证和结果**：
   - Batch A & B 后端：`dotnet build` 0 warnings / 0 errors；`dotnet test` 42/42 单测 + 1/1 门控集成测试通过（Batch C 新增指标、Fail-Fast 与验收矩阵单测由 `backend-dev` 回归汇总）。
   - Batch A & B 前端：`npx tsc --noEmit` 0 errors；`vite build`（3112 modules）干净通过（Batch C Playwright 规格类型检查与最终清理由 `frontend-dev` 回归汇总）。
   - 首版环境缺少 Docker/PostgreSQL，当时未验证迁移、种子、断库就绪探测、真实 PG 集成、Docker 构建与 Playwright。后续验证按日期分列。
3. **未解决风险与上线阻塞项（当前不可宣称达到生产上线条件）**：
   - **阻塞 1 已解除**。2026-12-17 在 PostgreSQL 16.16 实测双版迁移、重复 `--seed`、两名主管并发审批 200/409 和跨进程 Worker 租约接管。详见 5.1。
   - **阻塞 2 已执行验证，默认镜像源仍受阻**。Playwright 分版结果见 5.2。Docker Hub 拉取 `node:24-alpine` 失败，改用公开 ECR 的同名镜像后构建和容器演练通过，详见 5.3。
   - **阻塞 3**：生产管理员 MFA（TOTP + 一次性恢复码）与受控一次性激活链接尚未实现。
   - **阻塞 4**：尚未在非生产环境完成数据库/私有文件/Data Protection 密钥恢复演练（RPO/RTO 实测）及业务/法务保留期、SLA 指标与运维负责人签字确认。
4. **下一步行动**：
   - 确认生产构建可用的基础镜像来源。远程 CI 暂停，待获准后运行。发布前还需完成安全门禁、管理员 MFA 与激活流程、非生产恢复演练和相关签字。

---

## 4. 2026-12-17 S3 平台化能力最终验收报告（V00–V07）

> **状态评级标准**：`PASS` / `FAIL` / `SKIP` / `N/A`（并注明原因）。本节严格区分**真实 PostgreSQL / 同源后端实盘验收**与 **Mock Fixture UI 回归**，严禁使用单一“通过”代替证据，且不包含任何明文密码、令牌、Cookie 或私有文件内容。

### 4.1 候选版本、构建组合与环境信息

- **分支与基准提交**：`main`，基准提交 SHA `677d5cb9908c53cbfc95b89be512b72638a01cc3`（S2 基线）。
- **工作区状态（Dirty Worktree 摘要）**：在 `677d5cb` 基础上包含 S3 全部待提交变更（137 个已跟踪修改文件 + 39 项新增源码/测试/迁移/i18n 文件，追加本报告后为 138 个已跟踪修改文件；未执行 commit/push/deploy，`plans/` 与 `tests/e2e/playwright.arch.config.ts` 完整保留）。
- **运行环境与隔离资源**：
  - `.NET SDK 10.0.405`、`Node.js v24.8.0`、独立临时容器 `ea-s3-qa-final`（`postgres:16-alpine` / PostgreSQL 16.16、`TZ=UTC`、仅监听 `127.0.0.1:55506`，验收结束后已停止，未触碰本机开发库与开发进程）。
  - 独立回环同源 E2E 端口：`51506`（Framework）、`51507`（Full）、`51508`/`51509`（V00 升级后冒烟），`Scheduler__PollIntervalSeconds=2`，独立文件存储目录位于 `App_Data/qa-s3/`（验收结束后所有临时服务进程均已停止）。
- **双构建组合与模块清单（均使用 `-c Release -p:CI=true`）**：
  1. **Framework-only 构建**（`IncludeExampleModules=false`, `MigrationSet=Framework`, `VITE_EDITION=framework`）：
     - 注册后端模块（11 个）：`core`、`audit`、`organization`、`permissions`、`system`、`jobs`、`files`、`schedules`、`transfers`、`announcements`、`profile`（零示例模块 `expenses`/`assets`）。
     - 前后端契约：16 个路由、7 个任务标签；OpenAPI 快照 `src/web/openapi.framework.json` 与编译期产物完全一致（`EX_PATHS=0`, `EX_SCHEMAS=0`）；前端产物 `src/web/dist-framework/assets/*.js` 示例泄漏扫描 `LEAKS=0`。
     - EF Core 迁移版本数：**5**（至 `20261216203048_FrameworkS3PlatformCapabilities`）；`has-pending-model-changes` 退出码 0。
     - 冻结候选产物：`App_Data/qa-s3/s3-final-framework/EnterpriseAdmin.Api.dll` + `src/web/dist-framework/`。
  2. **Full 构建**（`IncludeExampleModules=true`, `MigrationSet=Full`, `VITE_EDITION=full`）：
     - 注册后端模块（13 个）：上述 11 个框架模块 + `expenses`、`assets`。
     - 前后端契约：20 个路由、9 个任务标签；OpenAPI 快照 `src/web/openapi.json`（103 个路径）与编译期产物完全一致。
     - EF Core 迁移版本数：**15**（至 `20261216202200_S3PlatformCapabilities`）；`has-pending-model-changes` 退出码 0。
     - 冻结候选产物：`App_Data/qa-s3/s3-final-full/EnterpriseAdmin.Api.dll` + `src/web/dist/`。
- **数据库起点与升级路径**：
  - **空库正式初始化（V00-A）**：`qa_s3_empty_framework`（0 → 5 迁移）、`qa_s3_empty_full`（0 → 15 迁移）。
  - **真实 S2（`677d5cb`）升级（V00-B）**：基于 `git archive 677d5cb` 编译构建并导出可复现基线 `App_Data/qa-s3/s2-baseline-{framework,full}.dump`，还原至 `qa_s2_upgrade_framework`（4 → 5 迁移，21 表快照）与 `qa_s2_upgrade_full`（14 → 15 迁移，23 表快照）。
  - **CI 历史版本（`89c32d6`）升级**：基于 `git archive 89c32d6` 初始化 10 个旧迁移库 `qa_s3_legacy_89c32d6`（10 → 15 迁移），执行 `tests/upgrade/legacy-sample.sql` 与 `tests/upgrade/verify-legacy.sql`。
  - **集成测试与 E2E 独立库**：`qa_s3_int_framework`、`qa_s3_int_full`、`qa_s3_e2e_framework`、`qa_s3_e2e_full`。

### 4.2 最终候选版本全量执行命令与统计结果

所有结果均在最终代码冻结后（`ScheduleRuntimeCoordinator.cs` 与 `AuthContext.tsx` 修复之后）于当前会话重新执行并验证：

| 门禁类别 | 执行命令 | 退出码 | 通过 / 失败 / 跳过 | 真实性 / 备注与证据位置 |
| :--- | :--- | :---: | :---: | :--- |
| E2E 类型检查 | `npm --prefix tests/e2e run typecheck` | `0` | 通过 | `tests/e2e/tsconfig.json` |
| 前端 i18n 正向校验 | `npm --prefix src/web run check:i18n` | `0` | 15 模块 / 928 键 100% 对齐 | `src/web/scripts/check-i18n.mjs` |
| 前端 i18n 负向缺失键校验 | `node src/web/scripts/check-i18n.mjs --locales-dir=<tmp-copy>`（移除 `en-US/modules.ts` 的 `modules.title`） | `1` | 预期失败（已清理临时副本） | 输出 `[module=modules] Missing en-US translation for key "modules.title"` |
| 前端 Lint | `npm --prefix src/web run lint` | `0` | 0 错误 / 0 警告 | `eslint . --max-warnings=0` |
| 前端 TS 严格类型检查（双版） | `npm --prefix src/web run typecheck` & `typecheck:framework` | `0` | 2/2 通过 | 含 `contractCheck.ts` / `contractCheck.examples.ts` |
| 前端生产构建与隔离检查（双版） | `npm --prefix src/web run build` & `build:framework` + `Select-String` 示例泄漏扫描 | `0` | `dist` & `dist-framework` 均成功，`LEAKS=0` | `src/web/dist/`、`src/web/dist-framework/` |
| 模块契约一致性（双版） | `npm --prefix src/web run check:modules:framework -- Release` & `check:modules -- Release` | `0` | Framework 16 路由/7 任务标签；Full 20 路由/9 任务标签 | 对比后端导出的 `module-contract*.json` |
| OpenAPI 编译期新鲜度（双版） | `dotnet build EnterpriseAdmin.slnx -c Release -p:CI=true -p:OpenApiGenerateDocumentsOnBuild=true`（Framework & Full）+ JSON 比对 | `0` | `FW_OPENAPI_MATCH=true (EX_PATHS=0, EX_SCHEMAS=0)`；`FULL_OPENAPI_MATCH=true (PATHS=103)` | `src/web/openapi*.json`、`src/web/src/api/openapi*.generated.ts` |
| 后端构建与 EF 模型检测（双版） | `dotnet build`（0 警告/0 错误）+ `dotnet ef migrations has-pending-model-changes --configuration Release --no-build` | `0` | 双版均无待迁移更改 | Framework 5 迁移；Full 15 迁移 |
| 后端单元测试（Framework） | `dotnet test tests/EnterpriseAdmin.UnitTests -c Release -p:CI=true -p:IncludeExampleModules=false -p:MigrationSet=Framework --no-build` | `0` | **86 / 0 / 0** | 含 19 项 `S3SchedulingUnitTests` + NetArchTest + 清单校验 |
| 后端单元测试（Full） | `dotnet test tests/EnterpriseAdmin.UnitTests -c Release -p:CI=true -p:IncludeExampleModules=true -p:MigrationSet=Full --no-build` | `0` | **157 / 0 / 0** | 含全部框架单测 + 示例模块单测 |
| 后端真实 PG 集成测试（Framework） | `TEST_POSTGRES_CONNECTION=<qa_s3_int_framework> dotnet test tests/EnterpriseAdmin.IntegrationTests -c Release -p:CI=true -p:IncludeExampleModules=false -p:MigrationSet=Framework --no-build` | `0` | **46 / 0 / 0** | **真实 PostgreSQL 16**（0 跳过），含 V01–V05/V07 全量集成用例 |
| 后端真实 PG 集成测试（Full） | `TEST_POSTGRES_CONNECTION=<qa_s3_int_full> dotnet test tests/EnterpriseAdmin.IntegrationTests -c Release -p:CI=true -p:IncludeExampleModules=true -p:MigrationSet=Full --no-build` | `0` | **78 / 0 / 0** | **真实 PostgreSQL 16**（0 跳过），含 `ImportMigrationTests` 升降级实测 |
| V00 空库初始化 & S2 升级 + 冒烟 | `pwsh -File App_Data/qa-s3/run-v00.ps1 -FullDll ... -FrameworkDll ...` + 升级库实盘 `/health/ready` & `/settings/public` | `0` | 双版空库 + 双版 S2→S3 升级 + 冒烟全部通过 | `App_Data/qa-s3/v00-final-run.log`、`App_Data/qa-s3/v00-verify.sql` |
| CI 历史版（`89c32d6`）升级验证 | `89c32d6 --seed` + `legacy-sample.sql` → Framework 跨版拒迁 → Full `--migrate` x2 + Framework `--init-menus` x2 → `verify-legacy.sql` | `0` | 8 类 140 行 0 丢失/0 篡改，升级后 15 迁移 | `tests/upgrade/legacy-sample.sql`、`tests/upgrade/verify-legacy.sql` |
| Framework E2E — **真实同源后端** | `E2E_EDITION=framework npx playwright test -c playwright.arch.config.ts specs/s3-acceptance.spec.ts specs/personal-center.spec.ts specs/s1-positions-and-files.spec.ts specs/s2.spec.ts --workers=1` | `0` | **16 / 0 / 0**（S3 5/5 + 回归 11/11） | **真实 PG + Worker + 同源 `dist-framework`**（`App_Data/qa-s3/e2e-fw-s3-out/`、`e2e-fw-reg-out/`；注：`personal-center.spec.ts:152` 单测对 `/me/preferences` 注入 `/removed`，而 `s3-acceptance.spec.ts` V06 以真实后端停用模块验证回退） |
| Framework E2E — **Mock Fixture UI** | `E2E_EDITION=framework npx playwright test -c playwright.arch.config.ts specs/system-settings.spec.ts specs/role-grants.spec.ts --workers=1` | `0` | **7 / 0 / 0** | Mock API UI 交互验证（`App_Data/qa-s3/e2e-fw-reg-out/`、`e2e-fw-rolegrants-out/`） |
| Full E2E — **真实同源后端** | `E2E_EDITION=full npx playwright test -c playwright.arch.config.ts specs/s3-acceptance.spec.ts specs/expense-workflow.spec.ts specs/personal-center.spec.ts specs/role-navigation.spec.ts specs/s1-positions-and-files.spec.ts specs/s2.spec.ts specs/security-isolation.spec.ts --workers=1` | `0` | **24 / 0 / 0**（S3 5/5 + 回归 19/19） | **真实 PG + Worker + 同源 `dist`**（`App_Data/qa-s3/e2e-full-s3-out/`、`e2e-full-real-out/`） |
| Full E2E — **Mock Fixture UI** | `E2E_EDITION=full npx playwright test -c playwright.arch.config.ts specs/asset-buttons.spec.ts specs/pro-architecture.spec.ts specs/pro-interactions.spec.ts specs/role-grants.spec.ts specs/system-settings.spec.ts --workers=1` | `0` | **18 / 0 / 0** | Mock API UI 交互验证（`App_Data/qa-s3/e2e-full-mock-out2/`；已补充 `tests/e2e/fixtures/mockAuth.ts` 对 S3 工作台卡片与公开品牌端点的 stub） |

> 第 4 节首轮验收未运行远程 GitHub Actions、生产镜像构建、`deploy/verify-production-image.sh` 或外部依赖扫描。后续镜像验证见 5.3。

### 4.3 S3 验收场景矩阵（F04 / F07 / F08 / F09 / F10 / F14 / T08 / T09）

| 用例 ID | 需求 | 构建组合/数据库起点 | 前置与操作 | 预期 | 实际 | 状态 | 测试名/命令/证据位置 |
| :--- | :--- | :--- | :--- | :--- | :--- | :---: | :--- |
| V00-A | T01 / T02 / F14 | Framework & Full；空库 `qa_s3_empty_{framework,full}` | 依次执行 `--migrate` x2、`--bootstrap-admin` x2、`--init-menus --preview`、`--init-menus` x2 并查询表与用户计数 | 迁移与菜单初始化幂等；第二次 `--bootstrap-admin` 退出非 0；仅 1 名管理员；含 4 张 S3 新表；Framework 0 张示例表 | Framework 5 迁移/`1\|5\|0\|4`/`47:41`；Full 15 迁移/`1\|15\|2\|4`/`60:41`；二次 bootstrap 均退出 1 | `PASS` | `App_Data/qa-s3/run-v00.ps1`；日志 `App_Data/qa-s3/v00-final-run.log` |
| V00-B | T03 / F09 / F14 | Framework & Full；真实 S2(`677d5cb`) 备份库 `qa_s2_upgrade_{framework,full}` | 还原 S2 基线 dump（含 `CustomS2Role`、定制 `menu.positions`、`SiteName=S2遗留站点` 等）；先用错版 DLL 触发 `--migrate`，再用匹配版执行 `--migrate` x2、`--init-menus --preview`、`--init-menus` x2、`v00-verify.sql` 与实盘 `/health/ready`、`/settings/public` 冒烟 | 错版 DLL 拒迁；S2 全量 ID 0 丢失；`CustomS2Role` 0 新增权限且仅保留 1 自定义菜单；定制菜单与站点设置保留；新增 6 项 S3 菜单；升级后服务就绪且公开品牌保持 `S2遗留站点` | Framework 4→5 迁移（21 表 0 丢失，`48:43`）；Full 14→15 迁移（23 表 0 丢失，`61:72`）；双版跨版拒迁与实盘冒烟全通过 | `PASS` | `App_Data/qa-s3/run-v00.ps1`、`App_Data/qa-s3/v00-verify.sql`、`App_Data/qa-s3/v00-final-run.log` |
| V00-C | T03 | Full 迁移 + Framework 菜单；`89c32d6` 历史库 `qa_s3_legacy_89c32d6` | 运行 `89c32d6` 迁移与 `--seed`、加载 `legacy-sample.sql`；验证 Framework DLL 拒迁；执行 Full `--migrate` x2、Framework `--init-menus` x2 与 `verify-legacy.sql` | Framework DLL 返回版本不匹配错误；升级后共 15 迁移、含全部 S3 表与菜单、8 类 140 条历史行 0 丢失 0 变更 | Framework DLL 拒迁（含“迁移历史与 framework 构建不匹配”）；`verify-legacy.sql` 通过，140/140 行完好 | `PASS` | `tests/upgrade/legacy-sample.sql`、`tests/upgrade/verify-legacy.sql` |
| V01-A | F04 / F10 | Framework & Full；真实 PG 隔离库 | 集成测试创建带附件与需确认标记的预约公告（Dept A ∪ Role R1 去重预览），到期前调整组织架构、推进 `FakeTimeProvider` 到期执行、验证发后调岗不改冻结受众、`read-all` 不清除待确认、重复确认幂等、已发布取消预约返回 409、撤回撤销附件保留回执、未到期取消预约 0 投递 | 动态受众在执行时刻重算并冻结；含 `scheduleId`/`scheduleRunId`/`jobId` 追溯；越权 403/404；取消竞态 409；撤回隐藏正文与附件但保留受保护回执 | 双版均通过，全部断言与追溯字段匹配 | `PASS` | `tests/EnterpriseAdmin.IntegrationTests/S3SchedulingAndAnnouncementsTests.cs` (`V01_ScheduledAnnouncement_DynamicAudience_ReadAckWithdraw_AndCancelRace`) |
| V01-B | F04 / F10 | Framework & Full；同源真实 PG + Worker (`PollInterval=2s`) | 浏览器中 `sysadmin` 创建带附件需确认公告并预约约 14s 后发布；等待真实 `ScheduleWorkerService` + `JobWorkerService` 自动触发；`emp.a` 登录收件箱验证“全部已读”不清除“待确认”、下载附件校验内容并点击“我已知悉”；管理员跳转 `/operations/schedules` 查 `Succeeded` 记录并撤回公告验证附件返回 404 且回执仍为 `已确认 1` | 真实后台定时发布生效；通知/附件/回执闭环完整；撤回后附件 404、回执可审计 | Framework 与 Full 实盘单 worker 均通过（约 39s），留存截图 `v01-scheduled.png`、`v01-schedule-runs.png` | `PASS` | `tests/e2e/specs/s3-acceptance.spec.ts` (`V01`)；证据 `App_Data/qa-s3/e2e-fw-s3-out/`、`e2e-full-s3-out/` |
| V02-A | F10 | Framework & Full；真实 PG 隔离库 | 双作用域 `TaskCompletionSource` 屏障并发执行 `ScheduleProcessor.ScanDueAsync`；注入 `AfterTransactionalSave` 提交前故障并恢复；模拟提交后唤醒丢失由独立 `JobProcessor` 补跑 | 并发扫描仅产生 1 条 `ScheduleRun`、1 条 `BackgroundJob`、每人 1 条通知；提交前故障 0 脏写且恢复后执行 1 次；唤醒丢失 0 重复 | 双版均通过，0 重复投递/执行 | `PASS` | `tests/EnterpriseAdmin.IntegrationTests/S3SchedulingAndAnnouncementsTests.cs` (`V02_DualScopeConcurrency_PreCommitFault_AndPostCommitWakeupDropRecovery`) |
| V02-B | F10 | Framework & Full；真实 PG 隔离库 | 验证手动触发 `RequestKey` 幂等且不推进 `NextRunAtUtc`、重叠策略 `Skip` (`OVERLAP_ACTIVE`)、定时导出结果下载实时二次鉴权（审计员 `canDownloadResult=false` 且 403/404）、失败重试 `RetryOfRunId` 与耗尽告警、所有者禁用自动暂停 (`OWNER_DEACTIVATED`/`NeedsHandover=true`) 与移交恢复流程、长停机 `Skip`/`CoalesceOnce`/`Expire` 策略 | 所有生命周期、权限隔离、移交阻断（409 `SCHEDULE_NEEDS_HANDOVER`）与补跑策略符合契约 | 双版均通过 | `PASS` | `tests/EnterpriseAdmin.IntegrationTests/S3SchedulingAndAnnouncementsTests.cs` (`V02_Lifecycle_ManualRun_Retry_OwnerDeactivationHandover_Overlap_Misfire_AndResultAuth`) |
| V03-A | F10 | Framework & Full；单元测试 + 真实 PG 隔离库 | `America/Los_Angeles` 2026-03-08 02:30 春令时跳变与 2026-11-01 01:30 秋令时回拨 Cron 计算及端到端调度执行，对比 `/schedules/preview`；校验 11 种非法 Cron 与 4 种非 IANA/Windows 时区 | 春令时跳变记 `Skipped` (`DST_NONEXISTENT_TIME`) 且与预览一致；秋令时仅在 PDT (`08:30Z`) 执行 1 次不于 PST (`09:30Z`) 重复；非法输入返回 400 | 19/19 单测 + 2 项真实 PG 集成测试在双版全通过 | `PASS` | `tests/EnterpriseAdmin.UnitTests/S3SchedulingUnitTests.cs`；`S3SchedulingAndAnnouncementsTests.cs` (`V03_DstLosAngeles_*`) |
| V03-B | F10 / F04 / F14 / T09 | Framework & Full；真实 PG 隔离库 | 注入不支持的 `PayloadVersion` (`PAYLOAD_VERSION_UNSUPPORTED`) 与缺失处理器 (`HANDLER_NOT_FOUND`) 验证不拖死同队列健康计划；停用 `schedules` 模块后验证预约公告返回 409 `SCHEDULER_DISABLED` 且立即发布与回执正常 | 异常任务终态隔离不影响健康计划；模块降级下即时公告完整可用 | 双版均通过 | `PASS` | `tests/EnterpriseAdmin.IntegrationTests/S3SchedulingAndAnnouncementsTests.cs` (`V03_InvalidTimezonePayloadHandler_AndImmediateAnnouncementFallbackWhenSchedulesDisabled`) |
| V04-A | F09 / F08 | Framework & Full；真实 PG 隔离库 | 分组原子校验（1 合法 + 1 非法返回 400 且 0 写入/版本/审计）、非法键 400 `SETTING_KEY_NOT_ALLOWED`、普通用户查历史 403、双会话同版本并发提交（200 + 409 `SETTING_VERSION_CONFLICT`）、审计恢复生成新版本 v3 不改其他分组、品牌 Logo 上传/匿名白名单 `/settings/public` & `/settings/brand-logo`、用户默认值继承与重置、`position_category` 停用引用检查与历史兼容 | 全部原子性、版本冲突、仅追加恢复、公开信息白名单隔离与字典停用语义完全达标 | 双版均通过 | `PASS` | `tests/EnterpriseAdmin.IntegrationTests/S3SettingsExportsAndModulesTests.cs` (`V04_GroupedSettings_Atomic_Conflict_Restore_Inheritance_PublicIsolation_Brand_AndDictLifecycle`) |
| V04-B | F09 / F07 | Framework & Full；同源真实 PG 浏览器 + Mock UI | 真实双浏览器会话并发修改品牌参数：验证未保存关闭标签拦截、差异预览与变更原因、品牌即时生效于登录页/Shell/`document.title`、会话 B 409 冲突保稿重载、历史抽屉审计恢复；字典管理停用已被岗位引用的类别显示引用警告，旧岗位可展示并执行无关编辑，新建表单隐藏停用项；另运行 Mock UI 用例验证请求载荷结构 | 实盘浏览器与后端全链路一致；Mock UI 用例辅助验证参数控件与载荷 | 实盘 V04 双版通过；Mock `system-settings.spec.ts` 3/3 通过 | `PASS` | 实盘：`tests/e2e/specs/s3-acceptance.spec.ts` (`V04`)；Mock：`tests/e2e/specs/system-settings.spec.ts` |
| V05-A | F08 / T08 | Framework & Full；真实 PG 隔离库 | 准备跨 `2026-12-16T00:30:00Z` 的 6 条边界岗位，分别按 `Asia/Shanghai` 与 `America/Los_Angeles` 半开区间查询 `GET /api/v1/positions` 并执行真实 `POST /api/v1/exports` + `JobProcessor` 下载 CSV；校验非法时区与 `from > to` 返回 400 | 列表与异步 CSV 导出在两时区下的返回编码集合完全一致，非法范围拒绝 | 双版均通过 | `PASS` | `tests/EnterpriseAdmin.IntegrationTests/S3SettingsExportsAndModulesTests.cs` (`V05_PositionsListAndRealCsvExport_MatchExactUtcHalfOpenDateBoundaries`) |
| V05-B | F08 / T08 | Framework & Full；固定 `timezoneId: 'UTC'` 浏览器 + 同源真实 PG | 浏览器固定为 UTC（断言 `resolvedOptions().timeZone === 'UTC'`）；应用内先设为 `Asia/Shanghai` 查 `2026-12-16` 校验 `V05-PIVOT` 显示 `2026-12-16 08:30:00` 及真实 CSV 含 `['V05-LA-EXCL','V05-LA-IN','V05-PIVOT','V05-SH-IN']`；切换 `America/Los_Angeles` 并刷新持久化，查 `2026-12-15` 校验显示 `2026-12-15 16:30:00` 及真实 CSV 含 `['V05-LA-IN','V05-PIVOT','V05-SH-BEFORE','V05-SH-IN']`；顶栏切换 `zh-CN` ↔ `en-US` 校验 URL 筛选保留且核心与 S3 页面英文渲染 | 应用有效时区而非浏览器本地时区驱动渲染、日期筛选与异步导出；中英文实时切换不丢筛选与路由 | Framework 与 Full 实盘单 worker 均通过 | `PASS` | `tests/e2e/specs/s3-acceptance.spec.ts` (`V05`)；种子 `App_Data/qa-s3/seed-v05-boundary.sql` |
| V06-A | F07 / T08 | Framework-only (`dist-framework`) & Full；同源真实 PG 浏览器 | 低权限 `emp.a` 登录工作台：校验 Framework 版 0 条示例 API 请求；`Ctrl+K` 键盘搜菜单、收藏并回车打开桌面标签页、内容区全屏与 `Esc` 退出、关闭其他保留固定首页；单卡注入 500 故障验证仅该卡报错且重试恢复；窄屏 `390x844` 隐藏标签栏仍可操作；设置自定义首页 `/files` → 同上下文切号 `emp.a`→`emp.b`→`emp.a`（不清空存储）验证收藏/标签隔离 → 后端真实停用 `transfers`+`files` 模块后再登录 `emp.a` 验证自动回退 `/` 并提示原因 | 无示例耦合；工作台收藏/标签/单卡隔离/窄屏/键盘正常；同浏览器切号 0 串号；模块停用时自定义首页安全回退无死循环 | Framework 与 Full 实盘单 worker 均通过 | `PASS` | `tests/e2e/specs/s3-acceptance.spec.ts` (`V06`)；附加回归 `personal-center.spec.ts` (5/5) |
| V07-A | F14 / T09 | Framework & Full；真实 PG 隔离库 | 验证核心必需模块拒停 (`409 MODULE_REQUIRED`)、硬依赖阻断（`transfers` 启用时停用 `files` 返回 `409 MODULE_DEPENDENCY_BLOCKED`）、版本冲突 (`409 MODULE_VERSION_CONFLICT`)、在途任务排空（`Draining` 暂停计划 `MODULE_DISABLED`、拒新写 `409 MODULE_DRAINING`、任务完成后自动转 `Disabled` 并失效权限缓存）、停用后 API 与结果下载返回 `403 MODULE_DISABLED` 且历史任务可读、重启用不自动恢复已暂停计划（含停用 `schedules` 暂停全部活跃计划的回归验证）、`PendingRestart` 启动收敛与缺失配置前置阻断 (`409 MODULE_PRECONDITION_FAILED`) | 模块状态机、硬依赖、排空收敛、缓存失效、重启收敛与前置检查全部严格生效 | 双版集成测试全通过（含针对 `#50` 缺陷的回归断言） | `PASS` | `tests/EnterpriseAdmin.IntegrationTests/S3SettingsExportsAndModulesTests.cs` (`V07_ModuleLifecycle_*`, `V07_PendingRestart_*`) |
| V07-B | F14 / T09 | Framework & Full；同源真实 PG 浏览器 | `/system/modules` 页面验证核心模块只读、停用 `files` 预览弹出 `transfers` 硬依赖阻断且确认禁用；停用 `announcements` 后工作台公告卡立即消失、直访 `/system/announcements` 显示 `ModuleDisabledPage`、直调 `/api/v1/announcements` 返回 403 `MODULE_DISABLED`；停用并重启用 `schedules` 验证预览统计活跃计划且原活跃计划重启用后保持 `Paused` (`MODULE_DISABLED`)；重启用 `announcements` 恢复页面与历史数据 | 运行期模块启停在导航、工作台卡片、深链接与后端 API 四层联动一致且不自动恢复暂停计划 | Framework 与 Full 实盘单 worker 均通过 | `PASS` | `tests/e2e/specs/s3-acceptance.spec.ts` (`V07`) |
| T08-G | T08 / F08 | 前端源码与双语言包（含静态门禁） | 执行 `npm --prefix src/web run check:i18n` 正向校验，并在独立临时副本删除 `en-US/modules.ts` 的 `modules.title` 后运行负向校验；配合 V05-B 双时区/双语与 V06-A 桌面/窄屏键盘验收覆盖 T08 全部条款 | 正向 15 模块 928 键 100% 对齐退出 0；负向精准定位模块与缺失键并退出非 0；双语/双时区/桌面与窄屏可达且导出边界一致 | 正向退出 0；负向退出 1 输出 `[module=modules] Missing en-US translation for key "modules.title"`；V05-B & V06-A 通过 | `PASS` | `src/web/scripts/check-i18n.mjs`、`tests/e2e/specs/s3-acceptance.spec.ts` (`V05`/`V06`) |
| T09-G | T09 / F14 | Framework & Full；双版编译契约与运行期降级门禁 | 执行双版 `dotnet build -c Release -p:CI=true`、NetArchTest、`ModuleManifestValidator`、OpenAPI 编译期生成比对、`check:modules*`、`build:framework` 产物泄漏扫描、双版全量单测与真实 PG 集成测试；配合 V03-B/V07-A/V07-B 覆盖可选模块停用与配置异常阻断 | 0 警告/0 错误，双版契约与 OpenAPI 快照一致，Framework 0 示例泄漏，单测与集成测试 0 失败 0 跳过，模块停用与前置异常有明确不可用提示且核心流程可用 | 全部退出码 0（Framework 单测 86/86、集成 46/46；Full 单测 157/157、集成 78/78） | `PASS` | 见 4.2 汇总表与 `tests/EnterpriseAdmin.UnitTests/ModuleManifestValidationTests.cs` |

### 4.4 验收期发现并修复的问题闭环

1. **登录态会话缓存清理脱附观察者（P0，已在最终验证前修复）**：`src/web/src/app/AuthContext.tsx` 原先调用 `queryClient.clear()` 销毁常驻根查询 `authKeys.me` 与 `brandKeys.public`，导致登录后状态停留在未认证；改为 `clearScopedSessionCache()` 仅移除用户域查询并保留根查询观察者，经双版 E2E 全部切号与重登路径验证通过。
2. **停用 `schedules` 模块未统计/暂停其他模块来源的活跃计划（P1，已在最终验证前修复）**：`src/server/EnterpriseAdmin.Api/Modules/Schedules/Services/ScheduleRuntimeCoordinator.cs` 改为停用 `schedules` 模块时匹配全部 `Status == Active` 计划；已补充集成测试回归用例并在 Framework 与 Full 双版实盘 E2E V07 验证通过。
3. **既有 Mock Fixture 补充 S3 端点 stub（测试夹具适配）**：`tests/e2e/fixtures/mockAuth.ts` 补充 `/api/v1/settings/public`、`/api/v1/jobs?*`、`/api/v1/me/announcements/recent*`、`/api/v1/notifications?*` 的默认 mock，使既有 `pro-architecture.spec.ts` 在同源真实后端端口下 5/5 通过（不涉及任何产品代码修改）。

### 4.5 S3 综合结论

- **S3 验收结论**：**通过（PASS）**。
- 第 4 节记录的双版编译、契约、i18n、V00 和后端测试均通过。首轮 Full 集成 78 项。Playwright 的 65 项中，Framework 含 16 项同源后端和 7 项 Mock，Full 含 24 项同源后端和 18 项 Mock。个别同源用例注入局部请求故障或模拟偏好响应。
- 追加双主管回归后的统计及发布限制见第 5 节。

## 5. 2026-12-17 S3 P0 本地复验

候选为 `main` 的 `677d5cb` 加本地工作区，含未跟踪 S3 文件。本轮修改涉及验收脚本、测试、工作流和文档。证据目录为 `App_Data/p0-1712/`，下文日志路径相对该目录。失败轨迹可能含测试账号数据，仅在本机保留。

### 5.1 构建、迁移与并发

| 项目 | Framework | Full | 本地证据 |
| --- | --- | --- | --- |
| Release 与 EF 模型 | 移除示例源码独立构建，0 警告，0 错误，无模型差异 | 0 警告，0 错误，无模型差异 | `ef-fw.log`、`ef-full.log` |
| 单元测试 | 86/86 | 157/157 | `unit-fw.trx`、`unit-full.trx` |
| PostgreSQL 集成 | 46/46 | 79/79 | `int-fw.trx`、`int-full-final.trx`，均 0 跳过 |
| V00-A 独立空库 | 5 条迁移，0 张示例表 | 15 条迁移，2 张示例表 | `v00.log`，均新增 4 张 S3 表，重复迁移成功，二次引导管理员被拒，预览不写入，重复应用菜单 ID 和绑定 ID 稳定 |
| Development 独立种子库 | 两次 `--seed` 的 202 项比对一致 | 两次 `--seed` 的 309 项比对一致 | `v00.log`，包括主键、角色关系及授权快照，比较项数包含重复核对的授权记录 |
| V00-B 从 S2 备份恢复升级 | 4 → 5，21 张表 | 14 → 15，23 张表 | `v00-final-fw.log`、`v00-final-full.log`，错版拒迁，原 ID 无丢失，定制菜单、角色绑定及设置保留，升级后服务就绪且品牌正确 |
| V00-C 从 `89c32d6` 升级 | 拒绝对旧 Full 库执行迁移 | 10 → 15，8 类 140 条原记录保留 | `legacy-final.log`，使用 `tests/upgrade/verify-legacy.sql` |

Full 集成首轮 78/79，公共 schema 尚未迁移。在隔离测试库执行 `--migrate` 后完整复跑 79/79。`WorkflowTests.cs` 同时覆盖单主管双会话和两名有权主管并发提交同一版本。每组均得到一次 200 和一次 `409 EXPENSE_VERSION_CONFLICT`，各产生一条审批动作、审计和通知。

`worker.log` 记录 Full 导入进程持有租约时中断，另两个进程竞争接管。最终 `status=2`、`attempts=2`，写入 2 行且唯一行数为 2。集成套件另覆盖过期持有者无法发布结果。调度去重和提交前后中断、模块排空与重启用、配置恢复、字典历史和时区边界见 `S3SchedulingAndAnnouncementsTests.cs` 与 `S3SettingsExportsAndModulesTests.cs`。

两版前端构建、Lint、E2E 类型检查及 i18n 正向检查通过（15 个模块、928 个键）。OpenAPI 去除 `servers` 后与快照深度一致，分别为 90 和 103 个路径。模块检查分别为 16/20 条路由、7/9 个任务标签。Framework 产物的示例页面和接口关键字扫描无命中。Vite 仍有产物分块大小提示。

### 5.2 Playwright 与 P0 回归

最终采用 `playwright.config.ts`、Chromium、单 worker、`--trace=off`，分别使用新建的 PostgreSQL 库、同源前端和真实 Worker。两套按顺序执行，均退出 0，无重试、失败或跳过。每版的 V01、V04、V05、V06、V07 已计入对应套件。按版本汇总，243 项单测、125 项集成和 65 项浏览器测试共 **433/433**。

| 版本 | 同源后端 | Mock UI | 最终结果 | 证据 |
| --- | ---: | ---: | --- | --- |
| Framework，端口 51617 | 16 | 7 | 23/23，2.8 分钟 | `e2e-fw5.log`、`e2e-fw5/.last-run.json` |
| Full，端口 51618 | 24 | 18 | 42/42，7.3 分钟 | `e2e-full4.log`、`e2e-full4/.last-run.json` |

首次并行运行 Framework 18/23、Full 33/42。第二轮串行 23/23、40/42。前两轮使用本机浏览器路径。修复 V05 时区定位器同时命中选择框和预览的问题，将费用全流程及个人中心两条多次登录用例的总时限设为 120 秒。保留原有业务断言及单步超时。

标准配置下 Full 第三轮 42/42。Framework 第三轮 22/23，第四轮 15/23，涉及登录跳转、授权、批量变更预览等等待超时，且出现 trace 归档损坏。换新库并关闭 trace 后两版完整通过。仍需关注默认采集设置下的稳定性，现有结果无法单独归因于 trace。失败记录保留在对应轮次的 `e2e-*.log` 和输出目录。

### 5.3 Docker 生产镜像

| 环节 | 结果与证据 |
| --- | --- |
| 默认构建 | **FAIL**。`docker-engine.log` 记录 Docker Hub 的 `node:24-alpine` 元数据解析返回 `not found`。仓库 Dockerfile 默认值未改动。 |
| 公开 ECR 构建 | **PASS**。使用 `NODE_IMAGE` 构建并载入 `enterprise-admin:s3-p0-20261217`。镜像 ID 为 `sha256:5a472abbac6b9ac3cf467d8d2bcb470bc70a42f9ec824f6c898d41dcc7141515`，见 `docker-ecr.log`。容器构建有迁移文件的 `CA1861` 警告，构建阶段未复制根 `.editorconfig`。 |
| Production 容器 | **PASS**。通过本地 PowerShell 执行 `deploy/verify-production-image.sh` 的核心检查，未直接执行 Bash 脚本及其清理步骤。不存在的数据库导致迁移非零退出，独立空库正常迁移，未运行 `--seed`。管理员二次初始化被拒，用户、菜单、角色菜单分别为 1、60、41。 |
| 运行与持久化 | **PASS**。`production.log` 记录 UID 1654，live/ready 正常，SPA 深链接 200，匿名 API 401，管理员登录及菜单正常，职责分离返回 403，私有文件探针 404，重启后会话及文件保留。 |
| 备份和恢复 | `pg_dump` 及私有文件和 Data Protection 密钥归档均非空。配置使用持久卷，密钥静态加密仍有告警。未进行三者联合还原或实测 RPO/RTO。 |

### 5.4 复验入口与范围

在仓库根目录使用 PowerShell 7.4+。按 `docs/operations-runbook.md` 的 S3 本地升级复验准备容器、`PGPASSWORD` 和四套 DLL。以下 V00 命令会创建随机命名的隔离库。浏览器命令需要另行启动两套同源站点，并为各自的新测试库执行 `--migrate`、`--seed` 和 `tests/e2e/fixtures/seed-v05-boundary.sql`。使用 `enterprise_admin_framework_e2e` 和 `enterprise_admin_e2e`，调度轮询 2 秒，`E2E_SEED_PASSWORD` 与开发种子一致。

```powershell
pwsh -NoProfile -File tests/upgrade/verify-s3.ps1 -Container $container -FrameworkDll $frameworkDll -FullDll $fullDll -S2FrameworkDll $s2FrameworkDll -S2FullDll $s2FullDll
npm --prefix tests/e2e run typecheck
$env:E2E_EDITION = 'framework'
$env:E2E_BASE_URL = 'http://127.0.0.1:51617'
npm --prefix tests/e2e test -- --config=playwright.config.ts --workers=1 --reporter=list --trace=off personal-center.spec.ts role-grants.spec.ts s1-positions-and-files.spec.ts s2.spec.ts s3-acceptance.spec.ts system-settings.spec.ts
$env:E2E_EDITION = 'full'
$env:E2E_BASE_URL = 'http://127.0.0.1:51618'
npm --prefix tests/e2e test -- --config=playwright.config.ts --workers=1 --reporter=list --trace=off
docker build --file deploy/Dockerfile --tag enterprise-admin:s3-p0-20261217 .
docker buildx build --load --build-arg NODE_IMAGE=public.ecr.aws/docker/library/node:24-alpine --file deploy/Dockerfile --tag enterprise-admin:s3-p0-20261217 --progress plain .
```

归档前核对 `source-final.csv` 中源码、配置、部署和测试范围内 530 个文件的 SHA-256，全部一致。本次归档包含 S3 源码、双版迁移与快照、语言包、`tests/upgrade/`、`tests/e2e/fixtures/seed-v05-boundary.sql`、浏览器与后端回归用例、工作流和文档。`plans/`、`App_Data/` 和个人 Playwright 配置仅在本机保留。

`.github/workflows/ci.yml` 已补双版 E2E、独立测试库、V05 数据及 i18n 检查，仅本地解析 YAML。按要求未触发远程 CI。未运行外部安全扫描、生产发布和完整灾备演练。管理员 MFA、一次性激活、恢复码及业务和运维签字仍待完成。当前结论限于本地验收。

---

## 6. 2026-12-18 S4-02 / ST-02 / V05 Docker 镜像源整改与最终验收

> **重要说明**：本节仅代表 S4-02 模块验收结论，不代替整个 S4 阶段结论。所有测试均在本机隔离环境执行，未修改全局 Docker 配置、未清理共享缓存、未推送镜像、未触发远程 CI、未连接生产库。

### 6.1 候选状态、环境基线与第一个失败点定位

- **分支与基准提交**：`main`，完整 HEAD `4e4ba0a28d92aa54e445666a3cc93439ae7417a3`（未切换历史提交）。
- **工作区状态**：
  - 本模块修改文件：`deploy/Dockerfile`、`.dockerignore`、`deploy/verify-production-image.sh`、`docs/operations-runbook.md`、`README.md`、`docs/test-and-release-report.md`，以及经授权同步修复前端构建分包异常的 `src/web/vite.config.ts`。
  - 既有未跟踪与并发工作区状态：`?? .openidea/`、`?? plans/`，以及并发开发链路落盘的 SignalR/实时通知未提交改动（含 `NotificationMessages` 迁移、`src/web/vite.config.ts` `/hubs` 代理等；均完整保留，未回退）。
- **Docker / Buildx / 平台与代理状态**：
  - Docker Client `29.9.2`（`context: kiri`，Windows `windows/amd64`）、Server `Kiri 0.3.2`（Engine `27.5.1`，`linux/amd64`）、`buildx v0.38.1`。
  - 活动默认 builder：`kiri-build`（`docker-container` 驱动，BuildKit `v0.33.1`），目标平台 `linux/amd64`。
  - 镜像加速与代理：`docker info` 显示 `RegistryConfig.Mirrors=[]`、`HTTPProxy=""`、`HTTPSProxy=""`、`NoProxy=""`；Shell 环境变量仅设 `NO_PROXY=nuget.kgmsoft.cn`，未启用 HTTP/HTTPS 代理（未输出任何凭据）。
  - 构建入口与镜像参数：默认入口 `docker build -f deploy/Dockerfile -t enterprise-admin:local .`；镜像参数 `NODE_IMAGE=node:24-alpine`（Stage 1），其余阶段为 `mcr.microsoft.com/dotnet/sdk:10.0`（Stage 2）与 `mcr.microsoft.com/dotnet/aspnet:10.0`（Stage 3）。
- **第一个失败点复现与归因**：
  - 复现命令：`docker build -f deploy/Dockerfile -t enterprise-admin:s4-02-default-repro --progress=plain .`（退出码 `1`，日志 `App_Data/s4-02/repro-default-cmd.log`）。
  - **第一失败阶段**：Stage 1（`web-build`）基础镜像元数据解析 `[internal] load metadata for docker.io/library/node:24-alpine`（`deploy/Dockerfile` `FROM ${NODE_IMAGE} AS web-build`）。
  - **错误类型与真实仓库引用**：实际仓库引用 `docker.io/library/node:24-alpine`。BuildKit 容器日志记录 `Head "https://registry-1.docker.io/v2/library/node/manifests/24-alpine": dial tcp 23.101.24.70:443: connect: connection refused`（客户端表现为 `not found`）；宿主机 `docker buildx imagetools inspect docker.io/library/node:24-alpine` 与 `curl.exe -sSI https://registry-1.docker.io/v2/` 均超时失败。BuildKit 因 Node 元数据失败立即取消了并行的 `mcr.microsoft.com/dotnet/sdk:10.0` 与 `aspnet:10.0` HEAD 请求（`context canceled`），并非 `.NET` 基础镜像、npm、NuGet 或编译发布故障——独立冷测 `NODE_IMAGE=public.ecr.aws/docker/library/node:24-alpine` 后（`App_Data/s4-02/probe-ecr-current.log`），MCR 镜像拉取、`npm ci`、`npm run build`、`dotnet restore`（`nuget.config`）、`dotnet publish` 与 `apt-get install curl` 均以退出码 `0` 通过。

### 6.2 最小整改与备选镜像核验

1. **最小整改**：
   - `deploy/Dockerfile`：保留 `ARG NODE_IMAGE=node:24-alpine` 默认值（不隐式切源、不关闭 TLS/校验、不重写 `mcr.microsoft.com` 或 NuGet/apt 源）；新增 `ARG INCLUDE_EXAMPLE_MODULES=true`（默认保持全量与 CI 兼容，显式传 `false` 时构建框架版 `npm run build:framework` + `-p:IncludeExampleModules=false -p:MigrationSet=Framework`，非法值立即报错中止）。
   - `.dockerignore`：将 `App_Data/` 调整为 `**/App_Data` 并补充 `**/dist-framework`、`**/dist-ssr`，避免服务端测试残留或宿主机产物污染镜像上下文。
   - `deploy/verify-production-image.sh`：增加 `INCLUDE_EXAMPLE_MODULES` 分版断言（默认 `true` 检查 `/api/v1/expenses` 返回 `403`；`false` 检查 `/api/v1/expenses` 返回 `404`），统一检查 `/api/v1/roles` 返回 `200`、`/api/v1/audit-events` 返回 `403`（SoD）以及 SPA HTML 含 `<div id="root">`；`bash -n` 语法检查退出码 `0`。
   - `docs/operations-runbook.md` & `README.md`：补齐默认构建、框架版参数、显式切源、恢复默认、5 类构建失败分类排查表，以及基于 `deploy/docker-compose.yml` 与 `deploy/verify-production-image.sh` 的完整启动验收命令。
   - `src/web/vite.config.ts`：针对首次 DK-03/DK-04 同源浏览器验收暴露的 `TypeError: n is not a function`（`use-sync-external-store` 跨块调用 `require("react")`），移除 `rolldownOptions.output.codeSplitting` 中的 `includeDependenciesRecursively: false` 与 `maxSize: 800_000` 强制切分，并将 `scheduler`、`use-sync-external-store` 归入 `vendor-react`、移除易造成循环依赖的独立 `vendor` 兜底组（`chunkSizeWarningLimit: 1200`）。修复后宿主机 `vite preview`（Framework & Full）及容器化镜像均消除运行时异常。
2. **备选源版本与摘要对比（`linux/amd64`）**：
   - 备选镜像：`public.ecr.aws/docker/library/node:24-alpine`（此前已在第 5.3 节使用）。
   - 实测 `docker buildx imagetools inspect public.ecr.aws/docker/library/node:24-alpine`：OCI Index 摘要 `sha256:deb5d6677935319519001805859a80efb24b45a7e9e291f574809f3b938eba6f`，`linux/amd64` 平台清单摘要 `sha256:315dfd2667ee8871f17e3ff68ceb3712a85c42f50356853103d1d341e7b5fb70`（`alpine:3.25`，构建来源 `https://github.com/nodejs/docker-node.git#b2c4882ec26580c99b471818debd76e04aac40d7:24/alpine3.25`，创建时间 `2026-12-16T02:46:13Z`）。
   - `mcr.microsoft.com/dotnet/sdk:10.0`：Index `sha256:1c547a334138af68cb39bc40ac7cb312d805818994691ac7bd4548340947a0fa`（`linux/amd64`: `sha256:d97ec65b2aa644215bf7954983929c7df708af88ee8a96ca4e2cbfc76c7a627d`）。
   - `mcr.microsoft.com/dotnet/aspnet:10.0`：Index `sha256:a84a78a01d38f9fe54058562a507c0fc24f9193625a4d3df124755a985d14d72`（`linux/amd64`: `sha256:8850e59268a8e50d507500e90c0963a81fb85373e00755c89c50aa0984e2adc5`）。
   - **索引与批准状态差异说明**：因本机无法连通 `registry-1.docker.io`，无法在线获取 `docker.io/library/node:24-alpine` 的实时 Index/平台清单摘要进行逐字节比对，不能宣称与 Docker Hub 实时一致；`public.ecr.aws/docker/library/node:24-alpine` 具备明确 `nodejs/docker-node` OCI 来源注解，仅作为显式 `--build-arg NODE_IMAGE=...` 的受控备选路径，**未经审批前不得升格为默认正式发布路径**。

### 6.3 最终候选验收矩阵（DK-01 ~ DK-04）

- **冷环境依据**：DK-01 与 DK-02 在最终候选（含 `src/web/vite.config.ts` 修复）上分别新建完全隔离的 `docker-container` builder（`ea-s4-02-dk01-final`、`ea-s4-02-dk02-final`，使用全新空 BuildKit 缓存卷并加 `--no-cache --pull`，不依赖共享缓存或预拉基础镜像；验收完成后已清理临时 builder，未清理共享缓存）。

| 用例 | 预期 | 实际 | 状态 | 证据 |
| :--- | :--- | :--- | :---: | :--- |
| **DK-01 默认源冷构建** | 隔离冷环境按默认 `NODE_IMAGE=node:24-alpine` 执行构建，记录解析与结果 | 最终候选在 `ea-s4-02-dk01-final` 中 `docker.io/library/node:24-alpine` 于 `load metadata` 失败（`Head "https://registry-1.docker.io/v2/library/node/manifests/24-alpine": dial tcp 162.125.80.5:443: connect: connection refused`，退出码 `1`，并发的 MCR 请求被 `CANCELED`）；此前在 `ea-s4-02-dk01`（`i/o timeout`）及默认入口 `docker build -f deploy/Dockerfile`（`not found`）均退出 `1` | **FAIL**（默认源受阻） | `App_Data/s4-02/dk01-default-cold-fw.log`、`App_Data/s4-02/dk01-default-cmd.log` |
| **DK-02 备选源冷构建** | 独立冷环境显式指定 `NODE_IMAGE=public.ecr.aws/docker/library/node:24-alpine` 与 `INCLUDE_EXAMPLE_MODULES=false` 构建成功 | 退出码 `0`。在 `ea-s4-02-dk02-final` 冷拉取 ECR Node（`sha256:deb5d66...`）、MCR SDK（`sha256:1c547a3...`）、MCR ASP.NET（`sha256:a84a78a...`）；`npm ci`、`npm run build:framework`（3928 modules → `dist-framework`）、`dotnet restore`（`nuget.config`）、`dotnet publish -p:IncludeExampleModules=false -p:MigrationSet=Framework` 全部成功；生成最终框架版镜像 `enterprise-admin:s4-02-dk02-fw`（Manifest `sha256:972e69e6d0044c4d81e615d3215882772d4fdb7a88959c01c3f2f298d975c114`，Config ID `sha256:8a2b62f354dc7ef3e693dbf84f62fdf027dc98ceed72e75d10f91df2ea6e7270`，Size `109005908`） | **PASS** | `App_Data/s4-02/dk02-ecr-cold-fw.log` |
| **DK-03 镜像运行验证（框架版）** | 启动框架版镜像，连隔离 PostgreSQL 16 按正式流程迁移初始化空库；就绪、同源前端真实渲染、测试账号登录并访问授权页面 | 1) **数据库与初始化**：独立 `docker pull postgres:16-alpine` 成功（`sha256:e7642ac3e515e24afb33f63eb6a21f3326e4c0ae6110129f5ef206ee48502c93`，PG 16.16）；缺库 `--migrate` 拒迁（exit 139）；空库 `--migrate` x2 共 **6 条**（至 `20261217062934_FrameworkNotificationMessages`），0 张示例表；`--bootstrap-admin` 一次成功二次拒绝；`--init-menus` 幂等（`1\|47\|41`）。<br>2) **容器就绪与 API**：非 root UID `1654`，`/health/live` & `/health/ready` 200；`/permissions/roles` 返回 `200 text/html`、匿名 `/api/v1/roles` 401、Cookie/CSRF 登录 200、`/api/v1/roles` 200、`/api/v1/audit-events` 403、`/api/v1/expenses` **404**、私有文件探针 404、重启会话保持 200。<br>3) **同源前端真实渲染与登录**：无头 Chromium 访问 `http://localhost:18082/login` 真实渲染登录表单（仅登录前未认证探活 `/api/v1/auth/me` 产生预期 401），以引导账号登录并进入 `/permissions/roles` 渲染 `SystemAdmin`（`rootTextLen=209`，登录后控制台错误 `0`、未捕获异常 `0`、5xx `0`） | **PASS** | `App_Data/s4-02/pg-pull-probe.log`、`App_Data/s4-02/dk03-dk04-smoke.log` |
| **DK-04 范围回归（含示例版）** | 拓扑与依赖不扩张，Framework 0 示例泄漏；同步补跑 Full 版镜像构建与冒烟 | 1) 拓扑仍为单容器同源托管（UID 1654，0 新增运行依赖）；`/app` 71 项，Framework `/app/wwwroot` 177 文件（56 JS chunk，示例关键字扫描 `LEAKS=0`） vs Full 204 文件（65 JS chunk，5 个示例文件）；对比 S3 镜像 `sha256:5a472ab...` 未引入示例耦合。<br>2) Full 回归构建 `enterprise-admin:s4-02-dk04-full`（Manifest `sha256:5804cd6822c14447891a8ccede8cb3ab43cb94f2f9c3eae46dae27f8685ca4f6`，Config ID `sha256:7aade6ac0f6ec014a3d776e706bff3970e38dbb4d97dc08461028b1e504fffb0`，Size `109197402`）退出 `0`；PG 16 空库迁移 **16 条**（至 `20261217062449_NotificationMessages`，2 张示例表）；`1\|60\|41`；API `/api/v1/expenses` 403、`/api/v1/audit-events` 403、重启会话 200；无头 Chromium 访问 `http://localhost:18083/login` 登录并渲染 `/permissions/roles` 通过（`rootTextLen=209`，登录后控制台错误/页面异常/5xx 均为 `0`） | **PASS** | `App_Data/s4-02/dk04-ecr-full.log`、`App_Data/s4-02/dk03-dk04-smoke.log` |

### 6.4 实际执行命令与脱敏日志索引

- 复现默认构建：`docker build -f deploy/Dockerfile -t enterprise-admin:s4-02-default-repro --progress=plain .`（`exit 1`，`App_Data/s4-02/repro-default-cmd.log`）
- 宿主机前端生产构建与预览渲染检查：`npm --prefix src/web run build:framework && npm --prefix src/web run build` + Playwright Chromium 校验 `dist-framework` 与 `dist`（`exit 0`，`errs: []`）
- DK-01 默认源冷构建（最终候选）：`docker buildx build --builder ea-s4-02-dk01-final --platform linux/amd64 --no-cache --pull --load --build-arg INCLUDE_EXAMPLE_MODULES=false -f deploy/Dockerfile -t enterprise-admin:s4-02-dk01-fw --progress=plain .`（`exit 1`，`App_Data/s4-02/dk01-default-cold-fw.log`）
- DK-02 ECR 备选源冷构建（最终候选 Framework）：`docker buildx build --builder ea-s4-02-dk02-final --platform linux/amd64 --no-cache --pull --load --build-arg NODE_IMAGE=public.ecr.aws/docker/library/node:24-alpine --build-arg INCLUDE_EXAMPLE_MODULES=false -f deploy/Dockerfile -t enterprise-admin:s4-02-dk02-fw --progress=plain .`（`exit 0`，`App_Data/s4-02/dk02-ecr-cold-fw.log`）
- DK-04 ECR 回归构建（最终候选 Full）：`docker buildx build --builder ea-s4-02-dk02-final --platform linux/amd64 --no-cache --load --build-arg NODE_IMAGE=public.ecr.aws/docker/library/node:24-alpine --build-arg INCLUDE_EXAMPLE_MODULES=true -f deploy/Dockerfile -t enterprise-admin:s4-02-dk04-full --progress=plain .`（`exit 0`，`App_Data/s4-02/dk04-ecr-full.log`）
- 数据库镜像冷拉取探测：`docker pull postgres:16-alpine`（`exit 0`，`App_Data/s4-02/pg-pull-probe.log`）
- DK-03 & DK-04 隔离 PG 16 与无头浏览器冒烟：`pwsh -NoProfile -File App_Data/s4-02/smoke-dk03-dk04.ps1`（`exit 0`，`App_Data/s4-02/dk03-dk04-smoke.log`）
- 脚本语法校验：`docker run --rm -v "${PWD}/deploy/verify-production-image.sh:/check.sh:ro" --entrypoint bash enterprise-admin:s4-02-dk02-fw -n /check.sh`（`exit 0`）

### 6.5 S4-02 结论与最小补验步骤

- **三条分项结论**：
  1. **默认源构建**：**FAIL** — 失败环节为 `docker.io/library/node:24-alpine` 元数据拉取（当前网络受阻/连接被拒），并非 `.NET`、npm、NuGet 或编译失败。
  2. **备选源构建**：**PASS** — **备选路径已验证，默认路径仍受阻**。使用 `NODE_IMAGE=public.ecr.aws/docker/library/node:24-alpine` 在冷环境下双版均构建成功；若发布要求默认源成功，Docker Hub 连通性仍是阻塞项；未获明确批准前，不将 ECR 备选源自动升格为正式默认发布路径。
  3. **镜像启动与运行时验证**：**PASS** — 数据库依赖 `postgres:16-alpine` 拉取、框架版/全量版独立迁移、一次性引导、幂等菜单初始化、非 root（UID 1654）、`/health/live` & `/health/ready`、API 鉴权隔离、重启会话保持以及同源 Chromium 真实登录和授权页面渲染均通过（注：前序 Vitest 并发执行中并发通知模块的 `AnnouncementDraftModal.test.tsx` 曾出现单条 15000ms 超时，非本模块及 `vite.config.ts` 变更）。
- **S4-02 综合判定**：**未通过（默认源构建受阻，备选路径与运行时全链路已通过）**。
- **最小补验步骤**：
  1. 在具备 Docker Hub 连通性的网络或正式审批采用 `NODE_IMAGE=public.ecr.aws/docker/library/node:24-alpine` 后，复跑默认源冷构建：
     ```powershell
     docker buildx build --load --platform linux/amd64 --no-cache --pull --build-arg INCLUDE_EXAMPLE_MODULES=false -f deploy/Dockerfile -t enterprise-admin:framework-default --progress=plain .
     ```

---

## 7. 2026-12-18 F11/F12/F13 合并后功能验证报告（`s4/integration` @ `1b2fcd1`）

### 7.1 被验候选、构建组合与隔离环境清单

- **集成分支与完整 HEAD**：`s4/integration` @ `1b2fcd1e6a58bc4dfc643b8fb24908b594b5b145`（基于共同基线 `main` @ `a50e9fdecf7665ac26fa07154d1cb3b82bed7a29`）。
- **并入分支提交核对**（`git diff a50e9fd..1b2fcd1`）：
  - F11（Audit）：`s4/f11-audit`（`d214c2c`，merge `d170e2b`）
  - F12（Monitoring）：`s4/f12-monitoring`（`b956346` + migration rebase `17dd4b6`，merge `b2add38`）
  - F13（Scaffold）：`s4/f13-scaffold`（`5ac35c8`，merge `1b2fcd1`）
  - 进入验证前工作区脏状态：`git status --short` 为 `0` 行；除 `src/web` 同步了锁定版本的本地 `node_modules` 与 `App_Data/s4-verify/` 本地验证证据（已 gitignore）外，未修改任何产品源码或已发布迁移。
- **构建组合**：
  - **Framework（无示例模块）**：`-c Release -p:CI=true -p:IncludeExampleModules=false -p:MigrationSet=Framework -p:OpenApiGenerateDocumentsOnBuild=true`，前端 `npm run build:framework`。
  - **Full（含示例模块 Expenses/Assets）**：`-c Release -p:CI=true -p:IncludeExampleModules=true -p:MigrationSet=Full -p:OpenApiGenerateDocumentsOnBuild=true`，前端 `npm run build`。
- **隔离运行拓扑**：独立 PostgreSQL 16.16（`TZ=UTC`，`127.0.0.1:55618`）、私有 `Storage` / `App_Data` 目录、真实 API/Worker 进程（端口 `51618`/`51620`/`51621`）及 Chromium 浏览器；使用普通用户（`emp.a`）、有任务权限但收回下载结果权限的用户（`job_nodl_u`）、运维用户（`ops_u` / `ops_viewer_u`）、审计用户（`auditor`）及组合权限账号（`ops_auditor_u`）做对照，未用超管替代权限隔离验证。
- **不覆盖范围**：按任务边界不验 Docker 镜像源、完整灾备、Data Protection、MFA 或远程 CI 门禁。

### 7.2 分项验证结果矩阵

> 状态说明：`PASS` = 当前集成候选实测通过；`FAIL` = 实际不符、契约漂移或必需功能/门禁未通过；`SKIP` = 受限于拓扑/前置脚本或未触发特定实测分支；`N/A` = 任务边界明确不覆盖。

| 用例 | 候选 SHA/工作区与构建组合 | 数据库起点 | 操作 | 预期 | 实际 | PASS/FAIL/SKIP/N/A | 证据 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| M00-01 候选与合并差异核对 | `1b2fcd1e6a58bc4dfc643b8fb24908b594b5b145`（`D:\Demo\EnterpriseAdmin-s4-integration`，Framework & Full 源码） | N/A | 核对三分支提交、`FrameworkMigrations`/`Migrations`、两个 `AppDbContextModelSnapshot.cs`、`ModuleManifest.cs`、前端路由/菜单与 `dotnet ef migrations has-pending-model-changes` | F11/F12/F13 改动完整进入，无重复迁移/冲突菜单，双版模型与迁移快照同步 | F11/F12/F13 迁移与清单均完整并入；Framework 与 Full 的 `ef migrations has-pending-model-changes` 均 exit `0`（无待迁移变更） | PASS | `App_Data/s4-verify/build-fw.log`、`build-full.log`、`ef-pending-fw.log`、`ef-pending-full.log` |
| M00-02 OpenAPI 快照与前端生成契约同步 | `1b2fcd1`（Framework & Full MSBuild OpenAPI 输出 vs `src/web` 提交文件） | N/A | 对比构建生成的 OpenAPI 文档与已提交的 `src/web/openapi*.json`、`openapi*.generated.ts` 及 `src/web/src/api/contractCheck*.ts` | 已提交 OpenAPI、生成 TS 类型与契约检查覆盖 F11/F12 新增端到端契约且无漂移 | 框架版快照 `84` paths / `103` schemas 少于实测构建 `94` / `133`；全量版 `97` / `119` 少于实测 `107` / `149`（均缺 10 个 F11/F12 endpoint 与 30 个 schema）；`contractCheck.ts` 对 F11/F12 无断言 | FAIL | `git diff a50e9fd..1b2fcd1`、`build-fw.log`、`build-full.log` |
| M00-03 双版空库正式初始化 | `1b2fcd1`（Framework & Full） | 空库 `s4_m00_fresh_framework`、`s4_m00_fresh_full` | 依次执行 `--migrate`、`--seed`、`--bootstrap-admin`（连跑 2 次）、`--init-menus --preview`、`--init-menus`（幂等 2 次），核对表行数与内置角色授权 | 二次引导被拒；preview 不写库；初始化幂等；无 F12/F11 默认越权或自动 `audit.read` 授予 | Framework：`1` user、`10` migrations、`0` 示例表、`4` S4 表、`5` F12 菜单、`0` auto grants、`0` non-Auditor `audit.read`；Full：`1` user、`20` migrations、`2` 示例表、`4` S4 表、`5` F12 菜单、`0` auto grants；双版 2nd bootstrap 均 exit `1`，preview 写 `0` | PASS | `App_Data/s4-verify/m00-db-fw.log`、`App_Data/s4-verify/m00-db-full.log` |
| M00-04 从共同基线代表性库升级 | `1b2fcd1`（由 `main@a50e9fd` 升级，Framework & Full） | 基线升级库 `s4_m00_upgrade_framework`（`8 -> 10`）、`s4_m00_upgrade_full`（`18 -> 20`） | 先在基线建立用户、角色、自定义岗位菜单（`基线自定义岗位标题`）、审计/任务（`77`）及文件/引用，再升级到候选并 `--init-menus` | 业务数据零丢失、历史记录兼容、已有定制菜单与角色不丢失且不新增 F11/F12 越权授权 | 双版均 `lostRows=0`、`newGrants=0`、`newRoleMenus=0`、`customPosMenu=基线自定义岗位标题:77`、历史任务 `RetryGeneration=1, LastRetryById=NULL`、`4` 个 S4 表、`5` 个 F12 菜单 | PASS | `App_Data/s4-verify/m00-db-fw.log`、`App_Data/s4-verify/m00-db-full.log` |
| M01-01 CSV 导入全链路（入队状态不冒充成功、产物下载、真实失败与手动重试） | `1b2fcd1`（Framework API + Worker，`127.0.0.1:51618`） | `s4_live_fw`（PostgreSQL） | 1) Phase1（`EnableServer=false`）确认导入校验入队态；2) Phase2（`EnableServer=true`）停用部门制造真实失败后再手动 `POST /jobs/{id}/retry` 重试，授权下载结果 CSV | 入队时 `businessOutcome=EnqueuedPending`；失败与重试两条 attempt 各有独立 `executionId` 与递增 `retryGeneration` 且关联同一确认审计事件；授权可下载产物，`job_nodl_u` 仅看列表（`403` 下载） | 入队：`jobStatus="Pending"`, `businessOutcome="EnqueuedPending"`, `auditEventId=01a28856-6347-7508-ac3b-3293bdf0103b`；Attempt 1 失败（`retryGeneration=1`, `executionId=01a28857-77f3-...`）-> 重试 Attempt 2 成功（`retryGeneration=2`, `executionId=01a28857-9b98-...`）并成功下载 CSV；`job_nodl_u` 查看 `200`（`canDownloadResult=false`）、下载 `403` | PASS | `App_Data/s4-verify/phase1-live-2.log`、`phase2-live.log`、`m01-live.log` |
| M01-02 定时公告触发、真实收件、撤回/取消/失败及历史未关联 | `1b2fcd1`（Framework API + Worker） | `s4_live_fw` | 触发定时公告，核对 `emp.a` 站内信与附件下载；另测撤回后附件 404、取消运行、无收件人失败运行及基线历史无关联记录 | 正常触发生成 `Published` 运行记录、版本与投递任务，真账号可读可下载；撤回/取消/失败不假成功；历史未关联不猜测 | `run1Status="Published"`、`publishedVersion` 与 `deliveryJobId` 匹配、`emp.a` 读取并 `200` 下载附件；撤回后 `Withdrawn` 且附件 `404`；取消=`Cancelled`；无收件人=`Failed`（`NO_RECIPIENTS`）；基线遗留记录=`Unrecorded` | PASS | `App_Data/s4-verify/phase2b-live.log`（`M01-2`） |
| M01-03 事务回滚与异常/日志脱敏 | `1b2fcd1`（Framework API + Worker） | `s4_live_fw` | 触发已暂存变更后失败的批处理任务，含合成敏感串 `SYNTH_SENSITIVE_MARKER_8899`，在独立会话与服务日志核对 | 变更全部回滚且无成功审计；任务详情、审计详情、持久字段及普通日志均不泄露原始异常/敏感标记 | 回滚核对 `rbPos01=0`、`rbSuccessAudit=0`；`/audit` 与 `/jobs` 均返回安全摘要 `"后台任务执行异常，请根据 TraceId 查看服务端运行日志"`，`auditDetailLeakedMarker=false`、`SERVER_LOG_SYNTH_LEAKS=0` | PASS | `App_Data/s4-verify/phase2-live.log`（`M01-3a`）、`phase2b-live.log`（`M01-3b`） |
| M01-04 审计查询与跨权限隔离 | `1b2fcd1`（Framework API） | `s4_live_fw` | 测试 `action` 包含、`traceId` 精确匹配、UTC 边界与校验错误码、分页不重不漏、`refType` 白名单，及 `auditor` / `emp.a` / `ops_u` 访问隔离 | `traceId` 仅精确匹配；超限/倒序报对应错误码；`auditor` 查业务/附件详情返回 `Restricted` 且直接调业务端点 `403`/`404`；`emp.a`/`ops_u` 调审计 `403` | `actionContainsCount=7`、`traceExactCount=3`、`tracePartialCount=0`、`utcExactHit=true`、`AUDIT_INVALID_RANGE`、`AUDIT_RANGE_TOO_LARGE`、`AUDIT_REFERENCE_INVALID`；`auditor` 对 batch/result/announcement 返回 `Restricted`、`emp.a`/`ops_u` 全 `403` | PASS | `App_Data/s4-verify/phase2b-live.log`（`M01-4`） |
| M02-01 采样语义（首次前未知、零积压、PG 中断陈旧不刷时间、未配置源不伪造） | `1b2fcd1`（Framework API，`EnableServer=false` 后停止 `ea-s4-verify-pg`） | `s4_live_fw` | 1) 首次采样前查概况；2) 首次采样得零积压；3) 造 5 条积压后停止 PG 对比 `/health/live`、`/health/ready` 与概况 | 首次前为 `NotCollected`；未配置外部源保持 `NotConfigured`；PG 中断时 `/health/live`=`200`、`/health/ready`=`503`，概况保留陈旧积压且不刷新 `lastSuccessAtUtc` | 首次前 4 组信号全 `NotCollected`，3 个外部源 `NotConfigured`；首次采样 `pendingTotal=0`；造积压 `5` 后停 PG：`live=200`、`ready=503`、`database.status="Failed"`、`backgroundProcessing.status="Failed"`、保留 `pendingTotalCount=5` 且 `lastSuccessAtUtc` 保持 `2026-12-18T08:48:22.0258501Z` 未刷新 | PASS | `App_Data/s4-verify/phase1-live-2.log` |
| M02-01b 零流量窗口（`NoTraffic`）实机运行时观测 | `1b2fcd1`（Framework API） | `s4_live_fw` | 核对无流量窗口错误率不伪造零值 | 运行态实测在零请求窗口观测到 `NoTraffic` 且 `apiErrorRate=null` | 代码检查（`RuntimeHttpMetricsStore.cs:106-108`、`MonitoringSnapshotStore.cs:93`、`MonitoringSamplerService.cs:759-782`）确认零请求返回 `NoTraffic`/`null`，但本次脚本登录查接口即计入请求（`totalRequests=22`），未实机捕获纯零流量窗口 | SKIP | `RuntimeHttpMetricsStore.cs:106`、`MonitoringSamplerService.cs:759` |
| M02-02 Worker 状态与可执行/退避积压区分 | `1b2fcd1`（Framework，`EnableServer=false` vs `true`） | `s4_live_fw` | 在 `EnableServer=false` 下同时构造立即执行任务（`4`）与延迟/退避任务（`1`）；检查长租约卡死标记与拓扑限制 | `pendingTotalCount` 与 `executableNowCount` 明确分离；健康长任务不误判卡死 | `workerState="ServerDisabled"`、`pendingTotalCount=5`、`executableNowCount=4`、`waitingRetryBackoffCount=1`、`leaseExpiredAvailable=false`（单进程 Hangfire 拓扑未暴露独立租约过期计数，无法脱离 API 单独停 Worker） | PASS | `App_Data/s4-verify/phase1-live-2.log`（`M02-2`） |
| M02-03 告警去重、确认不假恢复、故障不假恢复、真实恢复及鉴权 | `1b2fcd1`（Framework API + Worker） | `s4_live_fw` | 设 `jobs.executable_backlog` 阈值 `1`/连续 `2`，连续 4 次超限采集；无权号尝试确认；`ops_u` 确认后再采样与停规则；恢复 Worker 排空队列后重采 | 连续超限仅 1 条 `Active` 告警；无权 `403`；确认后仍超限或停 PG 均不变成 `Resolved`；Worker 清空积压后变为 `Resolved` 且写 `resolvedAtUtc` | 仅产生 1 条 `alertId=01a28856-7448-...`；`emp.a`/`auditor`/`ops_viewer_u` 确认 `403`；确认后仍超限与停 PG 保持 `Acknowledged`（`resolvedAtUtc=null`）；Worker 恢复且 `executableNowCount=0` 后自动变为 `Resolved`（`resolvedAtUtc=2026-12-18T08:49:24.50247Z`） | PASS | `App_Data/s4-verify/phase1-live-2.log`、`phase2b-live.log`（`M02-3c`） |
| M02-04 跨模块联动：F12 → F10 / F11 浏览器跳转与隔离 | `1b2fcd1`（Framework 浏览器实测 `127.0.0.1:51618`） | `s4_live_fw` | 使用 `ops_auditor_u`（兼具运维与审计权）、`ops_u`（仅运维权）、`auditor`（仅审计权）验证运行概况→任务列表、告警抽屉→F11 审计详情联动及深链接权限隔离 | 1) F12 概况→F10 任务列表直达；2) F12 告警抽屉可直达 F11 审计同对象；3) 无审计权运维号入口与直连 `/audit` 均不泄露审计/任务数据 | 1) `/operations/monitoring` → `/jobs` 成功；2) **告警抽屉仅有占位提示 `审计与追踪关联（F11 预留）`，可点击跳转链接数为 `0`**（`MonitoringQueryAndAlertService.cs:558` `AuditDetailLinkEnabled = false`，`AlertDetailDrawer.tsx:254-277` 未接链接）；3) 手动直连 `/audit?refType=backgroundJob&refId=...` 匹配正确，`ops_u` 无审计菜单且直连显示 403，`auditor` 访问 `/operations/monitoring` 显示 403 | FAIL | `App_Data/s4-verify/browser-m01-m02-report.json`、`MonitoringQueryAndAlertService.cs:558`、`AlertDetailDrawer.tsx:254` |
| M03-01 CLI 预览、确定性与负例拦截 | `1b2fcd1`（临时副本 `D:\Demo\_s4-verify-tmp\f13-copy`） | N/A | 同一 spec/版本对比 `preview`/无 `--apply` 写盘数、两次 `--apply` 字节差异；分别用已存在文件、重复路由 `/operations/monitoring`、重复组件键 `MonitoringOverviewPage`、越界命名空间 `..\escaped` 及目录联接测试 | 默认/preview 0 落盘；两次 `--apply` 产物与清单完全一致；负例全拒绝（exit `1`）且磁盘原文件 0 修改 | `preview` 与无 `--apply` 写 `0` 个文件；两次 `--apply` 生成 `16` 个完全一致文件（`BYTE_DIFFS=0`）；5 个负例全部 exit `1` 且磁盘无残留/越界写入 | PASS | `App_Data/s4-verify/f13-*.json` |
| M03-02 官方示例模板唯一索引编译缺陷（`unique: true`） | `1b2fcd1`（临时副本应用 `docs/examples/scaffold-sample.spec.json`） | N/A | 按文档在临时副本生成官方样例 `docs/examples/scaffold-sample.spec.json`（含 `"unique": true`）并执行 `dotnet build` | 生成代码直接通过 C# 编译 | 编译失败：`SampleContractService.cs(170,95): error CS0103: 当前上下文中不存在名称“valRef”`（根因：`scripts/scaffold/templates/backend.mjs:466,471` 模板误写 `'{{{valRef}}}'` 缺 `$`） | FAIL | `App_Data/s4-verify/f13-build-full.log`、`scripts/scaffold/templates/backend.mjs:466`、`docs/examples/scaffold-sample.spec.json` |
| M03-03 生成模块实际接入、CRUD/并发/数据范围/审计与构建隔离 | `1b2fcd1`（临时副本使用去 `unique` 的样例并手工对齐 `Migrations/AppDbContextModelSnapshot.cs`） | `s4_f13_copy`（PostgreSQL） | 在临时副本注册生成模块、`--migrate`/`--seed`/`--init-menus`，分别测无权（`emp.a`）、越权部门 B 与授权账号全 CRUD、并发 `409`、审计事件、UI 列表/抽屉，再测排除样例（Framework）及彻底移除 | 1) 文档 `dotnet ef migrations add` 自动同步正确快照；2) 注册不自动赋权；3) 授权链路/409/数据范围/审计正常；4) Framework 与移除后无残留契约；5) 原集成分支 0 污染 | 绕过 `unique` 缺陷与 `ef migrations add` 默认写错 `FrameworkMigrations` 快照的文档缺失后：Full/FW 构建与 `check:modules`（Full `23`->移除后 `22` routes；FW `18` routes，0 泄漏）通过；`--init-menus` `autoGrants=0`、`emp.a` `403`、Dept B `404`、409=`SAMPLE_CONTRACT_VERSION_CONFLICT`、5 条审计动作落库、Chromium `/sample-contracts` 正常且移除后 `163/163` 单测、`0` 泄漏、原工作区 0 污染 | PASS（去 `unique` + 手工对齐快照条件） | `App_Data/s4-verify/f13-crud-report.json`、`f13-ui-report.json`、`f13-nounique-build-fw.log`、`f13-removal-checkmod-full.log`、`docs/module-scaffold.md:147` |
| M04-01 后端单元测试（Framework & Full） | `1b2fcd1` | 无库 | 执行 `dotnet test tests/EnterpriseAdmin.UnitTests/EnterpriseAdmin.UnitTests.csproj`（分别传 `IncludeExampleModules=false` 与 `true`） | 全部通过且无跳过 | Framework：`93` passed / `0` failed / `0` skipped（exit `0`）；Full：`163` passed / `0` failed / `0` skipped（exit `0`） | PASS | `App_Data/s4-verify/unit-fw.trx`、`App_Data/s4-verify/unit-full.trx` |
| M04-02 PostgreSQL 真实集成测试（Framework & Full） | `1b2fcd1` | `s4_int_fw`、`s4_int_full`（迁移后） | 执行 `dotnet test tests/EnterpriseAdmin.IntegrationTests/EnterpriseAdmin.IntegrationTests.csproj`（真实 `TEST_POSTGRES_CONNECTION`） | 全部通过且无跳过 | **双版均 2 项失败**（exit `1`）：Framework `43` passed / `2` failed / `0` skipped；Full `72` passed / `2` failed / `0` skipped（`JobResultTests` 期望原始异常串 `"write interrupted"`，实际因 F11 `SafeErrorSummary` 返回通用摘要；`PositionTransferTests:162` `Assert.Single` 实际返回 2 条错误） | FAIL | `App_Data/s4-verify/int-fw.trx`、`App_Data/s4-verify/int-full.trx`、`JobResultTests.cs:59`、`PositionTransferTests.cs:162` |
| M04-03 前端静态检查、单测与双版构建 | `1b2fcd1`（`src/web` & `tests/e2e`） | N/A | 执行 `npm run check:i18n`、`npm run lint`、`npm run typecheck`、`npm run typecheck:framework`、`npx vitest run --pool=forks --no-file-parallelism`、`npm run build:framework`、`npm run build`、`check-modules.mjs`、`tests/e2e` `typecheck` | 所有静态检查、单测与模块契约均 exit `0` | `check:i18n` **exit `1`**（`MonitoringOverviewPage.tsx:259:26` 与 `:377:82` 含 2 处硬编码文本）；其余全部 exit `0`（`lint` 0 错、`typecheck` 双版 + e2e 通过、`vitest` `15` 文件 `48/48` 通过、`build:framework` `3922` 模块 0 示例泄漏、`build` `3960` 模块、`check:modules` 双版通过） | FAIL | `App_Data/s4-verify/check-i18n.log`、`web-vitest.log`、`web-build-fw.log`、`check-modules-fw.log` |
| M04-04 默认 Playwright E2E 回归（Framework，含真实链路与 Mock 用例分列） | `1b2fcd1`（Framework，`127.0.0.1:51621`） | `enterprise_admin_framework_e2e` | 运行 `tests/e2e` 默认配置 `npx playwright test`（Framework 模式，6 个 spec 文件共 24 用例） | 全量通过 | **18 passed / 6 failed / 0 skipped / 0 flaky（exit `1`，10.1m）**。<br>• Mock 控件测试（`role-grants.spec.ts` `5/5`、`system-settings.spec.ts` `3/3`）：全通过；<br>• 真实站内用例：`personal-center` `5/5`、`s1-positions-and-files` `3/3`、`s2` `1/3`、`s3-acceptance` `1/5`（失败：`s2.spec.ts:43` 查询按钮文本含空格 `"查 询"`、`s2.spec.ts:134` 收件箱确认文案未见、`s3-acceptance` `V01/V05/V06/V07` 仍依赖已移除的 `/api/v1/schedules` 405 与 `/operations/schedules`） | FAIL | `App_Data/s4-verify/pw-fw-default.log`、`App_Data/s4-verify/pw-fw-results.json` |
| M04-05 站内 F11/F12/F13 专项链路与 Docker/外部门禁范围 | `1b2fcd1` | `s4_live_fw`、`s4_f13_copy` | 专项 Browser 核对 F11 详情抽屉/任务尝试、F12 概况→任务列表及隔离、F13 授权 CRUD 与页面渲染 | 本次集成专项浏览器与接口链路跑通；Docker 镜像/灾备/DP/MFA/远程门禁按要求不验 | 任务触发 → 真实失败重试 → F11 审计尝试记录与权限隔离跑通；F13 授权 CRUD+UI 跑通；Docker/灾备/DP/MFA/远程门禁按要求 `N/A` | PASS（专项链路）/ N/A（超纲项） | `App_Data/s4-verify/browser-m01-m02-report.json`、`f13-ui-report.json` |

### 7.3 阻塞项最短复现、遗漏补验条件与修复定位

1. **F12 → F11 审计跳转未接线（M02-04 FAIL）**
   - **最短复现**：使用同时拥有 `monitoring.read` 与 `audit.read` 的账号访问 `/operations/alerts`，打开任意告警详情抽屉，可见 `审计与追踪关联（F11 预留）` 文案，无任何指向 `/audit?...` 的可点击链接或按钮（`linkCount = 0`）。
   - **建议修复位置**：`src/server/EnterpriseAdmin.Api/Modules/Monitoring/MonitoringQueryAndAlertService.cs:558`（启用 `AuditDetailLinkEnabled` 及目标路由参数）与 `src/web/src/features/monitoring/components/AlertDetailDrawer.tsx:254-277`（补充跳往 `/audit?refType=...&refId=...` 或 `/audit?traceId=...` 的条件渲染入口）。
2. **F13 脚手架模板 `unique: true` 编译报错与快照文档陷阱（M03-02 FAIL）**
   - **最短复现**：执行 `node scripts/scaffold/cli.mjs generate --spec docs/examples/scaffold-sample.spec.json --output <tmp-copy> --apply` 后按文档接入并运行 `dotnet build`，触发 `SampleContractService.cs(170,95): error CS0103`。
   - **建议修复位置**：`scripts/scaffold/templates/backend.mjs:466,471`（修正 `'{{{valRef}}}'` 缺失 `$` 导致的字面量输出），并在 `docs/module-scaffold.md:147` 补充 Full 版 `AppDbContextModelSnapshot` 路径说明（否则 `ef migrations add` 会更新 `Data/FrameworkMigrations` 快照）。
3. **OpenAPI 快照、前端 `check:i18n` 与现有回归集失败（M00-02 / M04-02 / M04-03 / M04-04 FAIL）**
   - **最短复现与修复建议**：
     - 重新生成并提交 `src/web/openapi.framework.json`、`src/web/openapi.json`、`src/web/src/api/openapi*.generated.ts`，并在 `src/web/src/api/contractCheck.ts` 补充 F11/F12 DTO 断言；
     - 修复 `src/web/src/features/monitoring/pages/MonitoringOverviewPage.tsx:259` 与 `:377` 的 2 处硬编码文本以通过 `npm run check:i18n`；
     - 同步 `tests/EnterpriseAdmin.IntegrationTests/JobResultTests.cs:59`（适配 F11 `SafeErrorSummary` 脱敏输出）、排查 `PositionTransferTests.cs:162`，并更新 `tests/e2e/specs/s2.spec.ts` 与 `s3-acceptance.spec.ts` 中已废弃的 `/api/v1/schedules` / `/operations/schedules` 用例；
     - `M02-01b`（`NoTraffic`）最小补验条件：在仅启用定时采样、尚未发起任何登录/API 请求的隔离实例上先等待一次后台采样落盘，再以首请求查询概况接口验证首条采样窗口呈 `NoTraffic` 且 `apiErrorRate=null`。

### 7.4 分模块与合并后总判定

- **F11（审计与追踪）**：**基本功能 PASS（集成契约与回归门禁存在关联缺陷）** — 任务尝试/重试、定时公告/附件/撤回、事务回滚与日志脱敏、UTC/TraceId 过滤及权限隔离实测全部通过；但已提交 OpenAPI/生成类型缺失 F11 契约，且现有集成测试 `JobResultTests` 未同步其 `SafeErrorSummary` 行为。
- **F12（运维监控与告警）**：**FAIL** — 采样（首次未知、停库陈旧不刷时间）、可执行/退避积压区分、告警去重/确认不假恢复/真实恢复及权限隔离实测通过；但 **F12 → F11 审计跳转未接线**（`AuditDetailLinkEnabled=false`），且 `MonitoringOverviewPage.tsx` 存在 2 处 `check:i18n` 硬编码失败与 OpenAPI 快照漂移（另 `NoTraffic` 仅由代码确认、未实机捕获纯零请求窗口，属 `SKIP`）。
- **F13（低风险模块脚手架）**：**FAIL** — CLI 确定性、preview 零写入、5 类负例拦截、移除干净及去 `unique` 后的端到端 CRUD/审计/UI/双版构建通过；但仓库自带官方示例 `docs/examples/scaffold-sample.spec.json` 因模板 bug（`backend.mjs:466,471`）无法通过 C# 编译，且迁移文档存在 `ModelSnapshot` 目标误导。
- **跨模块联动**：**FAIL** — 任务触发 → F11 审计、`auditor`/`ops_u`/`job_nodl_u` 隔离与 `/operations/monitoring` → `/jobs` 均通，但必备的 **F12 告警抽屉 → F11 审计详情跳转未实现**。
- **合并后总判定**：**未通过**（存在多个必验项 `FAIL`：F12→F11 联动缺失、F13 官方示例模板编译失败、OpenAPI/类型快照漂移、`check:i18n` 失败、PostgreSQL 集成测试 2 项失败及默认 Framework Playwright E2E 6 项失败；本结论不覆盖其余 S4 任务或生产发布门禁）。

---

## 8. 2026-12-18 缺陷修复与复验结果（s4/integration）

> **说明**：基于 `HEAD = 1b2fcd1e6a58bc4dfc643b8fb24908b594b5b145`（`D:\Demo\EnterpriseAdmin-s4-integration`）的本地未提交修复补丁复验，保持第 7 节历史判定不变；未执行自动 `git commit` / 推送 / 部署。

### 8.1 修复清单

1. **F12 → F11 审计详情联动接线 & `app_jobs_aggregate` 查询修复**
   - 后端：`src/server/EnterpriseAdmin.Api/Modules/Monitoring/Dtos/MonitoringDtos.cs`（扩展 `AuditCorrelationRefDto`：`AuditRefType`/`AuditRefId`/`AuditEventId`）、`MonitoringSamplerService.cs`（告警触发/恢复自动写入 `IAuditWriter` `AlertIncident` 审计事件；另修复 `app_jobs_aggregate` `.GroupBy` 后 `.OrderByDescending` 移至 `.ToListAsync(ct)` 后内存排序，消除 EF Core PostgreSQL LINQ 翻译异常）、`MonitoringQueryAndAlertService.cs`（`ResolveAuditCorrelationAsync` 真实查询并启用 `AuditDetailLinkEnabled`）。
   - 前端：`src/web/src/features/monitoring/types/index.ts`、`src/web/src/features/monitoring/components/AlertDetailDrawer.tsx`（基于 `hasPermission('audit.read')` 条件渲染 `[data-testid="alert-audit-detail-link"]` 跳转到 `/audit?eventId=...` 或 `/audit?refType=...&refId=...`，无 `audit.read` 时隐藏链接并提示）。
2. **F12 前端 `check:i18n` 修复**
   - `src/web/src/features/monitoring/pages/MonitoringOverviewPage.tsx` 及 `src/web/src/shared/i18n/locales/{zh-CN,en-US}/monitoring.ts`：消除硬编码文案，补齐 `overviewGeneratedHint`、`probeDurationWithMs` 与 F12→F11 关联键。
3. **F13 脚手架 `unique: true` 模板缺陷与快照文档**
   - `scripts/scaffold/templates/backend.mjs`：修正第 466/471/490/516 行 `'{{{valRef}}}'`/`'{{{localVar}}}'`/`'{{{valExpr}}}'` 字符串插值缺 `$` 导致的 C# 编译报错（`CS0103`）。
   - `docs/module-scaffold.md`：补充 `Data/Migrations` 与 `Data/FrameworkMigrations/AppDbContextModelSnapshot.cs` 字母序双快照同步说明。
4. **OpenAPI 快照、前端生成类型与契约检查同步**
   - 重新生成 `src/web/openapi.framework.json`、`src/web/openapi.json`、`src/web/src/api/openapi.framework.generated.ts`、`src/web/src/api/openapi.generated.ts`；在 `src/web/src/features/audit/types/index.ts` 与 `src/web/src/api/contractCheck.ts` 补齐 14 项 F11/F12 DTO 与关联字段编译期契约校验。
5. **PostgreSQL 集成测试同步与空行校验修复**
   - `src/server/EnterpriseAdmin.Api/Modules/Transfers/Services/PositionCsv.cs`（跳过空白行避免产生虚假双错误）与 `tests/EnterpriseAdmin.UnitTests/PositionCsvUnitTests.cs`（新增空行跳过单测）；
   - `tests/EnterpriseAdmin.IntegrationTests/JobResultTests.cs`（对齐 F11 `SafeErrorSummary.GenericJobExecutionFailure`）。
6. **Playwright E2E 与前端通知回执状态修复**
   - `src/web/src/features/notifications/components/AnnouncementDetailModal.tsx`（确认知悉 `onSuccess` 乐观更新列表/详情缓存并展示错误提示）与 `RecentAnnouncementsCard.tsx`（恢复 `dashboard-card-recent-announcements-error` / `-retry` 错误隔离块）；
   - `tests/e2e/specs/s2.spec.ts`（`/查\s*询/` 正则匹配）、`tests/e2e/specs/s3-acceptance.spec.ts`（V01/V05/V07 迁移至 `/jobs`、`/jobs/recurring` 与 `/api/v1/recurring-tasks` + `transfers`）。

### 8.2 复验执行摘要

| 验证项 | 范围 / 命令要点 | 实际结果 | 退出码 | 时效说明 |
| --- | --- | --- | --- | --- |
| 后端单测（Framework） | `dotnet test tests/EnterpriseAdmin.UnitTests/EnterpriseAdmin.UnitTests.csproj -c Release -p:CI=true -p:IncludeExampleModules=false` | `94` passed / `0` failed / `0` skipped | `0` | 最终代码状态实测通过 |
| 后端单测（Full） | `dotnet test tests/EnterpriseAdmin.UnitTests/EnterpriseAdmin.UnitTests.csproj -c Release -p:CI=true -p:IncludeExampleModules=true` | `164` passed / `0` failed / `0` skipped | `0` | 最终代码状态实测通过 |
| PG 集成测试（Framework） | 独立 PG 16 容器 `s4_fix_int_fw`（`--migrate` + `TEST_POSTGRES_CONNECTION`），`IncludeExampleModules=false` | `45` passed / `0` failed / `0` skipped | `0` | 最终代码状态实测通过 |
| PG 集成测试（Full） | 独立 PG 16 容器 `s4_fix_int_full`（`--migrate` + `TEST_POSTGRES_CONNECTION`），`IncludeExampleModules=true` | `74` passed / `0` failed / `0` skipped | `0` | 最终代码状态实测通过 |
| F12 → F11 实机浏览器联调 | Framework 发布版 + PG 16（`127.0.0.1:51622`）：`ops_auditor_fix`（监测→任务中心、告警详情→`/audit?eventId=...` 抽屉展示同一 `AlertIncident`）对比 `ops_u_fix`（0 跳转链接、直连 `/audit` 403）及 `app_jobs_aggregate` | `pass=true`、`appJobStatsAvailable=true`、`appJobStatsNote=null`、`appJobsByTypeCount=3`、`opsOnlyLinkCount=0`、`page1Errors=[]` | `0` | 最终代码状态实测通过 |
| 前端静态检查 / 单测 / 构建（`src/web` & `tests/e2e`） | `npx vitest run --pool=forks --no-file-parallelism`、`npm run check:i18n`、`npm run lint`、`typecheck:framework`、`typecheck`、`tests/e2e` `tsc --noEmit`、`build:framework`、`build`、`check:modules`、`check:modules:framework` | `vitest` `15` 文件 `48/48`、`check:i18n` `17` 模块 `1716` 键 100% 对齐、`lint` 0 错、`build:framework` `3922` 模块、`check:modules` 双版（`22`/`18` 路由）全部通过 | `0` | 在 `src/web` 最终版本执行通过（后续仅调整 `MonitoringSamplerService.cs` 内存排序） |
| Playwright E2E（Framework） | `tests/e2e` `npx playwright test` 对 `127.0.0.1:51622`（`s4_fix_e2e_fw`，已种入 V05 `6` 条边界岗位；宿主放宽 `RateLimiting` 限额防止顺序登录 429） | `24` passed / `0` failed / `0` skipped（`7.2m`；含 Mock 用例 `role-grants` `5/5`、`system-settings` `3/3` 与真实站内 16 项） | `0` | 在 `tests/e2e`/`src/web` 最终版本执行通过 |
| F13 `unique: true` 临时副本端到端验证 | 临时目录 `f13-unique` 按文档生成 `scaffold-sample.spec.json`、注册并执行 Full & Framework 构建、`ef migrations add AddSampleContracts` 同步快照与 `has-pending-model-changes` | 双版构建 `0` 警告 `0` 错；`has-pending-model-changes` 输出无待迁移变更；临时目录、容器与 `fw-pub` 已清理，原集成工作区无未跟踪污染 | `0` | 在 `scripts/scaffold` 与 `docs/module-scaffold.md` 最终版本执行通过 |


