using System.Net;
using System.Net.Sockets;
using EnterpriseAdmin.Api.Modules.Logging.Contracts;

namespace EnterpriseAdmin.Api.Modules.Logging.Pipeline;

/// <summary>
/// Privacy-preserving offline IP location resolver (never sends user IPs to external APIs).
/// Replace via DI with an offline ip2region / MaxMind implementation when city-level resolution is desired.
/// </summary>
public sealed class DefaultIpLocationResolver : IIpLocationResolver
{
    public string Resolve(string? ipAddress)
    {
        if (string.IsNullOrWhiteSpace(ipAddress))
        {
            return "未知";
        }

        var trimmed = ipAddress.Trim();
        if (!IPAddress.TryParse(trimmed, out var ip))
        {
            return "未知";
        }

        if (ip.IsIPv4MappedToIPv6)
        {
            ip = ip.MapToIPv4();
        }

        if (IPAddress.IsLoopback(ip))
        {
            return "本机回环";
        }

        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = ip.GetAddressBytes();
            // 10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16
            if (bytes[0] == 10
                || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                || (bytes[0] == 192 && bytes[1] == 168))
            {
                return "局域网 (内网)";
            }

            // 100.64.0.0/10 CGNAT or 169.254.0.0/16 Link-Local
            if ((bytes[0] == 100 && bytes[1] is >= 64 and <= 127)
                || (bytes[0] == 169 && bytes[1] == 254))
            {
                return "私有/保留网络";
            }

            return "公网地址";
        }

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal)
            {
                return "局域网 (IPv6)";
            }

            var bytes = ip.GetAddressBytes();
            // fc00::/7 Unique Local Address
            if ((bytes[0] & 0xFE) == 0xFC)
            {
                return "局域网 (IPv6 ULA)";
            }

            return "公网地址 (IPv6)";
        }

        return "未知";
    }
}

/// <summary>
/// Resolves localized Chinese operation titles and stable i18n title keys from controller/action metadata.
/// Covers every real Controller.Action write/audited endpoint across Full and Framework editions.
/// </summary>
public sealed class DefaultOperationTitleResolver : IOperationTitleResolver
{
    private static readonly Dictionary<string, (string TitleKey, string LocalizedTitle, string ModuleKey)> ExactTitles =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Auth & Sessions
            ["auth.login"] = ("op.auth.login", "用户登录", "auth"),
            ["auth.logout"] = ("op.auth.logout", "退出登录", "auth"),
            ["auth.changepassword"] = ("op.auth.change_password", "修改密码", "auth"),
            ["sessions.revokemine"] = ("op.sessions.revoke_mine", "下线本人指定会话", "auth"),
            ["sessions.revokemyothers"] = ("op.sessions.revoke_my_others", "下线本人其他设备会话", "auth"),
            ["sessions.adminrevoke"] = ("op.sessions.admin_revoke", "管理员强制下线会话", "auth"),
            ["sessions.adminrevokeall"] = ("op.sessions.admin_revoke_all", "管理员下线用户全部会话", "auth"),

            // Organization (Departments, Positions, Users, UserBatches)
            ["departments.create"] = ("op.departments.create", "新建部门", "organization"),
            ["departments.update"] = ("op.departments.update", "更新部门", "organization"),
            ["positions.create"] = ("op.positions.create", "新建岗位", "organization"),
            ["positions.update"] = ("op.positions.update", "更新岗位", "organization"),
            ["users.create"] = ("op.users.create", "新建用户", "organization"),
            ["users.update"] = ("op.users.update", "更新用户资料", "organization"),
            ["users.assignroles"] = ("op.users.assign_roles", "分配用户角色", "organization"),
            ["users.disable"] = ("op.users.disable", "停用用户账号", "organization"),
            ["users.enable"] = ("op.users.enable", "启用用户账号", "organization"),
            ["users.resetpassword"] = ("op.users.reset_password", "重置用户密码", "organization"),
            ["users.unlock"] = ("op.users.unlock", "解锁用户账号", "organization"),
            ["userbatches.preview"] = ("op.user_batches.preview", "预览用户批量变更", "organization"),
            ["userbatches.confirm"] = ("op.user_batches.confirm", "确认执行用户批量变更", "organization"),

