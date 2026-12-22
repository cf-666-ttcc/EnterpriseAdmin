import { expect, test as base } from '@playwright/test';
import type { MockUserProfile } from './mockAuth';

export const edition = process.env.E2E_EDITION ?? 'framework';
if (edition !== 'framework' && edition !== 'full') throw new Error(`Unknown E2E_EDITION: ${edition}`);
export const full = edition === 'full';

const coreRoutes = [
  ['/', 'dashboard', '工作台', 'DashboardPage'],
  ['/profile', 'profile', '个人中心', 'ProfilePage'],
  ['/notifications', 'notifications', '站内通知', 'NotificationsPage'],
  ['/jobs', 'jobs', '任务中心', 'JobsPage'],
  ['/files', 'files', '我的文件', 'FilesPage'],
  ['/organization/departments', 'departments', '部门管理', 'DepartmentsPage'],
  ['/organization/positions', 'positions', '岗位管理', 'PositionsPage'],
  ['/organization/users', 'users', '用户管理', 'UsersPage'],
  ['/permissions/roles', 'roles', '角色与权限', 'RolesPage'],
  ['/permissions/menus', 'menus', '菜单与按钮管理', 'MenusPage'],
  ['/system/dictionaries', 'dictionaries', '数据字典', 'DictionariesPage'],
  ['/system/settings', 'settings', '系统参数', 'SettingsPage'],
  ['/system/announcements', 'announcements', '公告管理', 'AnnouncementsPage'],
  ['/system/modules', 'modules', '模块管理', 'ModulesPage'],
  ['/jobs/recurring', 'schedules', '定时任务', 'RecurringJobsPage'],
  ['/logging/operations', 'logging.operations', '操作日志', 'OperationLogsPage'],
] as const;

const examples = [
  ['/expenses', 'expenses', '费用申请', 'ExpenseListPage'],
  ['/expenses/pending', 'expenses.pending', '待我审批', 'PendingApprovalPage'],
  ['/expenses/:id', 'expenses.detail', '申请详情', 'ExpenseDetailPage'],
  ['/assets', 'assets', '资产台账', 'AssetListPage'],
] as const;

export const routes = full ? [...coreRoutes, ...examples] : coreRoutes;
const accessibleRoutes = routes.map(([path, key, title, componentKey]) => ({
  path,
  title,
  componentKey,
  menuId: path === '/jobs/recurring' ? 'recurring_jobs' : key,
  code: path === '/jobs/recurring' ? 'menu.recurring_jobs' : `menu.${key}`,
  parentTitles: [],
  isVisible: path !== '/expenses/:id',
}));
const operator: MockUserProfile = {
  id: 'operator', userName: 'operator', displayName: '林晓岚', roles: ['Owner'],
  departmentName: '海棠研发部', email: 'operator@example.test',
  permissions: [
    'departments.read', 'departments.manage', 'positions.read', 'users.read', 'users.manage',
    'roles.read', 'menus.read', 'dictionaries.manage', 'settings.manage', 'announcements.publish',
    'modules.read', 'modules.manage', 'jobs.recurring.manage', 'logging.read',
    ...(full ? ['expenses.read', 'expenses.create', 'expenses.approve', 'assets.read', 'assets.manage'] : []),
  ],
  buttonCodes: [
    'btn.modules.manage', 'btn.departments.create', 'btn.users.create', 'btn.users.toggle', 'btn.settings.save', 'btn.announcements.publish',
    ...(full ? ['btn.assets.create', 'btn.expenses.create', 'btn.expenses.approve', 'btn.expenses.reject'] : []),
  ],
  accessibleRoutes,
  menus: accessibleRoutes.filter((item) => item.isVisible).map((item, sortOrder) => ({
    ...item, id: item.menuId, type: 'Menu', sortOrder, children: [],
  })),
};

