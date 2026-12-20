# 生产部署、可观测性、安全门禁与恢复手册（Operations Runbook）

本文档覆盖企业级后台管理框架的生产部署规范、独立迁移与回退边界、多实例密钥共享与轮换、可观测性与告警排障、安全发布门禁、备份恢复演练（RPO/RTO）以及性能容量基线模板。

---

## 1. 生产部署架构与安全边界

1. **同源容器部署**：
   - 使用 `deploy/Dockerfile` 构建单一不可变镜像（多阶段构建：Node 24 编译前端静态产物至 `wwwroot`，ASP.NET Core 同源托管 Web 与 `/api/v1`），**同一构建产物**依次晋级 `Staging → Production`，严禁在生产重新编译。
   - 容器以非 root 账户（`$APP_UID`）运行；默认关闭 CORS（同源）与公开 OpenAPI（`OpenApi__Enabled=false`）。
2. **TLS、反向代理与可信转发头**：
   - 外部流量经由 Nginx / Ingress / ALB 终止 TLS 1.2+，启用 `HSTS` 与 `Auth__RequireHttpsMetadata=true`、`Auth__CookieSecurePolicy=Always`。
   - 仅当配置 `ReverseProxy__Enabled=true` 且显式指定 `ReverseProxy__KnownProxies` / `ReverseProxy__KnownNetworks` 时才解析 `X-Forwarded-For` 与 `X-Forwarded-Proto`，防止客户端伪造来源 IP 绕过限流或审计。
3. **环境与权限隔离**：
   - `Development`、`Staging`、`Production` 严格隔离数据库、私有文件存储目录/桶、凭据与 Data Protection 密钥。
   - **最小权限账户分离**：应用运行时数据库账户（`ea_app`）仅授予 DML（`SELECT/INSERT/UPDATE/DELETE`），**不授予** DDL 权限；数据库迁移使用独立受控账户（`ea_migrator`）。
   - **启动即校验（Fail-Fast）**：`StartupConfigValidator` 在启动阶段校验必需配置；生产环境若检测到缺失连接串、样例占位密码（如 `CHANGE_ME_LOCAL_DEV_ONLY` / `dev_password_change_me`）或未配置持久化 Data Protection 密钥路径，立即拒绝启动，不降级放宽安全策略。
4. **持久化位置与私有访问**：
   - PostgreSQL 数据卷、私有文件目录（`/app/data/private-files` 或私有对象存储）及 Data Protection 密钥目录（`/app/data/dataprotection-keys`）均须挂载独立持久化存储，**严禁暴露公网直链**。

---

## 2. 数据库迁移、发布与回退策略

### S0 选择迁移工具

先备份并在隔离库验证还原。由迁移账号检查目标 schema 的 `"__EFMigrationsHistory"`，按已有历史选择工具。以下命令从仓库根目录执行，在两个独立源码目录分别构建，避免复用另一版的 `bin` 或 `obj`。

| 数据库 | 迁移工具 | 应用 |
| --- | --- | --- |
| 全新空库，目标为纯框架，或已有 `20261215110915_FrameworkInitialCreate` | Framework | Framework |
| 全新空库，目标为含示例版 | Full | Full |
| 已发布完整迁移链，包括以 `20261215082447_AddSoftDeleteSupport` 结尾的上一版 | Full，后续升级继续沿原链 | Full 或 Framework |

```bash
# 在框架副本执行
dotnet build EnterpriseAdmin.slnx -c Release -p:IncludeExampleModules=false -p:MigrationSet=Framework
npm --prefix src/web run build:framework

# 在全量副本执行
dotnet build EnterpriseAdmin.slnx -c Release -p:IncludeExampleModules=true -p:MigrationSet=Full
npm --prefix src/web run build
```