            // Permissions & Menus
            ["permissions.createrole"] = ("op.permissions.create_role", "新建角色", "permissions"),
            ["permissions.updaterole"] = ("op.permissions.update_role", "更新角色", "permissions"),
            ["permissions.deleterole"] = ("op.permissions.delete_role", "删除角色", "permissions"),
            ["permissions.clonerole"] = ("op.permissions.clone_role", "克隆角色", "permissions"),
            ["permissions.updaterolegrants"] = ("op.permissions.update_role_grants", "配置角色权限与数据范围", "permissions"),
            ["permissions.addrolemembers"] = ("op.permissions.add_role_members", "添加角色成员", "permissions"),
            ["permissions.removerolemember"] = ("op.permissions.remove_role_member", "移除角色成员", "permissions"),
            ["menus.create"] = ("op.menus.create", "新建菜单/按钮", "permissions"),
            ["menus.update"] = ("op.menus.update", "更新菜单/按钮", "permissions"),
            ["menus.delete"] = ("op.menus.delete", "删除菜单/按钮", "permissions"),

            // System (Settings, Dictionaries, Cache, DataRetention, Modules, Notifications)
            ["settings.update"] = ("op.settings.update", "更新系统参数", "system"),
            ["settings.patchgroup"] = ("op.settings.patch_group", "批量更新系统参数组", "system"),
            ["settings.restorerevision"] = ("op.settings.restore_revision", "回滚系统参数版本", "system"),
            ["dictionaries.create"] = ("op.dictionaries.create", "新建数据字典类型", "system"),
            ["dictionaries.additem"] = ("op.dictionaries.add_item", "新建数据字典项", "system"),
            ["dictionaries.updateitem"] = ("op.dictionaries.update_item", "更新数据字典项", "system"),
            ["cache.evictall"] = ("op.cache.evict_all", "清空全部系统缓存", "system"),
            ["cache.evictregion"] = ("op.cache.evict_region", "清理指定缓存区域", "system"),
            ["cache.evicttarget"] = ("op.cache.evict_target", "清理指定缓存目标", "system"),
            ["cache.warmupall"] = ("op.cache.warmup_all", "预热全部系统缓存", "system"),
            ["cache.warmupregion"] = ("op.cache.warmup_region", "预热指定缓存区域", "system"),
            ["dataretention.preview"] = ("op.data_retention.preview", "预览数据保留清理", "system"),
            ["modules.preview"] = ("op.modules.preview", "预览模块启停影响", "system"),
            ["modules.updatestate"] = ("op.modules.update_state", "切换模块启停状态", "system"),
            ["modules.updateagentpolicy"] = ("op.modules.update_agent_policy", "更新模块 AI 能力策略", "system"),
            ["notifications.markasread"] = ("op.notifications.mark_as_read", "标记单条通知已读", "system"),
            ["notifications.readall"] = ("op.notifications.read_all", "标记全部通知已读", "system"),

            // Announcements
            ["announcements.create"] = ("op.announcements.create", "创建公告草稿", "announcements"),
            ["announcements.edit"] = ("op.announcements.edit", "更新公告内容", "announcements"),
            ["announcements.preview"] = ("op.announcements.preview", "预览公告受众范围", "announcements"),
            ["announcements.publish"] = ("op.announcements.publish", "发布公告", "announcements"),
            ["announcements.withdraw"] = ("op.announcements.withdraw", "撤回公告", "announcements"),
            ["announcements.schedule"] = ("op.announcements.schedule", "设置公告定时发布", "announcements"),
            ["announcements.cancelschedule"] = ("op.announcements.cancel_schedule", "取消公告定时发布", "announcements"),
            ["announcements.acknowledge"] = ("op.announcements.acknowledge", "确认已读公告", "announcements"),

