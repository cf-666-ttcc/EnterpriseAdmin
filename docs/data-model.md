# 数据模型、约束与隐私治理规范（Data Model & Retention）

本文档基于 `src/server/EnterpriseAdmin.Api/Data/AppDbContext.cs` 描述企业级后台管理框架的完整实体关系（Batch A + Batch B）、唯一性约束与索引设计、对象生命周期规则（可停用/可归档/不可删除）以及敏感字段隐私与保留矩阵。

---

## 1. 实体关系图（ER Diagram）

```mermaid
erDiagram
    departments ||--o{ departments : "parent_id (Restrict)"
    departments ||--o{ users : "department_id (Restrict)"
    users ||--o{ user_roles : "user_id"
    roles ||--o{ user_roles : "role_id"
    roles ||--o{ role_permission_scopes : "role_id (Cascade)"

    users ||--o{ expense_requests : "applicant_id (Restrict)"
    departments ||--o{ expense_requests : "department_id_snapshot (Restrict)"
    expense_requests ||--o{ expense_actions : "expense_request_id (Cascade)"

    users ||--o{ files : "owner_id"
    users ||--o{ jobs : "owner_id"
    files ||--o{ jobs : "result_file_id"

    dictionary_types ||--o{ dictionary_items : "dictionary_type_id (Cascade)"
    users ||--o{ notifications : "recipient_id"

    departments {
        uuid id PK
        uuid parent_id FK
        varchar name
        varchar code UK
        boolean is_active
        int sort_order
        timestamptz created_at_utc
        timestamptz updated_at_utc
    }

    users {
        uuid id PK
        varchar user_name UK
        varchar display_name
        uuid department_id FK
        boolean is_active
        varchar password_hash
        varchar security_stamp
        timestamptz lockout_end
    }

    roles {
        uuid id PK
        varchar name UK
        varchar description
        boolean is_system_protected
        int row_version
    }

    role_permission_scopes {
        uuid id PK
        uuid role_id FK
        varchar permission_code
        int scope_type
        boolean include_sub_departments
        varchar specific_department_ids_json
    }

    expense_requests {
        uuid id PK
        uuid applicant_id FK
        uuid department_id_snapshot FK
        numeric_18_2 amount
        varchar currency
        varchar reason
        int status
        int row_version
        timestamptz created_at_utc
        timestamptz updated_at_utc
    }

    expense_actions {
        uuid id PK
        uuid expense_request_id FK
        varchar action
        uuid actor_id
        varchar actor_name
        varchar reason
        timestamptz created_at_utc
    }

    audit_events {
        uuid id PK
        uuid actor_id
        varchar actor_name
        varchar action
        varchar resource_type
        varchar resource_id
        varchar outcome
        varchar trace_id
        varchar metadata_json
        timestamptz created_at_utc
    }

    files {
        uuid id PK
        varchar storage_key UK
        varchar original_file_name
        varchar content_type
        bigint size_bytes
        uuid owner_id
        varchar status
        timestamptz created_at_utc
    }

    jobs {
        uuid id PK
        varchar job_type
        uuid owner_id
        int status
        int progress
        int attempts
        int max_attempts
        timestamptz lease_until_utc
        varchar deduplication_key
        uuid result_file_id
        varchar error_message
        timestamptz created_at_utc
    }

    dictionary_types {
        uuid id PK
        varchar code UK
        varchar name
        varchar description
    }

    dictionary_items {
        uuid id PK
        uuid dictionary_type_id FK
        varchar value
        varchar label
        int sort_order
        boolean is_active
    }

    system_settings {
        varchar key PK
        varchar value
        varchar description
        timestamptz updated_at_utc
    }

    notifications {
        uuid id PK
        uuid recipient_id
        varchar title
        varchar link_url
        varchar event_key
        boolean is_read
        timestamptz created_at_utc
    }
```

> 另包含 ASP.NET Core Identity 标准关联表：`user_roles`、`user_claims`、`user_logins`、`role_claims`、`user_tokens`。

---

## 2. 唯一性约束、索引与并发控制

### S3 平台表

