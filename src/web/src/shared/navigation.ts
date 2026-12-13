/**
 * Single Source of Truth for route permissions, menu paths, and breadcrumb labels.
 * Keeps sidebar navigation and route guards aligned with backend read/manage contracts.
 */
export const ROUTE_PERMISSIONS = {
  expenses: ['expenses.read'],
  expensesPending: ['expenses.approve'],
  departments: ['departments.read'],
  users: ['users.read'],
  roles: ['roles.read'],
  audit: ['audit.read'],
  dictionaries: ['dictionaries.manage'],
  settings: ['settings.manage'],
} as const;

export const BREADCRUMB_LABELS: Record<string, string> = {
  expenses: '费用申请',
  pending: '待我审批',
  jobs: '任务中心',
  organization: '组织架构',
  departments: '部门管理',
  users: '用户管理',
  permissions: '权限中心',
  roles: '角色与权限',
  audit: '审计日志',
  system: '系统管理',
  dictionaries: '数据字典',
  settings: '系统参数',
  notifications: '站内通知',
};

/**
 * Grouping path segments that have no standalone index route and must render as plain text in breadcrumbs.
 */
export const NON_LINKABLE_SEGMENTS = new Set(['organization', 'permissions', 'system']);

/**
 * Validates that a navigation link is a safe same-origin relative path (prevents open redirects).
 */
export function isSafeInternalPath(url: string | null | undefined): url is string {
  if (!url) return false;
  return url.startsWith('/') && !url.startsWith('//') && !url.startsWith('/\\');
}