            // Transfers (Position import/export)
            ["transfers.preview"] = ("op.transfers.preview", "预览岗位导入", "transfers"),
            ["transfers.confirm"] = ("op.transfers.confirm", "确认执行岗位导入", "transfers"),
            ["transfers.errors"] = ("op.transfers.errors", "导出岗位导入错误明细", "transfers"),
            ["transfers.export"] = ("op.transfers.export", "提交岗位导出任务", "transfers"),

            // Jobs & Recurring Tasks
            ["jobs.downloadresult"] = ("op.jobs.download_result", "下载异步任务结果文件", "jobs"),
            ["jobs.retry"] = ("op.jobs.retry", "重试后台任务", "jobs"),
            ["recurringtasks.create"] = ("op.recurring.create", "新建定时任务", "jobs"),
            ["recurringtasks.update"] = ("op.recurring.update", "更新定时任务", "jobs"),
            ["recurringtasks.toggle"] = ("op.recurring.toggle", "启停定时任务", "jobs"),
            ["recurringtasks.trigger"] = ("op.recurring.trigger", "手动触发定时任务", "jobs"),
            ["recurringtasks.delete"] = ("op.recurring.delete", "删除定时任务", "jobs"),

            // Files
            ["files.upload"] = ("op.files.upload", "上传文件", "files"),
            ["files.delete"] = ("op.files.delete", "删除文件", "files"),
            ["files.restore"] = ("op.files.restore", "恢复已删除文件", "files"),

            // Personal Center (Me)
            ["me.patchpreferences"] = ("op.me.patch_preferences", "更新个人偏好设置", "profile"),
            ["me.updateavatar"] = ("op.me.update_avatar", "更换个人头像", "profile"),
            ["me.deleteavatar"] = ("op.me.delete_avatar", "移除个人头像", "profile"),

            // Setup Wizard
            ["setup.complete"] = ("op.setup.complete", "完成系统初始化向导", "setup"),

            // Monitoring & Alerts
            ["alerts.acknowledgealert"] = ("op.alerts.acknowledge", "确认监控告警", "monitoring"),
            ["alerts.updaterule"] = ("op.alerts.update_rule", "更新监控告警规则", "monitoring"),
            ["monitoring.samplenow"] = ("op.monitoring.sample_now", "手动采集系统监控快照", "monitoring"),

            // Expenses (Full edition)
            ["expenses.create"] = ("op.expenses.create", "新建费用申请", "expenses"),
            ["expenses.update"] = ("op.expenses.update", "更新费用草稿", "expenses"),
            ["expenses.submit"] = ("op.expenses.submit", "提交费用审批", "expenses"),
            ["expenses.approve"] = ("op.expenses.approve", "审批通过费用申请", "expenses"),
            ["expenses.reject"] = ("op.expenses.reject", "审批驳回费用申请", "expenses"),
            ["expenses.withdraw"] = ("op.expenses.withdraw", "撤回费用申请", "expenses"),
            ["expenses.delete"] = ("op.expenses.delete", "删除费用草稿", "expenses"),
            ["expenses.enqueueexport"] = ("op.expenses.export", "提交费用导出任务", "expenses"),
            ["expenses.enqueueimport"] = ("op.expenses.import", "提交费用导入任务", "expenses"),

            // Assets (Full edition)
            ["assets.create"] = ("op.assets.create", "新建资产记录", "assets"),
            ["assets.update"] = ("op.assets.update", "更新资产记录", "assets"),
            ["assets.deactivate"] = ("op.assets.deactivate", "停用/报废资产记录", "assets"),
            ["assets.delete"] = ("op.assets.delete", "删除资产记录", "assets"),

            // Logging
            ["logging.exportoperationlogs"] = ("op.logging.export", "导出操作日志", "logging"),

