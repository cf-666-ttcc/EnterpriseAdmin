import { expect, test } from '@playwright/test';

const buttons = [
  { code: 'btn.assets.create', name: /新建资产/ },
  { code: 'btn.assets.edit', name: /编\s*辑/ },
  { code: 'btn.assets.deactivate', name: /停\s*用/ },
  { code: 'btn.assets.delete', name: /删\s*除/ },
];

test.beforeEach(async ({ page }) => {
  await page.route('**/api/v1/settings', (route) => route.fulfill({ json: [] }));
});

test('资产操作同时要求管理权限和对应按钮授权', async ({ page }) => {
  let granted: string[] = [];
  let manage = true;
  await page.route('**/api/v1/auth/me', (route) => route.fulfill({ json: {
    id: 'viewer', userName: 'viewer', displayName: '资产用户', roles: [], menus: [],
    permissions: manage ? ['assets.read', 'assets.manage'] : ['assets.read'],
    buttonCodes: granted,
    accessibleRoutes: [{ path: '/assets', title: '资产台账', parentTitles: [], code: 'menu.assets' }],
  } }));
  await page.route('**/api/v1/notifications/unread-count', (route) => route.fulfill({ json: { count: 0 } }));
  await page.route('**/api/v1/assets?*', (route) => route.fulfill({ json: {
    items: [{ id: '1', assetCode: 'A01', name: '测试设备', category: '设备', isActive: true, rowVersion: 'v1' }],
    page: 1, pageSize: 20, total: 1,
  } }));

  await page.route('**/api/v1/auth/csrf', (route) => route.fulfill({ json: { token: 'test', headerName: 'X-CSRF-TOKEN' } }));
  await page.route('**/api/v1/assets', (route) => route.fulfill({ status: 201, json: {} }));
  await page.route('**/api/v1/assets/1*', async (route) => {
    if (route.request().method() === 'DELETE') {
      await route.fulfill({ status: 204, body: '' });
      return;
    }
    await route.fulfill({ json: {
      id: '1', assetCode: 'A01', name: '测试设备', category: '设备', notes: '保留备注', rowVersion: 'v1',
    } });
  });

  for (const allowed of [...buttons.map((button) => button.code), null]) {
    manage = allowed !== null;
    granted = allowed ? [allowed] : buttons.map((button) => button.code);
    await page.goto('/assets');
    await expect(page.getByText('测试设备')).toBeVisible();
    for (const { code, name } of buttons) {
      await expect(page.getByRole('button', { name })).toHaveCount(code === allowed ? 1 : 0);
    }
    if (allowed === 'btn.assets.create') {
      await page.getByRole('button', { name: '新建资产' }).click();
      const dialog = page.getByRole('dialog');
      await dialog.getByLabel('资产编码').fill('A02');
      await dialog.getByLabel('资产名称').fill('新设备');
      await dialog.getByLabel('资产类别').fill('设备');
      const request = page.waitForRequest('**/api/v1/assets');
      await dialog.getByRole('button', { name: /确\s*定/ }).click();
      expect((await request).postDataJSON()).toEqual({
        assetCode: 'A02', name: '新设备', category: '设备', departmentId: null, notes: null,
      });
    }
    if (allowed === 'btn.assets.edit') {
      await page.getByRole('button', { name: /编\s*辑/ }).click();
      const dialog = page.getByRole('dialog');
      await expect(dialog.getByLabel('备注')).toHaveValue('保留备注');
      await dialog.getByLabel('资产名称').fill('设备改名');
      const request = page.waitForRequest('**/api/v1/assets/1');
      await dialog.getByRole('button', { name: /确\s*定/ }).click();
      expect((await request).postDataJSON()).toEqual({
        name: '设备改名', category: '设备', notes: '保留备注', rowVersion: 'v1',
      });
    }
    if (allowed === 'btn.assets.delete') {
      await page.getByRole('button', { name: /删\s*除/ }).click();
      const deleteRequest = page.waitForRequest((request) =>
        request.url().includes('/api/v1/assets/1') && request.method() === 'DELETE',
      );
      await page.locator('.ant-popconfirm').getByRole('button', { name: '确认删除' }).click();
      expect((await deleteRequest).url()).toContain('rowVersion=v1');
    }
  }
});

test('资产更新后关闭详情再打开时显示最新数据', async ({ page }) => {
  let assetName = '旧资产';
  await page.route('**/api/v1/auth/me', (route) => route.fulfill({ json: {
    id: 'admin', userName: 'admin', displayName: '管理员', roles: [], menus: [],
    permissions: ['assets.read', 'assets.manage'],
    buttonCodes: buttons.map((button) => button.code),
    accessibleRoutes: [{ path: '/assets', title: '资产台账', parentTitles: [], code: 'menu.assets' }],
  } }));
  await page.route('**/api/v1/notifications/unread-count', (route) => route.fulfill({ json: { count: 0 } }));
  await page.route('**/api/v1/auth/csrf', (route) => route.fulfill({ json: { token: 'test', headerName: 'X-CSRF-TOKEN' } }));
  await page.route('**/api/v1/assets?*', (route) => route.fulfill({ json: {
    items: [{
      id: '1', assetCode: 'A01', name: assetName, category: '设备', departmentId: 'd1',
      departmentName: '行政部', ownerUserId: 'u1', isActive: true, rowVersion: 'v1',
      updatedAtUtc: '2026-12-14T00:00:00Z',
    }],
    page: 1, pageSize: 20, total: 1,
  } }));
  await page.route('**/api/v1/assets/1', async (route) => {
    if (route.request().method() === 'GET') {
      await route.fulfill({ json: {
        id: '1', assetCode: 'A01', name: assetName, category: '设备', departmentId: 'd1',
        departmentName: '行政部', ownerUserId: 'u1', isActive: true, notes: '保留备注',
        rowVersion: 'v1', createdAtUtc: '2026-12-01T00:00:00Z', updatedAtUtc: '2026-12-14T00:00:00Z',
      } });
      return;
    }

    const body = route.request().postDataJSON() as { name: string };
    assetName = body.name;
    await route.fulfill({ json: {
      id: '1', assetCode: 'A01', name: assetName, category: '设备', departmentId: 'd1',
      departmentName: '行政部', ownerUserId: 'u1', isActive: true, notes: '保留备注',
      rowVersion: 'v1', createdAtUtc: '2026-12-01T00:00:00Z', updatedAtUtc: '2026-12-14T00:00:00Z',
    } });
  });

  await page.goto('/assets');
  await page.getByRole('row').filter({ hasText: '旧资产' }).getByText('旧资产', { exact: true }).click();
  await expect(page.getByText('保留备注')).toBeVisible();
  await page.locator('.ant-drawer-close').click();

  await page.getByRole('button', { name: /编\s*辑/ }).click();
  const dialog = page.getByRole('dialog');
  await expect(dialog.getByLabel('资产名称')).toHaveValue('旧资产');
  await dialog.getByLabel('资产名称').fill('更新资产');
  const updateRequest = page.waitForRequest((request) =>
    request.url().endsWith('/api/v1/assets/1') && request.method() === 'PUT',
  );
  await dialog.getByRole('button', { name: /确\s*定/ }).click();
  await updateRequest;

  await expect(page.getByRole('row').filter({ hasText: '更新资产' })).toBeVisible();
  await page.getByRole('row').filter({ hasText: '更新资产' }).getByText('更新资产', { exact: true }).click();
  await expect(page.getByText('更新资产', { exact: true })).toHaveCount(2);
});