const now = '2026-12-15T08:00:00Z';
const defaults = {
  siteName: 'I18n Lab', defaultLocale: 'zh-CN', defaultTimezone: 'Asia/Shanghai', defaultDateFormat: 'YYYY-MM-DD',
};
const announcement = { id: 'news', title: '冬季调休安排', publishedAtUtc: now, requireAcknowledgement: true };
const personal = {
  id: 'personal', title: announcement.title, messageKey: null, messageParams: {},
  linkUrl: '/notifications?announcement=news', pendingAcknowledgement: true,
};
const notifications = [
  personal,
  { id: 'expired', title: '', messageKey: 'schedule.expired', messageParams: { name: '月末归档' }, linkUrl: '/jobs/recurring' },
  { id: 'legacy', title: '计划任务「旧报表」已过期未执行', messageKey: null, messageParams: {} },
  { id: 'unknown', title: '保留原始通知', messageKey: 'custom.notice', messageParams: {} },
  ...(full ? [{
    id: 'submitted', title: '', messageKey: 'expense.submitted', linkUrl: '/expenses/pending',
    messageParams: { applicantName: '顾南乔', amount: '328.50', currency: 'CNY' },
  }] : []),
].map((item) => ({ isRead: false, createdAtUtc: now, pendingAcknowledgement: false, ...item }));
const jobs = ['positions.export', ...(full ? ['ExpenseImport', 'ExpenseExport'] : [])].map((jobType, index) => ({
  id: `job-${index}`, jobType, status: 'Succeeded', progress: 100, attempts: 1, maxAttempts: 3, createdAtUtc: now,
}));
const draft = {
  id: 'draft-01', applicantId: operator.id, applicantName: operator.displayName, departmentNameSnapshot: '原研发一部',
  reason: '高铁差旅报销', amount: '328.50', currency: 'CNY', status: 'Draft', rowVersion: '1', createdAtUtc: now, updatedAtUtc: now,
};

function list(items: unknown[]) {
  return { items, page: 1, pageSize: 20, total: items.length };
}

const reads: Record<string, unknown> = {
  '/setup/status': {
    requiresSetup: false, setupWizardEnabled: false, requiresSetupToken: false,
    edition: full ? 'Full' : 'Framework',
  },
  '/auth/me': operator,
  '/auth/csrf': { token: 'mock-csrf', headerName: 'X-CSRF-TOKEN' },
  '/settings/public': { ...defaults, primaryColor: '#1890ff', hasCustomLogo: false },
  '/me/profile': { ...operator, positionName: '测试工程师', createdAtUtc: now },
  '/notifications/unread-count': { count: notifications.length, pendingAcknowledgement: 1 },
  '/me/announcements/recent': [announcement],
  '/announcements': list([
    { ...announcement, status: 'Published' },
    { id: 'draft', title: '年会通知', status: 'Draft' },
  ]),
  '/jobs': list(jobs),
  '/files/purposes': {
    fileStorageEnabled: true, purposes: [
      { purpose: 'general', label: '通用文件' }, { purpose: 'avatar', label: '个人头像' },
    ],
  },
  '/files': list([{
    id: 'file', originalFileName: '差旅凭证.pdf', purpose: 'general', contentType: 'application/pdf',
    sizeBytes: 1024, status: 'Active', linkCount: 0, createdAtUtc: now,
  }]),
  '/departments/tree': [{ id: 'dept', name: operator.departmentName, code: 'RD', isActive: true, children: [] }],
  '/positions': list([{
    id: 'position', name: '质量专员', code: 'QA', departmentId: 'dept', departmentName: operator.departmentName,
    isActive: true, activeUserCount: 1, sortOrder: 1, createdAtUtc: now, updatedAtUtc: now,
  }]),
  '/users': list([{
    id: 'employee', userName: 'chen', displayName: '陈小满', isActive: true, roles: ['Reviewer'],
    departmentName: operator.departmentName, positionName: '质量专员', createdAtUtc: now,
  }]),
  '/roles': [{ id: 'reviewer', name: '华东复核员', menuIds: [], grants: [], isSystemProtected: false }],
  '/menus/tree': [{
    id: 'custom', title: '部门专属入口', code: 'menu.roles', path: '/permissions/roles', componentKey: 'RolesPage',
    type: 'Menu', isActive: true, isVisible: true, isPublic: false, sortOrder: 1, children: [],
  }],
  '/dictionaries': [{
    id: 'dict', code: 'region', name: '业务片区', items: [{ id: 'east', value: 'east', label: '华东片区', sortOrder: 1, isActive: true }],
  }],
  '/settings/groups': [{
    group: 'regional', displayName: '区域与格式', versionNumber: 1, items: [{
      key: 'DefaultTimezone', displayName: '默认显示时区', description: '默认显示时区', valueType: 'string',
      value: 'Asia/Shanghai', defaultValue: 'Asia/Shanghai', source: 'Saved', allowedRange: '合法 IANA 时区标识',
      effectiveTiming: '未自定义偏好的用户立即继承',
    }],
  }],
  '/modules': [{
    key: 'files', name: '文件中心', version: '1.0', status: 'Enabled', isRequired: false, configHealthy: true,
    dependencies: ['core'], dependents: [], inFlightJobCount: 0, activeScheduleCount: 0,
    updatedAtUtc: now, updatedByName: '方清', reason: '部门扩容',
  }],
  '/recurring-tasks/templates': [{
    templateKey: 'positions.export', displayName: '岗位导出', description: '导出岗位清单',
    defaultCron: '0 9 * * 5', defaultPayloadJson: '{}', ownerModuleKey: 'organization', moduleEnabled: true,
  }],
  '/recurring-tasks': list([{
    id: 'schedule', taskKey: 'positions.weekly-export', name: '周五岗位汇总', description: null,
    templateKey: 'positions.export', templateDisplayName: '岗位导出', ownerModuleKey: 'organization',
    templateAvailable: true, cronExpression: '0 9 * * 5', timezone: 'Asia/Shanghai', payloadJson: '{}',
    isEnabled: true, isBuiltIn: false, lastTriggeredAtUtc: now, nextExecutionUtc: now,
    createdAtUtc: now, updatedAtUtc: now,
  }]),
  '/logging/operations': list([{
    id: 'op-1', actorName: '邵一凡', action: 'Users.Create', titleKey: 'op.users.create', localizedTitle: '新建用户', moduleKey: 'organization', resourceType: 'User', httpMethod: 'POST', requestPath: '/api/v1/users', statusCode: 201, durationMs: 25, outcome: 'Success', traceId: 'audit-ok', createdAtUtc: now,
  }]),
  ...(full && {
    '/dashboard/summary': {
      pendingApprovalCount: 1, myDraftCount: 1, myPendingCount: 0, myApprovedCount: 0,
      visibleTotalCount: 2, visibleTotalAmountCny: '657.00',
    },
    '/assets': list([{ id: 'asset', assetCode: 'A01', name: '研发工作站', category: '办公设备', isActive: true, updatedAtUtc: now }]),
    '/expenses/draft-01': draft,
    '/expenses/draft-01/timeline': [{ id: 'create', action: 'Created', actorName: operator.displayName, reason: '保留历史说明', createdAtUtc: now }],
  }),
};