停写并停止旧 Worker。将所选工具目录设为当前目录，使用其独立迁移凭据执行下方第 2.1 节的 `--migrate`。该命令在执行 DDL 前核对历史是否与内置迁移的有序前缀一致，拒绝混合、陌生、跳号历史和非空无记录的 schema。直接运行 `dotnet ef database update` 会绕过这项检查。误选时先核对连接、schema、备份和原迁移链，不删除历史或手工补写记录。

旧完整库按 Full 迁移链顺序升级至最新迁移（当前末条为 Full 第 20 条 `20261218080011_AddMonitoringAlerts`；纯框架库沿 Framework 迁移链升至第 10 条 `20261218075923_FrameworkAddMonitoringAlerts`）。再用目标应用执行 `--init-menus --preview` 和 `--init-menus`，不在旧库运行 `--seed`。框架运行包无需携带 Full 迁移工具。保留原有业务表、角色绑定和任务。重新部署 Full 可沿用原授权。框架新装库直接切到 Full 需要独立的数据迁移方案。

### S3 本地升级复验

在仓库根目录使用 PowerShell 7.4 或更高版本。准备仅发布到 `127.0.0.1` 的独立 PostgreSQL 16 容器和四套独立的 API 构建产物。将 `PGPASSWORD` 设置为该测试容器的 `postgres` 用户密码。S2 从 `677d5cb` 构建，S3 使用候选代码。各版按上表指定 `IncludeExampleModules` 和 `MigrationSet`，保留独立输出目录。

```powershell
pwsh -NoProfile -File tests/upgrade/verify-s3.ps1 -Container $container -FrameworkDll $frameworkDll -FullDll $fullDll -S2FrameworkDll $s2FrameworkDll -S2FullDll $s2FullDll
```

脚本为每次运行创建随机前缀的独立数据库，保留样本和容器内的 S2 备份。它分别验证空库初始化、开发种子幂等、跨版拒迁、同版备份升级和自定义授权保留。仅在隔离环境执行。生产发布仍按下文流程执行。`deploy/verify-production-image.sh` 的第 8 步只核对备份文件非空，缺少 `pg_dump` 时会跳过。完整还原及 RPO/RTO 另见第 5 节。

### 首次生产管理员一次性引导（仅空库首次部署）

生产环境**严禁**执行开发种子命令 `--seed`（会创建演示账号与测试数据）。若目标库尚无任何 `SystemAdmin` 用户，可在完成 EF 迁移后执行一次性引导命令创建根部门、`SystemAdmin` 角色（含标准 SoD 权限）与唯一初始管理员账号：

```bash
BOOTSTRAP_ADMIN_USERNAME=admin \
BOOTSTRAP_ADMIN_PASSWORD='<StrongPassword!>' \
dotnet EnterpriseAdmin.Api.dll --bootstrap-admin
```

- **一次性保护**：一旦库中已存在任意 `SystemAdmin` 角色成员，`--bootstrap-admin` 将拒绝执行并返回退出码 `1`。
- **职责隔离**：该命令不初始化菜单，也不创建演示账号或业务数据；菜单与角色绑定由下方 `--init-menus` 独立负责。

### 动态菜单与角色绑定生产初始化

`20261213142229_AddMenusAndRoleMenus` 仅创建 `menus` 和 `role_menus` 表与索引。在执行 EF 迁移后、应用切流前，先预览差异，确认无冲突后再执行幂等应用：

```bash
# 1. 只读预览差异与冲突检查（不写库；若存在冲突返回退出码 1）
dotnet EnterpriseAdmin.Api.dll --init-menus --preview

# 2. 应用变更（单事务提交；若存在冲突则中止且不留下半套数据）
dotnet EnterpriseAdmin.Api.dll --init-menus
# 或在源码环境：
dotnet run --project src/server/EnterpriseAdmin.Api -- --init-menus --preview
dotnet run --project src/server/EnterpriseAdmin.Api -- --init-menus
```

