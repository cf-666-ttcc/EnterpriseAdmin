import { expect, test } from '@playwright/test';

test.beforeEach(async ({ page }) => {
  await page.route('**/api/v1/auth/me', (route) => route.fulfill({ json: {
    id: 'user', userName: 'user', displayName: '用户', roles: [], menus: [],
    permissions: ['dictionaries.manage', 'expenses.read', 'expenses.create'],
    buttonCodes: ['btn.expenses.create'],
    accessibleRoutes: ['/system/dictionaries', '/expenses'].map((path) => ({
      path, title: path, parentTitles: [], code: path,
    })),
  } }));
  await page.route('**/api/v1/auth/csrf', (route) => route.fulfill({ json: { token: 'test', headerName: 'X-CSRF-TOKEN' } }));
  await page.route('**/api/v1/settings', (route) => route.fulfill({ json: [] }));
  await page.route('**/api/v1/notifications/unread-count', (route) => route.fulfill({ json: { count: 1 } }));
  await page.route('**/api/v1/expenses?*', (route) => route.fulfill({ json: { items: [], total: 0 } }));
});

test('键盘切换字典类型，标记通知已读并从标题跳转', async ({ page }) => {
  await page.route('**/api/v1/dictionaries', (route) => route.fulfill({ json: [
    { id: '1', name: '费用类型', code: 'type', items: [] },
    { id: '2', name: '币种', code: 'currency', items: [
      { id: 'cny', value: 'CNY', label: '人民币', isActive: true, sortOrder: 1 },
    ] },
  ] }));
  let isRead = false;
  await page.route('**/api/v1/notifications?*', (route) => route.fulfill({ json: { total: 1, items: [
    { id: '1', title: '查看费用草稿', linkUrl: '/expenses', createdAtUtc: '2026-12-15T00:00:00Z', isRead },
  ] } }));
  await page.route('**/api/v1/notifications/1/read', (route) => {
    isRead = true;
    return route.fulfill({ status: 204 });
  });
  await page.goto('/system/dictionaries');
  const currency = page.getByRole('button', { name: '币种' });
  await currency.press('Enter');
  await expect(currency).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByRole('cell', { name: '人民币' })).toBeVisible();
  await page.getByRole('button', { name: '站内通知' }).click();
  const markRead = page.getByRole('button', { name: '标为已读' });
  await markRead.click();
  await expect(markRead).toBeHidden();
  await expect(page).toHaveURL('/system/dictionaries');
  await page.getByRole('button', { name: '查看费用草稿' }).click();
  await expect(page).toHaveURL('/expenses');
});

test('费用导入校验行格式并在失败重试时保持批次和金额精度', async ({ page }) => {
  const requests: unknown[] = [];
  await page.route('**/api/v1/expenses/imports', (route) => {
    requests.push(route.request().postDataJSON());
    return requests.length === 1
      ? route.fulfill({ status: 400, json: { title: '请重新提交' } })
      : route.fulfill({ json: { jobId: 'job-12345678' } });
  });
  await page.goto('/expenses');
  await page.getByRole('button', { name: '导入草稿' }).click();
  const dialog = page.getByRole('dialog');
  const csv = dialog.getByLabel('导入内容');
  const submit = dialog.getByRole('button', { name: '确认入队导入' });
  await expect(csv).toHaveValue(/CNY,120.00/);
  await csv.fill('CNY,abc,差旅费');
  await submit.click();
  await expect(page.getByText(/第 1 行格式无效/)).toBeVisible();
  expect(requests).toHaveLength(0);
  await csv.fill('cny,12.30,差旅,交通');
  await submit.click();
  await expect.poll(() => requests.length).toBe(1);
  await submit.click();
  await expect(dialog).toBeHidden();
  expect(requests[0]).toEqual({
    batchKey: expect.stringMatching(/^web-/),
    rows: [{ rowNumber: 1, currency: 'CNY', amount: '12.30', reason: '差旅,交通' }],
  });
  expect(requests[1]).toEqual(requests[0]);
});

test('修改密码校验一致性，显示字段错误并在成功后退出', async ({ page }) => {
  await page.route('**/api/v1/auth/logout', (route) => route.fulfill({ status: 204 }));
  let attempts = 0;
  await page.route('**/api/v1/auth/change-password', (route) => {
    attempts++;
    return attempts === 1
      ? route.fulfill({ status: 400, json: { title: '校验失败', errors: { Password: ['新密码不能重复'] } } })
      : route.fulfill({ status: 204 });
  });
  await page.goto('/expenses');
  await page.getByRole('button', { name: '账户菜单' }).click();
  await page.getByRole('menuitem', { name: '修改密码' }).click();
  const dialog = page.getByRole('dialog');
  const submit = dialog.getByRole('button', { name: '确认修改' });
  await dialog.getByLabel('当前密码').fill('Current123');
  await dialog.getByLabel('新密码', { exact: true }).fill('NewPass123');
  await dialog.getByLabel('确认新密码').fill('Mismatch123');
  await submit.click();
  await expect(dialog.getByText('两次输入的新密码不一致')).toBeVisible();
  expect(attempts).toBe(0);
  await dialog.getByLabel('确认新密码').fill('NewPass123');
  await submit.click();
  await expect(dialog.getByText('新密码不能重复')).toBeVisible();
  await dialog.getByLabel('新密码', { exact: true }).fill('Another123');
  await dialog.getByLabel('确认新密码').fill('Another123');
  await submit.click();
  await expect(page).toHaveURL('/login');
});

