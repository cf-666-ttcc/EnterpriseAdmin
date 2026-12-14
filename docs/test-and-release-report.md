# 测试验收矩阵与生产交付前遗漏检查报告（Test & Release Readiness Report）

本文档严格按照项目规范第 12 节（首条业务链路验收矩阵）与第 13 节（生产交付前遗漏检查）逐项留存证据，**不使用单一“通过”代替证据**。

> **状态评级标准**：`已实现且验证` / `已实现未验证` / `未实现` / `不适用及原因`。

## 2026-12-14 复验

- SDK 10.0.405，Release 构建 0 警告、0 错误。单测 76/76，原先复制导入算法的内存用例改由真实 Worker 集成测试覆盖。
- PostgreSQL 16 集成测试 13/13。双 HTTP 请求同步保存返回 200 和 409，最终只有一条审批动作、成功审计和通知。另覆盖租约回收及失败计数、手动重试、导入重放与并发唯一性、导出 0/99/100/101 行、用户及授权写操作。写测试使用隔离 schema，完成后检查无遗留。缺少连接时本地显示 13 项跳过，模拟 CI 按预期失败。
- 空库迁移成功，EF 未检测到待迁移模型更改。旧版样本库中，可重放任务存在歧义时迁移回滚；已完成任务样本中仅回填唯一匹配的 1 行，保留 1 行已编辑事由和 2 行重复标记，总计 4 行、48.00 元。
- 真实 OpenAPI 连续生成两次哈希相同，离线生成类型与实时结果相同；404 与旧版快照差异均触发非零退出。前端和 E2E 类型检查、前端 Lint 与生产构建通过。Playwright 在本机 Chrome 上 5/5 通过。
- `ImportMigrationTests` 在独立 schema 上运行实际 EF 升降级，覆盖全角空格、损坏载荷、歧义归属、丢失标记、版本冲突、恢复前缀后 1000/1001 字符和人工编辑至上限。降级阻断后索引、来源列、事由、版本和迁移历史均保留。
- `dotnet publish` 通过。Docker 构建未通过：拉取 `node:24-alpine` 元数据时返回 `not found`。未执行远程 GitHub Actions、生产发布或灾备恢复演练。

以下矩阵保留 .NET 9 首版记录和当时的环境限制；与本节重复的项目以上述复验为准。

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
   - 本机未执行项：PostgreSQL 空库迁移、种子执行、断库就绪探测、真实 PG 集成测试、Docker 构建与 Playwright 实盘运行（均因本地未安装 Docker/PostgreSQL）。
3. **未解决风险与上线阻塞项（当前不可宣称达到生产上线条件）**：
   - **阻塞 1**：尚未在真实 PostgreSQL 环境中验证 EF Core 迁移、`--seed` 幂等性、双主管并发审批 409 与多 Worker 租约恢复。
   - **阻塞 2**：尚未运行 Playwright 端到端回归测试与 Docker 生产镜像构建验证。
   - **阻塞 3**：生产管理员 MFA（TOTP + 一次性恢复码）与受控一次性激活链接尚未实现。
   - **阻塞 4**：尚未在非生产环境完成数据库/私有文件/Data Protection 密钥恢复演练（RPO/RTO 实测）及业务/法务保留期、SLA 指标与运维负责人签字确认。
4. **下一步行动**：
   - 在具备 Docker + PostgreSQL 的环境或 GitHub Actions CI 中执行全量迁移、集成测试、漏洞/机密扫描与 Playwright E2E；补齐管理员 MFA 与激活链接流程；完成非生产恢复演练后再召开生产发布评审。
