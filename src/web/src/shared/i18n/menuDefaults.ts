import type { AppLocale } from './types';

export interface BuiltInMenuLabel {
  zh: string;
  en: string;
}

/**
 * Default zh-CN / en-US display names for built-in menu & directory codes.
 * When an administrator renames a menu in the database (so `dbTitle !== entry.zh`),
 * the custom administrator name is preserved across locales (F07 + F08).
 */
export const BUILT_IN_MENU_LABELS: Record<string, BuiltInMenuLabel> = {
  'menu.dashboard': { zh: '工作台', en: 'Workbench' },
  'menu.profile': { zh: '个人中心', en: 'Personal Center' },
  'menu.notifications': { zh: '站内通知', en: 'Notifications' },
  'menu.jobs': { zh: '任务中心', en: 'Jobs Center' },
  'menu.recurring_jobs': { zh: '定时任务', en: 'Recurring Jobs' },
  'menu.files': { zh: '我的文件', en: 'My Files' },
  'dir.organization': { zh: '组织架构', en: 'Organization' },
  'menu.departments': { zh: '部门管理', en: 'Departments' },
  'menu.positions': { zh: '岗位管理', en: 'Positions' },
  'menu.users': { zh: '用户管理', en: 'Users' },
  'dir.permissions': { zh: '权限中心', en: 'Permissions' },
  'menu.roles': { zh: '角色与权限', en: 'Roles & Permissions' },
  'menu.menus': { zh: '菜单与按钮管理', en: 'Menus & Buttons' },
  'dir.system': { zh: '系统管理', en: 'System' },
  'menu.dictionaries': { zh: '数据字典', en: 'Dictionaries' },
  'menu.settings': { zh: '系统参数', en: 'System Settings' },
  'menu.announcements': { zh: '公告管理', en: 'Announcements' },
  'menu.modules': { zh: '模块管理', en: 'Modules' },
  'menu.cache': { zh: '缓存管理', en: 'Cache Management' },
  'menu.sessions': { zh: '在线会话', en: 'Online Sessions' },
  'dir.logging': { zh: '日志与链路中心', en: 'Logging & Tracing' },
  'menu.logging.correlation': { zh: '链路追踪与流向图', en: 'Trace Correlation' },
  'menu.logging.access': { zh: '访问日志', en: 'Access Logs' },
  'menu.logging.operations': { zh: '操作日志', en: 'Operation Logs' },
  'btn.logging.operations.export': { zh: '导出操作日志', en: 'Export Operation Logs' },
  'menu.logging.auth': { zh: '登录日志', en: 'Auth Logs' },
  'menu.logging.exceptions': { zh: '异常日志', en: 'Exception Logs' },
  'menu.logging.data_changes': { zh: '数据变更日志', en: 'Data Change Logs' },
  'menu.logging.field_changes': { zh: '字段变更历史', en: 'Field Change History' },
  'menu.logging.permission_changes': { zh: '权限变更日志', en: 'Permission Change Logs' },
  'menu.logging.policy_hits': { zh: '策略命中日志', en: 'Policy Hit Logs' },
  'menu.logging.outbound_http': { zh: '出站 HTTP 日志', en: 'Outbound HTTP Logs' },
  'menu.logging.system_events': { zh: '系统事件与消息日志', en: 'System Event Logs' },
  'dir.operations': { zh: '运行管理', en: 'Operations' },
  'menu.monitoring': { zh: '运行概况', en: 'Operational Overview' },
  'menu.alerts': { zh: '告警中心', en: 'Alerts Center' },
  'dir.agents': { zh: '智能体中心', en: 'AI Center' },
  'menu.agents': { zh: 'AI 工作台', en: 'AI Workbench' },
  'menu.agent_definitions': { zh: '智能体管理', en: 'Agent Studio' },
  'menu.agent_workflows': { zh: '多智能体工作流', en: 'Agent Workflows' },
  'menu.agent_digests': { zh: '巡检日报', en: 'Ops Digests' },
  'menu.agent_knowledge': { zh: '向量知识库', en: 'Knowledge Base' },
  'menu.agent_providers': { zh: '模型供应商', en: 'Model Providers' },
  'menu.agent_mcp_servers': { zh: 'MCP 工具服务', en: 'MCP Tool Servers' },
  'menu.agent_skills': { zh: '运维手册库', en: 'Runbook Skills' },
  'menu.agent_guardrails': { zh: '安全策略护栏', en: 'Policy Guardrails' },
  'btn.alerts.handle': { zh: '确认告警', en: 'Acknowledge Alert' },
  'btn.alerts.manage': { zh: '管理告警规则', en: 'Manage Alert Rules' },
  'btn.departments.create': { zh: '新建部门', en: 'Create Department' },
  'btn.departments.edit': { zh: '编辑部门', en: 'Edit Department' },
  'btn.departments.toggle': { zh: '启停部门', en: 'Toggle Department' },
  'btn.positions.create': { zh: '新建岗位', en: 'Create Position' },
  'btn.positions.edit': { zh: '编辑岗位', en: 'Edit Position' },
  'btn.positions.toggle': { zh: '启停岗位', en: 'Toggle Position' },
  'btn.positions.import': { zh: '导入岗位', en: 'Import Positions' },
  'btn.positions.export': { zh: '导出岗位', en: 'Export Positions' },
  'btn.users.create': { zh: '新建用户', en: 'Create User' },
  'btn.users.edit': { zh: '编辑用户', en: 'Edit User' },
  'btn.users.assign_roles': { zh: '分配角色', en: 'Assign Roles' },
  'btn.users.toggle': { zh: '启停账号', en: 'Toggle Account' },
  'btn.users.reset_password': { zh: '重置密码', en: 'Reset Password' },
  'btn.users.unlock': { zh: '解锁账号', en: 'Unlock Account' },
  'btn.roles.create': { zh: '新建角色', en: 'Create Role' },
  'btn.roles.edit': { zh: '编辑角色', en: 'Edit Role' },
  'btn.roles.grant': { zh: '配置权限', en: 'Configure Permissions' },
  'btn.roles.delete': { zh: '删除角色', en: 'Delete Role' },
  'btn.roles.clone': { zh: '克隆角色', en: 'Clone Role' },
  'btn.roles.members': { zh: '管理成员', en: 'Manage Members' },
  'btn.menus.create': { zh: '新建菜单/按钮', en: 'Create Menu or Button' },
  'btn.menus.edit': { zh: '编辑菜单/按钮', en: 'Edit Menu or Button' },
  'btn.menus.delete': { zh: '删除菜单/按钮', en: 'Delete Menu or Button' },
  'btn.dictionaries.manage': { zh: '管理数据字典', en: 'Manage Dictionaries' },
  'btn.settings.save': { zh: '保存系统参数', en: 'Save System Settings' },
  'btn.modules.manage': { zh: '管理模块启停', en: 'Enable or Disable Modules' },
  'btn.cache.manage': { zh: '清理与预热缓存', en: 'Evict & Warmup Cache' },
  'btn.sessions.revoke': { zh: '强制下线', en: 'Force Sign Out' },
  'btn.announcements.manage': { zh: '编辑公告', en: 'Edit Announcements' },
  'btn.announcements.publish': { zh: '发布公告', en: 'Publish Announcements' },
  'btn.announcements.withdraw': { zh: '撤回公告', en: 'Withdraw Announcements' },
  'btn.announcements.receipts': { zh: '查看回执', en: 'View Receipts' },
};