- **执行边界**：命令在单事务内仅新增缺失的系统菜单目录与经审核的内置角色绑定（`SystemAdmin`、`Employee`、`DeptManager`、`Finance`、`Auditor`），**保留管理员修改过的菜单名称、排序、启停状态与自定义角色绑定**，**不创建账号、不创建角色、不扩大现有角色 API 权限**，重复执行无新增与重复授权。
- **冲突保护**：若检测到同 `Code` 类型不一致、不同 `Code` 占用同一路由 `Path` 或父节点为按钮等冲突，命令将报错并以退出码 `1` 中止，不静默覆盖也不留下半套数据。
- **严禁半初始化发布**：前端 `MenuRouteGuard` 一旦检测到用户拥有任意动态路由（例如仅存在公开工作台 `/`），便不再回退到旧的路由权限判断。因此菜单目录与角色绑定必须随 `--init-menus` 一起落地，避免管理员或业务角色被锁出。
- **多副本缓存刷新**：若在已有运行中实例的情况下补充执行 `--init-menus`，须滚动重启应用实例（刷新内存菜单缓存）并让前端刷新导航后，再分别用管理员与受限角色核验菜单、按钮、直链页面访问与 API 403/200 行为。

### 生产镜像构建、发布演练与回退策略

- **标准发布顺序**（不跑 `--seed`，同一镜像从预发布晋级生产）：
  1. 备份数据库与私有文件/Data Protection 密钥目录；
  2. 执行 EF Core 迁移（失败即中止，**不切流**）；
  3. 空库首次部署时执行 `--bootstrap-admin`；
  4. 执行 `--init-menus --preview` 确认无冲突后执行 `--init-menus`；
  5. 启动/滚动更新成品镜像并验证 `/health/live`、`/health/ready`、SPA 深链、登录与菜单。