export const test = base.extend({
  page: async ({ page }, use) => {
    const failures: string[] = [];
    page.on('pageerror', (error) => failures.push(error.message));
    const preferences = {
      siteDefaults: defaults,
      appearance: { group: 'appearance', overrides: {}, effective: {} },
      home: { group: 'home', overrides: {}, effective: { defaultHomePath: '/' } },
      notifications: { group: 'notifications', overrides: {}, effective: { inAppEnabled: true } },
      locale: {
        group: 'locale', rowVersion: 'initial', overrides: { locale: 'zh-CN', timezone: 'Asia/Shanghai' },
        effective: { locale: 'zh-CN', timezone: 'Asia/Shanghai', dateFormat: 'YYYY-MM-DD' },
      },
    };
    await page.context().route('**/api/v1/**', async (route) => {
      const request = route.request();
      const { pathname, searchParams } = new URL(request.url());
      const path = pathname.slice('/api/v1'.length);
      if (request.method() === 'POST' && path === '/announcements/draft/preview') {
        return route.fulfill({ json: { title: '年会通知', body: '周五下午集合', count: 1, sample: ['林晓岚'], version: '1' } });
      }
      if (request.method() === 'PATCH' && path === '/me/preferences/locale') {
        const { locale } = request.postDataJSON().values;
        preferences.locale.overrides.locale = locale;
        preferences.locale.effective.locale = locale;
        preferences.locale.rowVersion = `version-${locale}`;
        return route.fulfill({ json: preferences.locale });
      }
      if (request.method() === 'GET') {
        if (path === '/me/preferences') return route.fulfill({ json: preferences });
        if (path === '/notifications') {
          const items = searchParams.get('filter') === 'pending' ? [notifications[0]] : notifications;
          return route.fulfill({ json: list(items) });
        }
        if (full && path === '/expenses') {
          const pending = searchParams.get('PendingApproval') === 'true'
            || searchParams.get('pendingApproval') === 'true';
          return route.fulfill({ json: list([pending ? {
            ...draft, id: 'pending-01', applicantId: 'other', applicantName: '顾南乔', status: 'PendingApproval',
            reason: '会务材料采购', submittedAtUtc: now,
          } : draft]) });
        }
        if (Object.hasOwn(reads, path)) return route.fulfill({ json: reads[path] });
      }
      failures.push(`Unexpected API: ${request.method()} ${request.url()}`);
      await route.abort('blockedbyclient');
    });
    await use(page);
    expect(failures).toEqual([]);
  },
});