const permissionNames = new Map(Object.entries({
  'departments.read': 'View departments',
  'departments.manage': 'Manage departments',
  'positions.read': 'View positions',
  'positions.manage': 'Manage positions',
  'positions.import': 'Import positions',
  'positions.export': 'Export positions',
  'users.read': 'View users',
  'users.manage': 'Manage users',
  'roles.read': 'View role permissions',
  'roles.manage': 'Manage role permissions',
  'menus.read': 'View menus and buttons',
  'menus.manage': 'Manage menus and buttons',
  'files.manage': 'View storage and cleanup statistics',
  'jobs.recurring.manage': 'Manage recurring tasks',
  'logging.read': 'View logs and trace correlation',
  'logging.export': 'Export operation logs',
  'announcements.manage': 'Edit announcements',
  'announcements.publish': 'Publish announcements',
  'announcements.withdraw': 'Withdraw announcements',
  'announcements.receipts': 'View announcement receipts',
  'dictionaries.manage': 'Manage dictionaries',
  'settings.manage': 'Manage system settings',
  'modules.read': 'View module status',
  'modules.manage': 'Enable or disable modules',
  'cache.read': 'View cache runtime status and region stats',
  'cache.manage': 'Evict and warmup caches',
  'sessions.read': 'View online sessions',
  'sessions.manage': 'Force sign out online sessions',
  'monitoring.read': 'View operational overview and alerts',
  'alerts.handle': 'Acknowledge and handle alerts',
  'alerts.manage': 'Manage alert rules and thresholds',
  'agents.chat': 'Use AI operational troubleshooting assistant',
  'agents.manage': 'Manage AI agent providers and runtime settings',
}));

const ZH_TO_EN_MAP = new Map<string, string>(
  Object.values(BUILT_IN_MENU_LABELS).map((entry) => [entry.zh, entry.en]),
);

export function resolvePermissionName(code: string, name: string, locale: AppLocale): string {
  return locale === 'en-US' ? permissionNames.get(code) ?? name : name;
}

export function registerBuiltInMenuLabels(
  extra: Record<string, BuiltInMenuLabel>,
  permissions: Record<string, string>,
): void {
  for (const [code, name] of Object.entries(permissions)) permissionNames.set(code, name);
  for (const [code, label] of Object.entries(extra)) {
    BUILT_IN_MENU_LABELS[code] = label;
    ZH_TO_EN_MAP.set(label.zh, label.en);
  }
}

export function resolveBuiltInMenuTitle(
  code: string | null | undefined,
  dbTitle: string,
  locale: AppLocale,
): string {
  const trimmed = dbTitle.trim();
  if (!trimmed) return dbTitle;
  if (code) {
    const entry = BUILT_IN_MENU_LABELS[code];
    if (entry) {
      if (trimmed === entry.zh) {
        return locale === 'en-US' ? entry.en : entry.zh;
      }
      return dbTitle;
    }
  }
  return dbTitle;
}

export function resolveBuiltInTitleFallback(title: string, locale: AppLocale): string {
  if (locale !== 'en-US') return title;
  return ZH_TO_EN_MAP.get(title.trim()) ?? title;
}