- **自动化验证脚本**：[verify-production-image.sh](file:///d:/Demo/EnterpriseAdmin/deploy/verify-production-image.sh) 已接入 `.github/workflows/ci.yml` 的 `production-image-drill` 任务，覆盖非 root 运行、Data Protection 密钥持久化重启存活、私有文件不公开、SPA 深链刷新、API 401/403（框架版 `/api/v1/expenses` 返回 404）JSON 错误、Cookie/CSRF、SystemAdmin 菜单与 `pg_dump`/文件备份演练。
- **镜像回退约束**：仅当确认旧镜像与当前数据库结构向前兼容时才回退镜像版本，**严禁在生产环境盲跑 `dotnet ef database update <OldMigration>`（Down 迁移）**；若发生破坏性结构故障，按备份恢复旧库与私有文件。

#### 容器镜像构建、显式切源、失败分类与启动验收

所有容器构建命令均在仓库根目录执行，保留同源托管单镜像架构，**不隐式回退镜像源，不关闭 TLS/证书校验**。

1. **默认构建（Docker Hub `node:24-alpine`）与恢复默认**：
   ```bash
   # 默认构建（Full 版，INCLUDE_EXAMPLE_MODULES=true）
   docker build -f deploy/Dockerfile -t enterprise-admin:local .

   # 框架版构建（无示例模块，MigrationSet=Framework，前端 build:framework）
   docker build -f deploy/Dockerfile --build-arg INCLUDE_EXAMPLE_MODULES=false -t enterprise-admin:framework .

   # 从切源构建恢复默认源（不传 NODE_IMAGE 或显式恢复默认值）
   docker build -f deploy/Dockerfile --build-arg NODE_IMAGE=node:24-alpine -t enterprise-admin:local .
   ```
2. **显式切换受信任 Node 备选镜像源（AWS Public ECR）**：
   - 当 Docker Hub（`docker.io/library/node:24-alpine`）因网络限制解析失败时，通过现有 `NODE_IMAGE` 参数显式切换为项目已验证的 AWS Public ECR 镜像（建议在受控发布中进一步锁定清单或平台摘要）：
   ```bash
   # 框架版（显式指定 ECR 源）
   docker buildx build --load --platform linux/amd64 \
     --build-arg NODE_IMAGE=public.ecr.aws/docker/library/node:24-alpine \
     --build-arg INCLUDE_EXAMPLE_MODULES=false \
     -f deploy/Dockerfile -t enterprise-admin:framework-ecr --progress=plain .

   # Full 版（显式指定 ECR 源）
   docker buildx build --load --platform linux/amd64 \
     --build-arg NODE_IMAGE=public.ecr.aws/docker/library/node:24-alpine \
     -f deploy/Dockerfile -t enterprise-admin:full-ecr --progress=plain .
   ```
   > 若需在离线或隔离环境排查多平台索引差异，可先运行 `docker buildx imagetools inspect public.ecr.aws/docker/library/node:24-alpine` 核对目标平台（如 `linux/amd64`）清单摘要；在已验证环境中切勿将未获审批的公开镜像站设为默认源。
3. **构建失败分类排查**：

| 失败阶段 | 典型日志特征 | 常见原因 | 处置方式 |
| :--- | :--- | :--- | :--- |
| Builder 启动镜像拉取 | `# [internal] booting buildkit` / `pulling image moby/buildkit:...` 失败 | BuildKit 容器镜像未缓存且上游不可达 | 切换已有本地 builder 或先排查 Buildx 驱动与基础运行环境，不归因为应用 Dockerfile 问题 |
| Node / .NET 基础镜像拉取 | `[internal] load metadata for ...` 报 `not found`、`connection refused` 或 `i/o timeout` | 目标镜像仓库不可达（如 `registry-1.docker.io` 受阻会导致并发的 `mcr.microsoft.com` 请求被 `context canceled`） | 用 `docker buildx imagetools inspect <image>` 逐个定位真实不可达仓库；若仅 `docker.io` 受阻，显式传入 `NODE_IMAGE=public.ecr.aws/docker/library/node:24-alpine` |
| npm / NuGet 依赖下载 | `npm ci` 或 `dotnet restore` 阶段网络超时/403/校验失败 | npm registry 或 `nuget.config` 指定的 `nuget.org` 源受阻/锁文件不一致 | 检查对应包源连通性与代理、`nuget.config` 及 `src/web/package-lock.json` |
| 前端编译 / 后端发布 | `npm run build*`、`tsc`、`dotnet publish` 阶段报语法/类型/分析器错误 | 源码、契约或版本参数不匹配 | 按对应错误修复源码或核对 `INCLUDE_EXAMPLE_MODULES` 与 `MigrationSet` 配对 |
| 运行依赖与启动验收 | `postgres:16-alpine` 拉取失败、`--migrate` 退出非 0、`/health/ready` 超时 | PostgreSQL 镜像不可用、连接串错误、迁移链路不匹配或未传 `DataProtection__KeysDirectory` | 单列数据库依赖或运行时配置问题，按第 2 节迁移与第 1 节 Fail-Fast 校验排查 |

4. **完整启动与 PostgreSQL 冒烟验收命令**：
   - 使用仓库现有的 `deploy/docker-compose.yml`（或独立的 `postgres:16-alpine` 容器）与 `deploy/verify-production-image.sh` 执行独立迁移、空库一次性初始化及同源运行时校验（Linux / WSL / Git Bash 环境；Windows PowerShell 可通过 `docker exec` + `curl` 执行等价步骤）：
   ```bash
   # 1. 启动隔离 PostgreSQL 16（以 deploy/docker-compose.yml 为例，需先配置 .env）
   docker compose -f deploy/docker-compose.yml up -d

   # 2. 对目标隔离空库执行正式迁移（请替换为隔离库连接串，严禁连接生产库）
   CONN_STR="Host=127.0.0.1;Port=5432;Database=ea_smoke;Username=ea_dev_user;Password=<YourLocalStrongPassword>"
   docker run --rm --network host -e ASPNETCORE_ENVIRONMENT=Production \
     -e ConnectionStrings__DefaultConnection="${CONN_STR}" \
     enterprise-admin:framework-ecr --migrate

   # 3. 执行生产镜像全套冒烟（框架版设 INCLUDE_EXAMPLE_MODULES=false；Full 版设 true 或省略）
   IMAGE_TAG=enterprise-admin:framework-ecr \
   INCLUDE_EXAMPLE_MODULES=false \
   PG_HOST=127.0.0.1 PG_PORT=5432 PG_DB=ea_smoke \
   PG_USER=ea_dev_user PG_PASSWORD='<YourLocalStrongPassword>' \
   BOOTSTRAP_ADMIN_USERNAME=prodadmin \
   BOOTSTRAP_ADMIN_PASSWORD='<StrongBootstrapPassword!>' \
   bash deploy/verify-production-image.sh
   ```

### .NET 10 费用导入来源迁移

升级前停止所有旧 Worker 和费用写入，备份数据库。基线为 `20261213142229_AddMenusAndRoleMenus`。先用以下只读查询列出历史标记、重复键、人工修改后丢失标记的导入记录，并保存结果：

```sql
WITH marked AS (
  SELECT e."Id", e."ApplicantId", e."Reason",
         substring(e."Reason" from '^\[IMP:[0-9a-f]{32}:[0-9]+\] ') AS prefix
  FROM expense_requests e
  WHERE e."Reason" LIKE '[IMP:%' OR EXISTS (
    SELECT 1 FROM expense_actions a WHERE a."ExpenseRequestId" = e."Id"
    AND a."Action" = 'Created' AND a."Reason" = '批量导入创建草稿')
)
SELECT m.*, count(*) OVER (PARTITION BY prefix) AS copies, j."Status", j."OwnerId"
FROM marked m LEFT JOIN jobs j ON j."Id" = substring(prefix, 6, 32)::uuid
ORDER BY prefix NULLS FIRST;
```

在 PostgreSQL 16 及以上环境执行。将空标记、重复键、任务或申请人不匹配、与原始行不一致的记录单列复核。迁移校验创建动作、申请人及原始载荷，按旧版 Trim 规则清理首尾空白后再比较。仅唯一匹配的行清除历史前缀，同时刷新 `RowVersion` 和 `UpdatedAtUtc`，旧编辑页面需重新加载。

若标记丢失或归属不明，核对申请人和导入动作执行人名下所有未成功的 `ExpenseImport` 任务（包括 `Failed`，仍可手动重试）。存在重放风险时迁移报错并回滚。按错误中的费用 ID 和原因复核，不要改任务状态绕过检查。其余无法核对的行保留原文，检查迁移告警和预检清单。

若计划降级，先列出恢复旧标记后超长的记录。只要查询返回行，`Down()` 就会在改写前阻断，报告总数和示例 ID，不会自动截断：

```sql
SELECT "Id", "ImportJobId", "ImportRowNumber"
FROM expense_requests
WHERE "ImportJobId" IS NOT NULL
  AND length('[IMP:' || replace("ImportJobId"::text, '-', '') || ':' ||
             "ImportRowNumber"::text || '] ' || "Reason") > 1000;
```

在隔离库先演练升级并比对金额、数量、事由、动作与审计。停写期间可恢复备份；如果已有新写入，应暂停导入并前向修复，不能直接降级或覆盖数据库。API 和 Worker 一起升级到 .NET 10。

### 2.1 独立迁移发布步骤
生产环境**严禁**在应用启动时自动调用 `Database.Migrate()`。标准发布流程：
1. 发布审批人确认变更单与测试环境升级验证结果（含旧/新版本短时共存验证）。
2. 执行发布前数据库快照备份。
3. 使用独立迁移步骤与 `ea_migrator` 凭据执行迁移（或经审核的幂等 SQL 迁移脚本）：
   ```bash
   ConnectionStrings__DefaultConnection="$MIGRATION_CONNECTION_STRING" dotnet EnterpriseAdmin.Api.dll --migrate
   ```
4. 滚动更新应用实例，观察 `/health/ready` 就绪后切流。

### 2.2 破坏性变更：扩展 → 回填 → 清理（Expand-Backfill-Contract）
对重命名列、修改类型或删除列等破坏性数据库变更，严禁单次发布完成，必须拆分：
1. **扩展（Expand）**：新增兼容列/表，新旧代码均可正常运行。
2. **回填与验证（Backfill & Verify）**：双写并异步回填历史数据，校验一致性。
3. **清理（Contract）**：确认旧版本全部下线且不再需要代码回滚后，再在后续发布中移除旧列/表。

### 2.3 回退边界与发布后冒烟检查
- **回退边界**：**回滚应用代码不等于回滚数据**。若发布仅含向后兼容（Expand）迁移，可直接将镜像回滚至上一版本；若已执行不可逆数据清理，须按恢复流程从发布前备份恢复并评估数据窗口损失。
- **发布后冒烟检查清单**：
  1. `GET /health/live` 返回 `200`，`GET /health/ready`（数据库 + 私有存储可写性）返回 `200`。
  2. 未登录访问 `GET /api/v1/auth/me` 返回 `401 application/problem+json`（非 HTML 重定向）。
  3. 未知路径 `GET /api/v1/does-not-exist` 返回 `404 application/problem+json`（非 SPA HTML）。
  4. 测试验收账号完成一次完整登录 → 列表查询 → 退出，确认 Cookie 含 `HttpOnly; Secure; SameSite=Lax`。
  5. 检查结构化 JSON 日志无 `5xx` 激增、无敏感头/Cookie 泄露。

---

## 3. 多实例会话密钥、轮换与 Worker 并发

1. **Data Protection 密钥共享**：多副本部署必须将 `DataProtection__KeysPath`（或 `DATA_PROTECTION_KEYS_DIR`）指向共享持久化加密卷（或 KMS/KeyVault 保护的集中存储），确保 Cookie 认证票据与 CSRF 反伪造令牌在任意副本间互通。
2. **密钥轮换与验证**：默认 90 天自动轮换新密钥并保留旧密钥用于解密历史有效 Cookie；每次手动/应急轮换前须在非生产环境验证存量有效会话是否平滑过渡及过期会话是否正确失效。
3. **多副本限流、缓存、Hangfire 与 CAP**：
   - 单实例内存限流（`RateLimiting`）与默认内存缓存（`Cache:Provider=InMemory`）仅按副本独立生效；多副本部署须评估切换分布式限流与外部分布式缓存，并核对 SignalR 粘性会话或背板方案。
   - **Hangfire（`Hangfire` 配置节）**：生产默认使用 PostgreSQL 持久化（`Storage=PostgreSql`，独立 schema `hangfire`，队列 `default`/`heavy`，`WorkerCount` 默认 `4`），通过 PostgreSQL 锁支持多副本并发领取；如只需运行 Web 节点而不承担后台执行，可将 `Hangfire__EnableServer=false`。Hangfire 仪表盘（默认 `/hangfire`）受认证与 `jobs.recurring.manage` 权限过滤器保护。
   - **CAP Outbox（`EventBus` 配置节）**：默认使用 PostgreSQL 存储（独立 schema `cap`）与 `InMemory` 传输（单实例同进程）；扩展至多副本异步消费时可切换 `Transport=RabbitMQ` 并配置重试参数（默认 `FailedRetryCount=5`、`FailedRetryIntervalSeconds=60`）。
   - **数据库权限注意项**：首次启用 Hangfire 与 CAP 时，需由迁移/运维账户预先确保 `hangfire` 与 `cap` schema 初始化完成，避免运行时最小权限账户 `ea_app` 因缺少 DDL 权限启动失败。

---

### 导出配置与后台任务升级

- `Exports__RetentionDays` 的默认值为 7 天。系统参数页和 Worker 优先使用数据库中合法的 `ExportRetentionDays`。未保存或历史值无效时采用部署值。部署整数按 1 至 30 天限制，管理页提交越界值会返回 400。已生成的文件沿用原到期时间。
- 新建开发库不再预置 7 天。旧库已经保存的 7 天仍是有效覆盖值。若部署填写 14 天，先在系统参数页确认现有覆盖值。将保留期修改为 3 天后，只有新生成文件才按 3 天计算。页面只提交修改过的字段。
- `Exports__MaxRows` 默认 50,000，沿用 100 至 50,000 的限制。超过上限的任务直接失败，不生成截断文件。缩小筛选范围后重新导出。
- 升级保留 `ExpenseImport` 和 `ExpenseExport` 的类型与载荷。重复注册会阻止启动。未知任务类型或缺少结果访问策略时，先核对部署版本和模块清单，修复后由任务所有者手动重试。切回旧版前停止新 Worker 领取任务，等待在途任务完成或租约到期。本次结构调整没有新增数据库迁移。

## 4. 可观测性、告警阈值与排障手册

后端通过 `System.Diagnostics.Metrics.Meter("EnterpriseAdmin.Api")` 输出低基数指标，**严禁在指标标签中使用 `userId`、`expenseId`、`traceId` 等高基数字段**。

| 指标 / 探针 | 采集维度（低基数标签） | 建议告警阈值（上线前确认） | 告警接收人 | 排障步骤 |
| :--- | :--- | :--- | :--- | :--- |
| HTTP 请求延迟直方图 | `http.request.method`, `http.route`, `status_class` | P95 > 500ms 持续 5 分钟（待使用方确认） | 值班 SRE / 后端负责人 | 1) 按 `http.route` 定位慢接口；2) 结合结构化日志 `traceId` 检查慢 SQL 与索引；3) 检查 DB 连接池与锁等待 |
| HTTP 5xx 错误率 | `http.request.method`, `http.route`, `status_class=5xx` | 5xx 比例 > 1% 持续 3 分钟 | 值班 SRE / 后端负责人 | 1) 通过 `traceId` 检索服务端结构化日志堆栈；2) 排查是否近期发布引入，必要时触发回滚 |
| `/health/live` 存活探针 | 实例维度 | 连续 3 次失败 | 容器编排自动重启 + SRE | 检查容器 OOM、死锁或启动配置 Fail-Fast 日志 |
| `/health/ready` 就绪探针 | 实例维度（含 PostgreSQL + 私有存储检查） | 持续 > 1 分钟非 200 | 值班 SRE / DBA | 1) 摘除不健康实例流量；2) 分别排查 PostgreSQL 连通性与私有存储挂载/磁盘余量 |
| 后台任务失败计数 `jobs.failed` | `job.type` | 15 分钟内失败数 >= 5 或失败率 > 10% | 后端负责人 / SRE | 查看 Hangfire 仪表盘、`/operations/monitoring` 及 `jobs`/`job_executions` 错误信息，区分超时、导出上限和执行异常 |
| 后台任务队列积压量 | `job.type` | 待处理任务 > 100 或最老任务等待 > 10 分钟 | 值班 SRE | 检查 Hangfire Worker 状态、`default`/`heavy` 队列积压、DB 连接池压力与导出行数配额 |

