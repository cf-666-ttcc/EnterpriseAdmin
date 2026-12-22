import type { Page } from '@playwright/test';

export interface MockMenuNode {
  id: string;
  code: string;
  type: 'Directory' | 'Menu';
  title: string;
  path: string | null;
  componentKey?: string | null;
  icon?: string | null;
  sortOrder: number;
  children: MockMenuNode[];
}

export interface MockAccessibleRoute {
  menuId: string;
  code: string;
  path: string;
  title: string;
  componentKey?: string | null;
  parentTitles: string[];
  isVisible: boolean;
}

export interface MockUserProfile {
  id: string;
  userName: string;
  displayName: string;
  email?: string | null;
  departmentId?: string | null;
  departmentName?: string | null;
  roles: string[];
  permissions: string[];
  buttonCodes: string[];
  menus: MockMenuNode[];
  accessibleRoutes: MockAccessibleRoute[];
}

export const EMPLOYEE_PROFILE: MockUserProfile = {
  id: 'emp-a-id',
  userName: 'emp.a',
  displayName: '张员工',
  email: 'emp.a@company.local',
  departmentId: 'dept-a',
  departmentName: 'Dept A',
  roles: ['Employee'],
  permissions: ['expenses.read', 'expenses.create', 'expenses.export'],
  buttonCodes: [
    'btn.expenses.create',
    'btn.expenses.edit',
    'btn.expenses.delete',
    'btn.expenses.submit',
    'btn.expenses.withdraw',
    'btn.expenses.copy',
    'btn.expenses.export',
  ],
  menus: [
    {
      id: 'm-dashboard',
      code: 'menu.dashboard',
      type: 'Menu',
      title: '工作台',
      path: '/',
      componentKey: 'DashboardPage',
      icon: 'DashboardOutlined',
      sortOrder: 10,
      children: [],
    },
    {
      id: 'dir-expenses',
      code: 'dir.expenses',
      type: 'Directory',
      title: '费用管理',
      path: null,
      icon: 'AccountBookOutlined',
      sortOrder: 20,
      children: [
        {
          id: 'm-expenses',
          code: 'menu.expenses',
          type: 'Menu',
          title: '费用申请',
          path: '/expenses',
          componentKey: 'ExpenseListPage',
          icon: 'FileTextOutlined',
          sortOrder: 21,
          children: [],
        },
      ],
    },
    {
      id: 'm-jobs',
      code: 'menu.jobs',
      type: 'Menu',
      title: '任务中心',
      path: '/jobs',
      componentKey: 'JobsPage',
      icon: 'ScheduleOutlined',
      sortOrder: 80,
      children: [],
    },
    {
      id: 'm-notifications',
      code: 'menu.notifications',
      type: 'Menu',
      title: '站内通知',
      path: '/notifications',
      componentKey: 'NotificationsPage',
      icon: 'BellOutlined',
      sortOrder: 90,
      children: [],
    },
  ],
  accessibleRoutes: [
    { menuId: 'm-dashboard', code: 'menu.dashboard', path: '/', title: '工作台', componentKey: 'DashboardPage', parentTitles: [], isVisible: true },
    { menuId: 'm-expenses', code: 'menu.expenses', path: '/expenses', title: '费用申请', componentKey: 'ExpenseListPage', parentTitles: ['费用管理'], isVisible: true },
    { menuId: 'm-expense-detail', code: 'menu.expense_detail', path: '/expenses/:id', title: '费用申请详情', componentKey: 'ExpenseDetailPage', parentTitles: ['费用管理', '费用申请'], isVisible: false },
    { menuId: 'm-jobs', code: 'menu.jobs', path: '/jobs', title: '任务中心', componentKey: 'JobsPage', parentTitles: [], isVisible: true },
    { menuId: 'm-notifications', code: 'menu.notifications', path: '/notifications', title: '站内通知', componentKey: 'NotificationsPage', parentTitles: [], isVisible: true },
  ],
};

export const MANAGER_PROFILE: MockUserProfile = {
  ...EMPLOYEE_PROFILE,
  id: 'mgr-a-id',
  userName: 'mgr.a',
  displayName: '李主管',
  roles: ['DeptManager'],
  permissions: ['expenses.read', 'expenses.create', 'expenses.approve', 'expenses.export'],
  buttonCodes: [
    ...EMPLOYEE_PROFILE.buttonCodes,
    'btn.expenses.approve',
    'btn.expenses.reject',
  ],
  menus: [
    EMPLOYEE_PROFILE.menus[0]!,
    {
      id: 'dir-expenses',
      code: 'dir.expenses',
      type: 'Directory',
      title: '费用管理',
      path: null,
      icon: 'AccountBookOutlined',
      sortOrder: 20,
      children: [
        EMPLOYEE_PROFILE.menus[1]!.children[0]!,
        {
          id: 'm-expenses-pending',
          code: 'menu.expenses_pending',
          type: 'Menu',
          title: '待我审批',
          path: '/expenses/pending',
          componentKey: 'PendingApprovalPage',
          icon: 'AuditOutlined',
          sortOrder: 22,
          children: [],
        },
      ],
    },
    EMPLOYEE_PROFILE.menus[2]!,
    EMPLOYEE_PROFILE.menus[3]!,
  ],
  accessibleRoutes: [
    ...EMPLOYEE_PROFILE.accessibleRoutes,
    {
      menuId: 'm-expenses-pending',
      code: 'menu.expenses_pending',
      path: '/expenses/pending',
      title: '待我审批',
      componentKey: 'PendingApprovalPage',
      parentTitles: ['费用管理'],
      isVisible: true,
    },
  ],
};