| 表 | 约束与生命周期 |
| --- | --- |
| `job_schedules` | 按 `Status` 和 `NextRunAtUtc` 扫描到期计划。负责人停用时需要其身份的计划暂停，等待交接 |
| `schedule_runs` | 对计划与计划触发时刻建唯一索引。非空手动请求键按计划去重。通过 `JobId` 追溯执行任务 |
| `setting_revisions` | `Group` 与 `VersionNumber` 联合唯一。历史恢复会生成新版本，保留来源 `RestoredFromRevisionId` |
| `module_states` | 保存模块运行状态和并发版本。排空期间等待在途任务完成，重新启用保留原有历史和暂停状态 |

两版分别沿用自己的迁移链。S3 末次迁移为 Framework 的 `20261216203048_FrameworkS3PlatformCapabilities` 和 Full 的 `20261216202200_S3PlatformCapabilities`。

| 表名 | 唯一约束 / 唯一索引 | 查询与范围索引 | 并发控制与引用策略 |
| :--- | :--- | :--- | :--- |
| `departments` | `UX(code)` | `IX(parent_id, sort_order)` | `parent_id` 使用 `Restrict`，禁止自父节点与循环引用 |
| `users` | Identity `NormalizedUserName` 唯一 | `IX(department_id)` | `department_id` 使用 `Restrict`；禁用/改密/角色变更轮换 `SecurityStamp` |
| `roles` | Identity `NormalizedName` 唯一 | — | `RowVersion` 乐观并发令牌，防止同时改写授权覆盖 |
| `role_permission_scopes` | `UX(role_id, permission_code)` | `role_id` 外键 `Cascade` | 每角色每权限码唯一一条范围配置，按操作独立生效 |
| `expense_requests` | — | `IX(status, department_id_snapshot, created_at_utc)`、`IX(applicant_id, created_at_utc)` | `RowVersion` 乐观并发令牌（双主管并发审批返回 `409`）；`amount` 为 `numeric(18,2)`；外键均 `Restrict` |
| `expense_actions` | — | `IX(expense_request_id, created_at_utc)` | 追加式业务时间线，随单据 `Cascade` 关系定义，业务层禁止删除 |
| `audit_events` | — | `IX(created_at_utc)`、`IX(trace_id)` | 只追加（Append-only），普通管理员与业务接口禁止更新/删除 |
| `files` | `UX(storage_key)` | `IX(owner_id)` | 物理路径仅使用 GUID `storage_key`，不使用原始文件名 |
| `jobs` | 非失败任务的非空批次键按用户、任务类型唯一 | `IX(status, lease_until_utc, created_at_utc)`、`IX(owner_id, created_at_utc, id)` | 租约支持多 Worker 原子领取与超时恢复 |
| `job_receipts` | `UX(owner_id, job_type, deduplication_key)` | `PK(id)` 沿用原任务 ID | 仅保留已清理成功批次的标识、尝试次数和时间信息，不保存导入内容 |
| `dictionary_types` | `UX(code)` | — | 编码全局唯一 |
| `dictionary_items` | `UX(dictionary_type_id, value)` | `dictionary_type_id` 外键 `Cascade` | 同类型下键值唯一 |
| `system_settings` | `PK(key)` | — | 仅允许代码白名单内的非敏感键写入 |
| `notifications` | `UX(recipient_id, event_key)` | `IX(recipient_id, is_read, created_at_utc)` | 唯一事件键保证同一业务事件重试不产生重复通知 |

---

## 3. 对象生命周期规则（可停用 / 可归档 / 不可删除）