---

## 5. 备份与恢复演练模板（RPO / RTO）

必须对以下三类资产执行受控加密备份（与生产环境权限隔离，禁止暴露公网）：
1. **PostgreSQL 数据库**（逻辑全量 + WAL 归档 / PITR）
2. **私有文件存储**（`/app/data/private-files` 或私有对象存储版本化副本）
3. **Data Protection 密钥**（`/app/data/dataprotection-keys` 或 KMS 密钥备份，用于恢复后会话与反伪造令牌连续性）

### 非生产恢复演练记录表
| 演练项 | 目标 RPO（允许丢失时长） | 目标 RTO（允许中断时长） | 实测结果 | 实测差距 | 改进项与责任人 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| PostgreSQL 恢复 + 费用单据完整性校验 | 待使用方确认（建议 <= 15 分钟） | 待使用方确认（建议 <= 60 分钟） | **未演练（本地未安装 Docker/PostgreSQL）** | 待非生产演练填充 | 待演练后登记 |
| 私有文件存储恢复 + 授权下载校验 | 待使用方确认（建议 <= 1 小时） | 待使用方确认（建议 <= 60 分钟） | **未演练（本地未安装 Docker/PostgreSQL）** | 待非生产演练填充 | 待演练后登记 |
| Data Protection 密钥恢复 + 历史 Cookie 校验 | 与密钥轮换同步（每次轮换即备份） | <= 15 分钟 | **未演练（本地未安装 Docker/PostgreSQL）** | 待非生产演练填充 | 待演练后登记 |