export const AUDITOR_PROFILE: MockUserProfile = {
  id: 'auditor-id',
  userName: 'auditor',
  displayName: '王审计',
  email: 'auditor@company.local',
  departmentId: 'dept-audit',
  departmentName: '审计部',
  roles: ['Auditor'],
  permissions: ['logging.read'],
  buttonCodes: [],
  menus: [
    EMPLOYEE_PROFILE.menus[0]!,
    {
      id: 'm-logging-operations',
      code: 'menu.logging.operations',
      type: 'Menu',
      title: '操作日志',
      path: '/logging/operations',
      componentKey: 'OperationLogsPage',
      icon: 'FileSearchOutlined',
      sortOrder: 50,
      children: [],
    },
  ],
  accessibleRoutes: [
    EMPLOYEE_PROFILE.accessibleRoutes[0]!,
    {
      menuId: 'm-logging-operations',
      code: 'menu.logging.operations',
      path: '/logging/operations',
      title: '操作日志',
      componentKey: 'OperationLogsPage',
      parentTitles: [],
      isVisible: true,
    },
  ],
};

/**
 * Installs standard base mocks for settings, CSRF, unread notifications, and dashboard summary.
 */
export async function mockBaseAppApis(page: Page): Promise<void> {
  await page.route('**/api/v1/auth/csrf', (route) =>
    route.fulfill({ json: { token: 'mock-csrf-token', headerName: 'X-CSRF-TOKEN' } }),
  );
  await page.route('**/api/v1/settings', (route) =>
    route.fulfill({
      json: [
        {
          key: 'SiteName',
          value: '企业后台管理',
          valueType: 'string',
          description: '站点名称',
          updatedAtUtc: '2026-12-15T00:00:00Z',
          rowVersion: 'v1',
        },
      ],
    }),
  );
  await page.route('**/api/v1/settings/public', (route) =>
    route.fulfill({
      json: {
        siteName: '企业后台管理',
        primaryColor: '#1890ff',
        logoUrl: null,
        hasCustomLogo: false,
        defaultLocale: 'zh-CN',
        defaultTimezone: 'Asia/Shanghai',
        defaultDateFormat: 'YYYY-MM-DD',
      },
    }),
  );
  await page.route('**/api/v1/notifications/unread-count', (route) =>
    route.fulfill({ json: { count: 0 } }),
  );
  await page.route('**/api/v1/jobs?*', (route) =>
    route.fulfill({ json: { items: [], page: 1, pageSize: 5, total: 0 } }),
  );
  await page.route('**/api/v1/me/announcements/recent*', (route) =>
    route.fulfill({ json: [] }),
  );
  await page.route('**/api/v1/notifications?*', (route) =>
    route.fulfill({ json: { items: [], page: 1, pageSize: 5, total: 0 } }),
  );
  await page.route('**/api/v1/me/preferences', (route) =>
    route.fulfill({
      json: {
        siteDefaults: {
          siteName: '企业后台管理',
          defaultLocale: 'zh-CN',
          defaultTimezone: 'Asia/Shanghai',
          defaultDateFormat: 'YYYY-MM-DD',
        },
        appearance: {
          group: 'appearance',
          schemaVersion: 1,
          rowVersion: null,
          overrides: {},
          effective: {
            navTheme: 'light',
            colorPrimary: '#1890ff',
            layout: 'mix',
            contentWidth: 'Fluid',
            fixedHeader: false,
            fixSiderbar: true,
            siderMenuType: 'sub',
            splitMenus: false,
            footerRender: false,
            menuHeaderRender: true,
          },
          updatedAtUtc: null,
        },
        locale: {
          group: 'locale',
          schemaVersion: 1,
          rowVersion: null,
          overrides: {},
          effective: {
            locale: 'zh-CN',
            timezone: 'Asia/Shanghai',
            dateFormat: 'YYYY-MM-DD',
          },
          updatedAtUtc: null,
        },
        home: {
          group: 'home',
          schemaVersion: 1,
          rowVersion: null,
          overrides: {},
          effective: { defaultHomePath: '/' },
          updatedAtUtc: null,
        },
        notifications: {
          group: 'notifications',
          schemaVersion: 1,
          rowVersion: null,
          overrides: {},
          effective: { inAppEnabled: true },
          updatedAtUtc: null,
        },
      },
    }),
  );
  await page.route('**/api/v1/me/preferences/*', (route) =>
    route.fulfill({
      json: {
        group: route.request().url().split('/').pop() ?? 'appearance',
        schemaVersion: 1,
        rowVersion: 'mock-pref-v1',
        overrides: {},
        effective: {},
        updatedAtUtc: '2026-12-15T00:00:00Z',
      },
    }),
  );
}