            // Agents
            ["agentproviders.create"] = ("op.agent_providers.create", "新建模型供应商", "agents"),
            ["agentproviders.update"] = ("op.agent_providers.update", "更新模型供应商", "agents"),
            ["agentproviders.delete"] = ("op.agent_providers.delete", "删除模型供应商", "agents"),
            ["agentproviders.setactive"] = ("op.agent_providers.set_active", "切换默认模型供应商", "agents"),
            ["agentproviders.setdefault"] = ("op.agent_providers.set_default", "设为默认模型供应商", "agents"),
            ["agentproviders.test"] = ("op.agent_providers.test", "测试模型供应商连通性", "agents"),
            ["agentproviders.discovermodels"] = ("op.agent_providers.discover_models", "发现供应商可用模型", "agents"),
            ["agentmcpservers.create"] = ("op.agent_mcp_servers.create", "新建 MCP 工具服务", "agents"),
            ["agentmcpservers.update"] = ("op.agent_mcp_servers.update", "更新 MCP 工具服务", "agents"),
            ["agentmcpservers.delete"] = ("op.agent_mcp_servers.delete", "删除 MCP 工具服务", "agents"),
            ["agentmcpservers.test"] = ("op.agent_mcp_servers.test", "探测 MCP 工具服务", "agents"),
            ["agentskills.create"] = ("op.agent_skills.create", "新建运维手册技能", "agents"),
            ["agentskills.update"] = ("op.agent_skills.update", "更新运维手册技能", "agents"),
            ["agentskills.delete"] = ("op.agent_skills.delete", "删除运维手册技能", "agents"),
            ["agentdefinitions.create"] = ("op.agent_definitions.create", "新建智能体定义", "agents"),
            ["agentdefinitions.update"] = ("op.agent_definitions.update", "更新智能体定义", "agents"),
            ["agentdefinitions.clone"] = ("op.agent_definitions.clone", "克隆智能体定义", "agents"),
            ["agentdefinitions.resetbuiltin"] = ("op.agent_definitions.reset_builtin", "重置内置智能体", "agents"),
            ["agentdefinitions.delete"] = ("op.agent_definitions.delete", "删除智能体定义", "agents"),
            ["agentdefinitions.rollback"] = ("op.agent_definitions.rollback", "回滚智能体版本", "agents"),
            ["agentdefinitions.import"] = ("op.agent_definitions.import", "导入智能体定义", "agents"),
            ["agentguardrails.createrule"] = ("op.agent_guardrails.create_rule", "新建安全护栏规则", "agents"),
            ["agentguardrails.updaterule"] = ("op.agent_guardrails.update_rule", "更新安全护栏规则", "agents"),
            ["agentguardrails.deleterule"] = ("op.agent_guardrails.delete_rule", "删除安全护栏规则", "agents"),
            ["agentguardrails.evaluate"] = ("op.agent_guardrails.evaluate", "测试安全护栏规则", "agents"),
            ["agentdigests.trigger"] = ("op.agent_digests.trigger", "触发运维巡检日报", "agents"),
            ["agentknowledge.createcollection"] = ("op.agent_knowledge.create_collection", "新建知识库集合", "agents"),
            ["agentknowledge.updatecollection"] = ("op.agent_knowledge.update_collection", "更新知识库集合", "agents"),
            ["agentknowledge.deletecollection"] = ("op.agent_knowledge.delete_collection", "删除知识库集合", "agents"),
            ["agentknowledge.ingestdocument"] = ("op.agent_knowledge.ingest_document", "导入知识库文档", "agents"),
            ["agentknowledge.uploaddocument"] = ("op.agent_knowledge.upload_document", "上传知识库文件", "agents"),
            ["agentknowledge.deletedocument"] = ("op.agent_knowledge.delete_document", "删除知识库文档", "agents"),
            ["agentknowledge.search"] = ("op.agent_knowledge.search", "检索知识库向量", "agents"),
            ["agentknowledge.syncalertdiagnoses"] = ("op.agent_knowledge.sync_alert_diagnoses", "同步告警诊断至知识库", "agents"),
            ["agentmemories.create"] = ("op.agent_memories.create", "新建智能体记忆", "agents"),
            ["agentmemories.update"] = ("op.agent_memories.update", "更新智能体记忆", "agents"),
            ["agentmemories.delete"] = ("op.agent_memories.delete", "删除智能体记忆", "agents"),
            ["agentworkflows.create"] = ("op.agent_workflows.create", "新建多智能体工作流", "agents"),
            ["agentworkflows.update"] = ("op.agent_workflows.update", "更新多智能体工作流", "agents"),
            ["agentworkflows.clone"] = ("op.agent_workflows.clone", "克隆多智能体工作流", "agents"),
            ["agentworkflows.delete"] = ("op.agent_workflows.delete", "删除多智能体工作流", "agents"),
            ["agentworkflows.startrun"] = ("op.agent_workflows.start_run", "启动多智能体工作流", "agents"),
            ["agentworkflows.submitapproval"] = ("op.agent_workflows.submit_approval", "审批工作流检查点", "agents"),
            ["agentworkflows.resumecheckpoint"] = ("op.agent_workflows.resume_checkpoint", "恢复工作流检查点", "agents"),
            ["agents.createsession"] = ("op.agents.create_session", "新建智能体会话", "agents"),
            ["agents.deletesession"] = ("op.agents.delete_session", "删除智能体会话", "agents"),
            ["agents.renamesession"] = ("op.agents.rename_session", "重命名智能体会话", "agents"),
            ["agents.togglesessionpin"] = ("op.agents.toggle_session_pin", "置顶或取消置顶会话", "agents"),
            ["agents.switchsessionmodel"] = ("op.agents.switch_session_model", "切换会话模型", "agents"),
            ["agents.switchsessionmode"] = ("op.agents.switch_session_mode", "切换会话模式", "agents"),
            ["agents.switchactivebranch"] = ("op.agents.switch_active_branch", "切换对话分支", "agents"),
            ["agents.streammessage"] = ("op.agents.stream_message", "发送智能体流式消息", "agents"),
            ["agents.streammessagewithattachments"] = ("op.agents.stream_message_attachments", "发送带附件的智能体消息", "agents"),
            ["agents.streamapproval"] = ("op.agents.stream_approval", "提交智能体工具审批", "agents"),
            ["agents.startsessionrun"] = ("op.agents.start_session_run", "启动智能体后台运行", "agents"),
            ["agents.startsessionrunwithattachments"] = ("op.agents.start_session_run_attachments", "启动带附件的智能体运行", "agents"),
            ["agents.startapprovalrun"] = ("op.agents.start_approval_run", "审批并继续智能体运行", "agents"),
            ["agents.starteditrun"] = ("op.agents.start_edit_run", "编辑消息并重跑智能体", "agents"),
            ["agents.startreloadrun"] = ("op.agents.start_reload_run", "重新生成智能体回复", "agents"),
            ["agents.cancelrun"] = ("op.agents.cancel_run", "取消智能体运行", "agents"),
            ["agents.injectrunmessage"] = ("op.agents.inject_run_message", "向运行中智能体注入消息", "agents"),
            ["agents.submitmessagefeedback"] = ("op.agents.submit_feedback", "提交消息反馈", "agents"),
            ["agents.deletemessagefeedback"] = ("op.agents.delete_feedback", "删除消息反馈", "agents"),
            ["agents.triggeralertdiagnosis"] = ("op.agents.trigger_alert_diagnosis", "触发告警 AI 诊断", "agents")
        };

    private static readonly Dictionary<string, string> ResourceChineseNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["users"] = "用户",
        ["userbatches"] = "用户批量操作",
        ["departments"] = "部门",
        ["positions"] = "岗位",
        ["permissions"] = "角色权限",
        ["menus"] = "菜单",
        ["settings"] = "系统参数",
        ["dictionaries"] = "数据字典",
        ["announcements"] = "公告",
        ["transfers"] = "岗位导入导出",
        ["expenses"] = "费用申请",
        ["assets"] = "资产",
        ["files"] = "文件",
        ["jobs"] = "后台任务",
        ["recurringtasks"] = "定时任务",
        ["sessions"] = "会话",
        ["alerts"] = "监控告警",
        ["monitoring"] = "系统监控",
        ["notifications"] = "站内通知",
        ["modules"] = "功能模块",
        ["cache"] = "系统缓存",
        ["dataretention"] = "数据保留策略",
        ["me"] = "个人设置",
        ["setup"] = "系统初始化",
        ["logging"] = "审计日志",
        ["agents"] = "智能体会话",
        ["agentproviders"] = "模型供应商",
        ["agentmcpservers"] = "MCP 工具服务",
        ["agentskills"] = "运维手册技能",
        ["agentdefinitions"] = "智能体定义",
        ["agentguardrails"] = "安全策略护栏",
        ["agentdigests"] = "巡检日报",
        ["agentknowledge"] = "向量知识库",
        ["agentmemories"] = "智能体记忆",
        ["agentworkflows"] = "多智能体工作流"
    };

    internal static bool HasExactTitle(string controllerName, string actionName) =>
        ExactTitles.ContainsKey($"{controllerName}.{actionName}");

    public OperationTitleResult Resolve(string controllerName, string actionName, string httpMethod, string requestPath)
    {
        var key = $"{controllerName}.{actionName}";
        if (ExactTitles.TryGetValue(key, out var exact))
        {
            return new OperationTitleResult(exact.TitleKey, exact.LocalizedTitle, exact.ModuleKey);
        }

        var moduleKey = InferModuleKey(controllerName, requestPath);
        var resourceLabel = ResourceChineseNames.TryGetValue(controllerName, out var cn) ? cn : controllerName;
        var verbLabel = InferVerbChinese(actionName, httpMethod);
        var titleKey = $"op.{controllerName.ToLowerInvariant()}.{actionName.ToLowerInvariant()}";
        return new OperationTitleResult(titleKey, $"{verbLabel}{resourceLabel}", moduleKey);
    }

    private static string InferVerbChinese(string actionName, string httpMethod)
    {
        var lower = actionName.ToLowerInvariant();
        if (lower.Contains("create") || lower.Contains("add")) return "新建";
        if (lower.Contains("delete") || lower.Contains("remove")) return "删除";
        if (lower.Contains("restore")) return "恢复";
        if (lower.Contains("export")) return "导出";
        if (lower.Contains("import")) return "导入";
        if (lower.Contains("approve")) return "审批通过";
        if (lower.Contains("reject")) return "驳回";
        if (lower.Contains("submit")) return "提交";
        if (lower.Contains("publish")) return "发布";
        if (lower.Contains("withdraw")) return "撤回";
        if (lower.Contains("revoke")) return "撤销";
        if (lower.Contains("trigger") || lower.Contains("run")) return "触发";
        if (lower.Contains("download")) return "下载";
        if (lower.Contains("upload")) return "上传";
        if (lower.Contains("update") || lower.Contains("edit") || lower.Contains("save") || lower.Contains("patch"))
            return "更新";

        return httpMethod.ToUpperInvariant() switch
        {
            "POST" => "提交",
            "PUT" or "PATCH" => "修改",
            "DELETE" => "删除",
            _ => "操作"
        };
    }

    private static string InferModuleKey(string controllerName, string requestPath)
    {
        var c = controllerName.ToLowerInvariant();
        if (c is "users" or "userbatches" or "departments" or "positions") return "organization";
        if (c is "permissions" or "menus") return "permissions";
        if (c is "auth" or "sessions") return "auth";
        if (c is "settings" or "dictionaries" or "cache" or "dataretention" or "modules" or "notifications") return "system";
        if (c is "jobs" or "recurringtasks") return "jobs";
        if (c is "files") return "files";
        if (c is "announcements") return "announcements";
        if (c is "transfers") return "transfers";
        if (c is "alerts" or "monitoring") return "monitoring";
        if (c is "expenses") return "expenses";
        if (c is "assets") return "assets";
        if (c is "me") return "profile";
        if (c is "setup") return "setup";
        if (c.StartsWith("agent", StringComparison.Ordinal)) return "agents";
        if (c is "logging" || requestPath.StartsWith("/api/v1/logging", StringComparison.OrdinalIgnoreCase)) return "logging";
        if (c.StartsWith("agent", StringComparison.Ordinal) || requestPath.StartsWith("/api/v1/agents", StringComparison.OrdinalIgnoreCase)) return "agents";
        return "core";
    }
}