test('布局与主题设置支持切换、刷新恢复、账号隔离、恢复默认及键盘关闭', async ({ page }) => {
  let activeUser = {
    id: 'user-1',
    userName: 'user1',
    displayName: '用户一',
  };

  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        ...activeUser,
        roles: ['Employee'],
        menus: [
          {
            code: 'menu.dashboard',
            type: 'Menu',
            title: '工作台',
            path: '/',
            icon: 'DashboardOutlined',
            children: [],
          },
          {
            code: 'dir.expenses',
            type: 'Directory',
            title: '费用管理',
            path: null,
            icon: 'AccountBookOutlined',
            children: [
              {
                code: 'menu.expenses',
                type: 'Menu',
                title: '费用申请',
                path: '/expenses',
                icon: 'FileTextOutlined',
                children: [],
              },
            ],
          },
        ],
        permissions: ['expenses.read', 'expenses.create'],
        buttonCodes: ['btn.expenses.create'],
        accessibleRoutes: [
          { path: '/', title: '工作台', parentTitles: [], code: 'menu.dashboard' },
          { path: '/expenses', title: '费用申请', parentTitles: ['费用管理'], code: 'menu.expenses' },
        ],
      },
    }),
  );
  await page.route('**/api/v1/dashboard/summary', (route) =>
    route.fulfill({
      json: {
        pendingApprovalCount: 0,
        myDraftCount: 0,
        myPendingCount: 0,
        myApprovedCount: 0,
        visibleTotalCount: 0,
        visibleTotalAmountCny: '0.00',
      },
    }),
  );
  await page.route('**/api/v1/auth/logout', (route) => route.fulfill({ status: 204 }));

  await page.goto('/expenses');
  await expect(page.locator('html')).toHaveAttribute('data-nav-theme', 'light');
  await expect(page.locator('html')).toHaveAttribute('data-pro-layout', 'mix');

  // Open official SettingDrawer via right-side gear handle
  const handle = page.locator('.ant-pro-setting-drawer-handle');
  await expect(handle).toBeVisible();
  await handle.click();

  const drawer = page.getByRole('dialog', { name: '布局与主题设置' });
  await expect(drawer).toBeVisible();
  await expect(drawer.getByRole('heading', { name: '整体风格设置' })).toBeVisible();
  await expect(drawer.getByRole('heading', { name: '导航模式' })).toBeVisible();

  // Unsafe/ineffective switches must not be exposed
  await expect(drawer.locator('.regional-header')).toBeHidden();
  await expect(drawer.locator('.regional-menu')).toBeHidden();
  await expect(drawer.locator('.fixed-header')).toBeHidden();

  // Switch to dark theme + green primary + top layout
  await drawer.locator('.ant-pro-setting-drawer-block-checkbox-item-realDark').click();
  await drawer.locator('.ant-pro-setting-drawer-theme-color-block').nth(6).click();
  await drawer.locator('.ant-pro-setting-drawer-block-checkbox-item-top').click();

  await expect(page.locator('html')).toHaveAttribute('data-nav-theme', 'realDark');
  await expect(page.locator('html')).toHaveAttribute('data-pro-layout', 'top');
  await expect(page.locator('.ant-pro-layout-top')).toBeVisible();
  await expect(drawer.locator('.fixed-header')).toBeVisible();
  await expect(drawer.locator('.fix-siderbar')).toBeHidden();
  await expect(drawer.locator('.split-menus')).toBeHidden();

  // Close drawer with Escape keyboard shortcut and verify dynamic menu navigation still works
  await page.keyboard.press('Escape');
  await expect(drawer).toBeHidden();
  await page.getByRole('menuitem', { name: /工作台/ }).click();
  await expect(page).toHaveURL('/');

  // Reload page -> preferences persist for user-1 (and URL stays clean)
  await page.reload();
  expect(page.url()).not.toContain('navTheme=');
  await expect(page.locator('html')).toHaveAttribute('data-nav-theme', 'realDark');
  await expect(page.locator('html')).toHaveAttribute('data-pro-layout', 'top');

  // Switching to user-2 does not inherit user-1 preferences
  activeUser = { id: 'user-2', userName: 'user2', displayName: '用户二' };
  await page.reload();
  await expect(page.locator('html')).toHaveAttribute('data-nav-theme', 'light');
  await expect(page.locator('html')).toHaveAttribute('data-pro-layout', 'mix');

  // Switch back to user-1, verify mobile handle doesn't overlap primary action button, then reset defaults
  activeUser = { id: 'user-1', userName: 'user1', displayName: '用户一' };
  await page.setViewportSize({ width: 375, height: 812 });
  await page.goto('/expenses');
  await expect(page.locator('html')).toHaveAttribute('data-nav-theme', 'realDark');

  const createBtnBox = await page.getByRole('button', { name: '新建申请' }).boundingBox();
  const handleBox = await handle.boundingBox();
  expect(createBtnBox).not.toBeNull();
  expect(handleBox).not.toBeNull();
  const overlaps =
    handleBox!.x < createBtnBox!.x + createBtnBox!.width &&
    handleBox!.x + handleBox!.width > createBtnBox!.x &&
    handleBox!.y < createBtnBox!.y + createBtnBox!.height &&
    handleBox!.y + handleBox!.height > createBtnBox!.y;
  expect(overlaps).toBe(false);

  await handle.click();
  await expect(drawer).toBeVisible();
  await drawer.getByRole('button', { name: /恢复默认/ }).click();
  await expect(page.locator('html')).toHaveAttribute('data-nav-theme', 'light');
  await expect(page.locator('html')).toHaveAttribute('data-pro-layout', 'mix');

  // Logout -> /login hides setting handle
  await page.keyboard.press('Escape');
  await page.getByRole('button', { name: '账户菜单' }).click();
  await page.getByRole('menuitem', { name: '退出登录' }).click();
  await expect(page).toHaveURL('/login');
  await expect(handle).toHaveCount(0);
});