---

## 6. 安全发布门禁与例外审批政策

1. **CI 自动阻断门禁**（已配置于 `.github/workflows/ci.yml`）：
   - 依赖锁定与漏洞扫描：`dotnet list EnterpriseAdmin.slnx package --vulnerable --include-transitive`（发现高危/严重漏洞阻断）、`npm audit --audit-level=high`。
   - 机密扫描：阻断私钥、硬编码数据库密码、真实令牌提交入库。
   - 容器镜像扫描（发布流水线）：Trivy / Grype 扫描 `CRITICAL`/`HIGH` 漏洞。
2. **例外审批规则**：
   - 如因上游尚无修复版本需临时豁免扫描阻断，必须由**安全负责人 + 技术负责人**书面批准，记录：**受影响组件/CVE、风险缓解措施、批准人、批准理由、明确到期时间（最长 30 天）**，到期自动重新阻断。

---

## 7. 性能与容量基线模板

> 以下目标指标在与业务使用方正式签字确认前均标为 **`待使用方确认`**；进入压测环境后使用合成数据测量基线并填入实测值。

| 容量 / 性能维度 | 目标值（SLA） | 合成数据实测基线 | 配置配额 / 索引保障 |
| :--- | :--- | :--- | :--- |
| 峰值并发用户数 | 待使用方确认 | 未测（待压测环境） | `RateLimiting__ApiPermitLimit` 可配 |
| 费用单据典型数据量 | 待使用方确认 | 未测（待压测环境） | 复合索引 `(status, department_id_snapshot, created_at_utc)`、`(applicant_id, created_at_utc)` |
| 常规查询 API P95 延迟 | 待使用方确认 | 未测（待压测环境） | 分页最大 100 行，白名单排序 + 稳定次级排序 |
| 单次 CSV 导出行数上限 | 默认 50,000 行（可配） | 未测（待压测环境） | `Exports__MaxRows` 配额控制，异步后台执行 |
| 单次导入与文件上传上限 | 文件默认 10 MB（可配） | 未测（待压测环境） | `Limits__MaxUploadFileBytes` + 批次/行级去重 |
| 异步队列最大等待时长 | 待使用方确认 | 未测（待压测环境） | Hangfire `default`/`heavy` 队列隔离 + 站内告警与积压监控 |

---

## 8. 发布与应急责任人登记表（上线前必须具名填写）

| 职责领域 | 负责人（上线前具名） | 备份负责人 | 备注 |
| :--- | :--- | :--- | :--- |
| 数据迁移审批与执行 | 待指定 | 待指定 | 使用独立 `ea_migrator` 凭据 |
| 备份策略与非生产恢复演练 | 待指定 | 待指定 | 每季度至少演练一次 |
| 生产告警值班与排障 | 待指定 | 待指定 | 覆盖 5xx、就绪失败、队列积压 |
| 漏洞扫描处置与例外审批 | 待指定 | 待指定 | 遵循 30 天例外到期机制 |
| 应急回退决策与签字 | 待指定 | 待指定 | 测试环境通过不等于生产部署完成 |
