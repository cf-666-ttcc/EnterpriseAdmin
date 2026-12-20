import { expect, test } from '@playwright/test';
import {
  AUDITOR_PROFILE,
  EMPLOYEE_PROFILE,
  MANAGER_PROFILE,
  mockBaseAppApis,
  type MockUserProfile,
} from '../fixtures/mockAuth';

test.describe('Ant Design Pro 架构核心不变量 (Mock Fixture)', () => {
  test.beforeEach(async ({ page }) => {
    await mockBaseAppApis(page);
  });

  test('会话初始化失败可重试恢复，未登录跳转且退出后清空缓存不串号', async ({ page }) => {
    let meMode: 'error' | 'employee' | 'unauth' | 'manager' = 'error';
    let dashboardCalls = 0;

    await page.route('**/api/v1/auth/me', (route) => {
      if (meMode === 'error') {
        return route.fulfill({
          status: 503,
          contentType: 'application/problem+json',
          json: {
            title: '认证服务暂不可用',
            code: 'AUTH_UPSTREAM_DOWN',
            traceId: 'trace-init-503',
          },
        });
      }
      if (meMode === 'unauth') {
        return route.fulfill({
          status: 401,
          contentType: 'application/problem+json',
          json: { title: '未登录' },
        });
      }
      return route.fulfill({
        json: meMode === 'employee' ? EMPLOYEE_PROFILE : MANAGER_PROFILE,
      });
    });

    await page.route('**/api/v1/auth/login', async (route) => {
      const body = route.request().postDataJSON() as { userName: string };
      meMode = body.userName === 'mgr.a' ? 'manager' : 'employee';
      await route.fulfill({
        json: meMode === 'manager' ? MANAGER_PROFILE : EMPLOYEE_PROFILE,
      });
    });

    await page.route('**/api/v1/auth/logout', (route) => {
      meMode = 'unauth';
      return route.fulfill({ status: 204 });
    });

    await page.route('**/api/v1/dashboard/summary', (route) => {
      dashboardCalls += 1;
      return route.fulfill({
        json:
          meMode === 'manager'
            ? {
                pendingApprovalCount: 7,
                myDraftCount: 0,
                myPendingCount: 0,
                myApprovedCount: 1,
                visibleTotalCount: 9,
                visibleTotalAmountCny: '9999.00',
              }
            : {
                pendingApprovalCount: 0,
                myDraftCount: 2,
                myPendingCount: 1,
                myApprovedCount: 3,
                visibleTotalCount: 6,
                visibleTotalAmountCny: '1234.56',
              },
      });
    });

    // 1. 503 startup failure shows retryable error screen (NOT unauthenticated redirect!)
    await page.goto('/');
    await expect(page.getByText('应用初始化失败')).toBeVisible();
    await expect(page.getByText(/AUTH_UPSTREAM_DOWN/)).toBeVisible();
    await expect(page.getByText(/trace-init-503/)).toBeVisible();
    await expect(page).toHaveURL('/');

    // 2. Retry succeeds as Employee
    meMode = 'employee';
    await page.getByRole('button', { name: '重试加载' }).click();
    await expect(page.getByRole('heading', { name: /欢迎回来，张员工/ })).toBeVisible();
    await expect(page.getByText('¥1,234.56')).toBeVisible();

    // 3. Logout clears session & cache -> login page has no setting gear handle
    await page.getByRole('button', { name: '账户菜单' }).click();
    await page.getByRole('menuitem', { name: '退出登录' }).click();
    await expect(page).toHaveURL('/login');
    await expect(page.locator('.ant-pro-setting-drawer-handle')).toHaveCount(0);

    // 4. Login as Manager -> fresh dashboard summary fetched (no stale Employee cache) and pending queue shortcut visible
    const callsBeforeSwitch = dashboardCalls;
    await page.getByPlaceholder('请输入用户名').fill('mgr.a');
    await page.getByPlaceholder('请输入密码').fill('ChangeMe!Dev123');
    await page.getByRole('button', { name: /登\s*录/ }).click();
    await expect(page.getByRole('heading', { name: /欢迎回来，李主管/ })).toBeVisible();
    await expect.poll(() => dashboardCalls).toBeGreaterThan(callsBeforeSwitch);
    await expect(page.getByText('¥9,999.00')).toBeVisible();
    await expect(page.getByRole('link', { name: /直达待审批队列/ })).toBeVisible();
  });

  test('真实动态菜单点击导航、详情深链接高亮与 403/404/动态占位区分', async ({ page }) => {
    const profileWithDynamicMenu: MockUserProfile = {
      ...MANAGER_PROFILE,
      menus: [
        ...MANAGER_PROFILE.menus,
        {
          id: 'm-custom',
          code: 'menu.custom_report',
          type: 'Menu',
          title: '自定义报表',
          path: '/custom/report',
          componentKey: null,
          icon: 'FileTextOutlined',
          sortOrder: 95,
          children: [],
        },
        {
          id: 'm-missing-view',
          code: 'menu.missing_view',
          type: 'Menu',
          title: '缺失视图项',
          path: '/custom/missing-view',
          componentKey: 'UnregisteredDemoPage',
          icon: 'FileTextOutlined',
          sortOrder: 96,
          children: [],
        },
      ],
      accessibleRoutes: [
        ...MANAGER_PROFILE.accessibleRoutes,
        {
          menuId: 'm-custom',
          code: 'menu.custom_report',
          path: '/custom/report',
          title: '自定义报表',
          componentKey: null,
          parentTitles: [],
          isVisible: true,
        },
        {
          menuId: 'm-missing-view',
          code: 'menu.missing_view',
          path: '/custom/missing-view',
          title: '缺失视图项',
          componentKey: 'UnregisteredDemoPage',
          parentTitles: [],
          isVisible: true,
        },
      ],
    };

    await page.route('**/api/v1/auth/me', (route) => route.fulfill({ json: profileWithDynamicMenu }));
    await page.route('**/api/v1/dashboard/summary', (route) =>
      route.fulfill({
        json: {
          pendingApprovalCount: 2,
          myDraftCount: 1,
          myPendingCount: 0,
          myApprovedCount: 0,
          visibleTotalCount: 3,
          visibleTotalAmountCny: '500.00',
        },
      }),
    );
    await page.route('**/api/v1/expenses?*', (route) =>
      route.fulfill({
        json: {
          items: [
            {
              id: 'exp-1001',
              applicantId: 'emp-a-id',
              applicantName: '张员工',
              departmentIdSnapshot: 'dept-a',
              departmentNameSnapshot: 'Dept A',
              amount: '320.00',
              currency: 'CNY',
              reason: '出差高铁票',
              status: 'PendingApproval',
              rowVersion: 'rv-1',
              createdAtUtc: '2026-12-15T01:00:00Z',
              updatedAtUtc: '2026-12-15T01:00:00Z',
              submittedAtUtc: '2026-12-15T01:05:00Z',
            },
          ],
          page: 1,
          pageSize: 20,
          total: 1,
        },
      }),
    );
    await page.route('**/api/v1/expenses/exp-1001', (route) =>
      route.fulfill({
        json: {
          id: 'exp-1001',
          applicantId: 'emp-a-id',
          applicantName: '张员工',
          departmentIdSnapshot: 'dept-a',
          departmentNameSnapshot: 'Dept A',
          amount: '320.00',
          currency: 'CNY',
          reason: '出差高铁票',
          status: 'PendingApproval',
          rowVersion: 'rv-1',
          createdAtUtc: '2026-12-15T01:00:00Z',
          updatedAtUtc: '2026-12-15T01:00:00Z',
          submittedAtUtc: '2026-12-15T01:05:00Z',
        },
      }),
    );
    await page.route('**/api/v1/expenses/exp-1001/timeline', (route) =>
      route.fulfill({ json: [] }),
    );

    // 1. Navigate via real dynamic sidebar menu clicks (NOT page.goto)
    await page.goto('/');
    await expect(page.getByRole('heading', { name: /欢迎回来，李主管/ })).toBeVisible();
    const sider = page.locator('.ant-pro-sider');
    await sider.getByText('费用管理', { exact: true }).click();
    await sider.getByRole('link', { name: '待我审批' }).click();
    await expect(page).toHaveURL('/expenses/pending');
    await expect(page.getByRole('heading', { name: '待我审批' })).toBeVisible();

    await sider.getByRole('link', { name: '费用申请' }).click();
    await expect(page).toHaveURL('/expenses');
    await expect(page.getByRole('heading', { name: '费用申请管理' })).toBeVisible();

    // 2. Deep link to expense detail shows header status, available actions, and breadcrumbs
    await page.goto('/expenses/exp-1001');
    await expect(page.getByRole('heading', { name: '费用申请详情' })).toBeVisible();
    await expect(page.getByText(/当前可执行：审批通过 \/ 驳回/)).toBeVisible();
    await expect(page).toHaveTitle(/费用申请详情 - 企业后台管理/);

    // 3. Unauthorized registered route -> 403
    await page.goto('/audit');
    await expect(page.getByText('抱歉，您没有权限访问此页面。')).toBeVisible();

    // 4. Unknown route -> 404
    await page.goto('/non-existent-route');
    await expect(page.getByText('抱歉，您访问的页面不存在。')).toBeVisible();

    // 5. Authorized dynamic menu placeholder & missing view component render safely without white screen
    await sider.getByRole('link', { name: '自定义报表' }).click();
    await expect(page).toHaveURL('/custom/report');
    await expect(page.getByText('menu.custom_report')).toBeVisible();

    await sider.getByRole('link', { name: '缺失视图项' }).click();
    await expect(page).toHaveURL('/custom/missing-view');
    await expect(page.getByText('菜单绑定的前端视图未注册')).toBeVisible();
    await expect(page.getByText('UnregisteredDemoPage', { exact: true })).toBeVisible();
  });

  test('费用查询以 URL 已应用条件为准：草稿不触发请求不影响导出，提交和重置回第 1 页', async ({ page }) => {
    const listQueries: string[] = [];
    const exportPayloads: unknown[] = [];

    await page.route('**/api/v1/auth/me', (route) => route.fulfill({ json: EMPLOYEE_PROFILE }));
    await page.route('**/api/v1/expenses?*', (route) => {
      listQueries.push(route.request().url());
      return route.fulfill({
        json: { items: [], page: 1, pageSize: 20, total: 35 },
      });
    });
    await page.route('**/api/v1/expenses/exports', (route) => {
      exportPayloads.push(route.request().postDataJSON());
      return route.fulfill({ json: { jobId: 'export-job-12345678' } });
    });
    await page.route('**/api/v1/jobs?*', (route) =>
      route.fulfill({ json: { items: [], page: 1, pageSize: 20, total: 0 } }),
    );

    // Deep link restores URL applied filters & page=2
    await page.goto('/expenses?mineOnly=true&status=Draft&keyword=%E5%B7%AE%E6%97%85&page=2');
    await expect.poll(() => listQueries.length).toBeGreaterThanOrEqual(1);
    const initialUrl = listQueries.at(-1)!;
    const initialParams = new URL(initialUrl).searchParams;
    expect(initialParams.get('MineOnly')).toBe('true');
    expect(initialParams.get('Status')).toBe('Draft');
    expect(initialParams.get('Page')).toBe('2');

    const keywordInput = page.getByPlaceholder('搜索事由关键字');
    await expect(keywordInput).toHaveValue('差旅');
    const countAfterLoad = listQueries.length;

    // Editing draft keyword MUST NOT trigger list request or affect CSV export!
    await keywordInput.fill('未提交草稿关键字');
    await page.waitForTimeout(250);
    expect(listQueries).toHaveLength(countAfterLoad);

    // Export CSV uses URL applied conditions ("差旅"), NOT draft ("未提交草稿关键字")
    await page.getByRole('button', { name: '导出 CSV' }).click();
    await expect.poll(() => exportPayloads.length).toBe(1);
    expect(exportPayloads[0]).toEqual({
      status: 'Draft',
      mineOnly: true,
      keyword: '差旅',
    });

    // Return to page=2 deep link, submit new filter -> URL updates & resets to page=1
    await page.goto('/expenses?mineOnly=true&status=Draft&keyword=%E5%B7%AE%E6%97%85&page=2');
    await expect(page.getByPlaceholder('搜索事由关键字')).toHaveValue('差旅');
    await page.getByPlaceholder('搜索事由关键字').fill('交通');
    const countBeforeSubmit = listQueries.length;
    await page.getByRole('button', { name: /查\s*询/ }).click();
    await expect(page).toHaveURL(/keyword=%E4%BA%A4%E9%80%9A/);
    await expect(page).toHaveURL(/page=1/);
    await expect.poll(() => listQueries.length).toBe(countBeforeSubmit + 1);
    expect(new URL(listQueries.at(-1)!).searchParams.get('Page')).toBe('1');

    // Reload restores applied URL conditions
    await page.reload();
    await expect(page.getByPlaceholder('搜索事由关键字')).toHaveValue('交通');

    // Reset clears filters and goes to page 1
    await page.getByRole('button', { name: /重\s*置/ }).click();
    await expect(page).toHaveURL(/\/expenses\?page=1$/);
    await expect(page.getByPlaceholder('搜索事由关键字')).toHaveValue('');
  });

  test('审计日志保留动作包含匹配、TraceId 精确匹配、UTC 精度与服务端范围校验提示', async ({ page }) => {
    const auditUrls: string[] = [];

    await page.route('**/api/v1/auth/me', (route) => route.fulfill({ json: AUDITOR_PROFILE }));
    await page.route('**/api/v1/audit-events?*', (route) => {
      const url = route.request().url();
      auditUrls.push(url);
      if (url.includes('traceId=range-over-90d')) {
        return route.fulfill({
          status: 400,
          contentType: 'application/problem+json',
          json: {
            title: '查询时间范围超出限制',
            detail: '审计日志单次查询时间跨度不能超过 90 天',
            code: 'AUDIT_RANGE_EXCEEDED',
            traceId: 'trace-audit-400',
          },
        });
      }
      return route.fulfill({
        json: {
          items: [
            {
              id: 'evt-1',
              actorId: 'mgr-a-id',
              actorName: '李主管',
              action: 'expenses.approve',
              resourceType: 'ExpenseRequest',
              resourceId: '12345678-abcd',
              outcome: 'Success',
              traceId: 'trace-exact-999',
              createdAtUtc: '2026-12-15T08:30:45.123Z',
              metadataJson: '{"amount":"320.00"}',
            },
          ],
          page: 1,
          pageSize: 20,
          total: 1,
        },
      });
    });

    await page.goto('/audit');
    await expect.poll(() => auditUrls.length).toBeGreaterThanOrEqual(1);
    const countAfterAuditLoad = auditUrls.length;

    await page.getByPlaceholder('按动作过滤（如 users.update）').fill('approve');
    await page.getByPlaceholder('按 TraceId 精准检索').fill('trace-exact-999');
    await page.getByRole('button', { name: /查\s*询/ }).click();

    await expect.poll(() => auditUrls.length).toBeGreaterThan(countAfterAuditLoad);
    expect(auditUrls.at(-1)).toContain('action=approve');
    expect(auditUrls.at(-1)).toContain('traceId=trace-exact-999');

    // Open event detail drawer -> preserves raw UTC precision
    await page.getByRole('button', { name: '详情' }).click();
    await expect(page.getByText('2026-12-15T08:30:45.123Z')).toBeVisible();
    await page.locator('.ant-drawer-close').click();

    // Server range validation error surfaces cleanly inside Alert with code & traceId without duplicate global toast
    await page.getByPlaceholder('按 TraceId 精准检索').fill('range-over-90d');
    await page.getByRole('button', { name: /查\s*询/ }).click();
    const alert = page.locator('.ant-alert-error');
    await expect(alert.getByText(/AUDIT_RANGE_EXCEEDED/)).toBeVisible();
    await expect(alert.getByText(/trace-audit-400/)).toBeVisible();
    await expect(page.locator('.ant-message-error')).toHaveCount(0);
  });

  test('表单字段错误留在表单内且同一次 API 失败不重复弹出全局提示', async ({ page }) => {
    await page.route('**/api/v1/auth/me', (route) => route.fulfill({ json: EMPLOYEE_PROFILE }));
    await page.route('**/api/v1/expenses?*', (route) =>
      route.fulfill({ json: { items: [], page: 1, pageSize: 20, total: 0 } }),
    );
    await page.route('**/api/v1/expenses', (route) => {
      if (route.request().method() === 'POST') {
        return route.fulfill({
          status: 400,
          contentType: 'application/problem+json',
          json: {
            title: '参数校验失败',
            code: 'VALIDATION_ERROR',
            traceId: 'trace-form-400',
            errors: {
              Amount: ['金额超出当前预算上限'],
            },
          },
        });
      }
      return route.continue();
    });

    await page.goto('/expenses');
    await page.getByRole('button', { name: '新建申请' }).click();
    const dialog = page.getByRole('dialog');
    await dialog.getByPlaceholder('例如：1280.50').fill('9999.00');
    await dialog.getByPlaceholder('请详细说明费用用途、发生时间与关联项目').fill('团队建设费用');
    await dialog.getByRole('button', { name: '保存草稿' }).click();

    // Field error stays inside form item; ZERO duplicate global message.error toasts!
    await expect(dialog.getByText('金额超出当前预算上限')).toBeVisible();
    await expect(page.locator('.ant-message-error')).toHaveCount(0);
  });
});