| 实体 / 表 | 是否可停用 | 是否可归档 | 是否可物理删除 | 业务规则说明 |
| :--- | :--- | :--- | :--- | :--- |
| `departments` | **是**（受控） | 否 | **否** | 存在活跃下级部门或活跃用户时拒绝停用（`409`），须先转移后停用；历史费用单据快照永久引用 |
| `users` | **是**（`disable`） | 是（离职后） | **否** | 离职首先禁用账号并撤销旧会话，不删除历史单据与审计记录；保护最后一名有效 `SystemAdmin` 不被禁用 |
| `roles` | 否 | 否 | 仅未分配的非系统角色 | `IsSystemProtected = true` 的系统角色禁止普通管理员修改或删除 |
| `expense_requests` | 否 | 是（终态归档） | **否** | `Approved`/`Rejected`/`Withdrawn` 为不可变终态；重提通过新建草稿实现，不覆盖历史记录 |
| `expense_actions` | 否 | 随单据归档 | **否** | 业务审批时间线，永久只追加 |
| `audit_events` | 否 | **是**（受限运维） | **否**（业务层严禁） | 普通管理员不可改删；仅受限运维流程按合规保留策略归档/清理 |
| `files` | 否 | 否 | **是**（仅过期导出产物） | 导出 CSV 结果文件按 `ExportRetentionDays` 自动过期清理；审批附件随单据保留策略管理 |
| `jobs` | 否 | 是（历史任务清理） | 仅清理超过保留期且没有活动结果文件的成功任务 | 删除任务与写入批次回执在同一条 SQL 中完成 |
| `job_receipts` | 否 | 否 | 否 | 长期保留，每个已清理的成功批次一条。升级前已删除的批次键无法从费用行自动还原 |
| `dictionary_items` | **是** | 否 | **否** | 停用后禁止新表单选择，但历史单据仍可正常反显标签名称 |
| `system_settings` | 否 | 否 | **否** | 代码白名单固定项，只允许受权更新值并写审计 |
| `notifications` | 否 | 是（按保留期清理） | 仅受限运维清理已读旧通知 | 用户仅可标记已读，不可越权访问他人通知 |

---

## 4. 敏感字段隐私与保留治理矩阵

> **合规声明**：审计记录、业务财务凭证与备份介质的保留规则不必相同，且必须支持法务/合规要求的留存例外（Legal Hold）。下表中涉及法务或业务合规的保留期限**严禁凭空编造**，统一标注为 **`待业务与法务确认`**。

| 资源 / 表 | 敏感字段清单 | 允许访问角色 | 脱敏与日志禁令 | 保留期限 | 清理责任人 |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `users` / Identity 关联表 | `PasswordHash`、`SecurityStamp`、MFA 密钥、一次性激活令牌摘要、个人姓名/账号 | 凭据字段仅后端认证模块内部；基础档案按 `users.read` 范围访问 | 严禁返回凭据字段至任何 API；严禁写入运行日志或审计明细 | 账号禁用保留历史引用；个人资料脱敏/保留期：**待业务与法务确认** | 人事/法务审批 + 运维执行（受控脚本） |
| `expense_requests` / `expense_actions` | `Amount`、`Reason`、申请人、部门快照、审批意见 | 按 `expenses.read` 实时数据范围授权的角色 | 运行日志仅记方法/路由/状态/耗时/`traceId`，不记录请求体；跨范围返回 `404` | 财务单据保留期（含合规留存例外）：**待财务与法务确认** | 财务负责人审批 + DBA/运维归档 |
| `audit_events` | `ActorId`、`ActorName`、`MetadataJson`（仅白名单字段） | 独立 `Auditor`（持有 `audit.read`；`SystemAdmin` 默认无权） | 写入前经白名单过滤，绝不含密码、Cookie、CSRF/会话令牌、MFA 密钥 | 审计热存与冷归档保留期：**待安全合规与法务确认** | 安全合规审批 + 受限运维归档（普通管理员不可改删） |
| `files`（私有附件与导出 CSV） | 发票附件、含费用明细的导出 CSV | 绑定文件拥有者或对应业务/导出实时授权用户 | 私有目录/对象存储，默认不暴露公网；下载时复核权限 | 导出结果默认按配置自动清理（如 `ExportRetentionDays=7` 可配）；业务附件：**待财务与法务确认** | 自动清理任务（导出产物）/ 运维按策略归档（附件） |
| `notifications` | `Title`、`LinkUrl` | 仅收件人本人（`RecipientId == CurrentUserId`） | 标题禁止泄露敏感金额或个人隐私；跳转目标 API 二次鉴权 | 站内通知保留期：**待业务确认**（建议 90–180 天可配） | 受限运维定时任务 |
| 数据库/密钥备份介质 | 全库快照、私有文件备份、Data Protection 密钥备份 | 仅受控基础设施/DBA 最小权限账户 | 加密存储，禁止暴露公网，环境间严格隔离 | 备份保留与加密轮换周期：**待运维与合规确认** | 基础设施/SRE 负责人 |
