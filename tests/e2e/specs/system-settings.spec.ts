import { expect, test } from '@playwright/test';

test('修改站点名称不会把导出保留期的部署值保存为覆盖值', async ({ page }) => {
  const siteVersion = 'bad1202d-3f81-4780-aef0-f3576b04fe46';
  await page.route('**/api/v1/auth/me', (route) => route.fulfill({ json: {
    id: 'admin', userName: 'admin', displayName: '管理员', roles: [], menus: [],
    permissions: ['settings.manage'], buttonCodes: ['btn.settings.save'],
    accessibleRoutes: [{ path: '/system/settings', title: '系统参数', parentTitles: [], code: 'menu.settings' }],
  } }));
  await page.route('**/api/v1/auth/csrf', (route) => route.fulfill({ json: { token: 'test', headerName: 'X-CSRF-TOKEN' } }));
  await page.route('**/api/v1/notifications/unread-count', (route) => route.fulfill({ json: { count: 0 } }));
  await page.route('**/api/v1/settings', (route) => route.fulfill({ json: [
    { key: 'SiteName', valueType: 'string', value: '测试站点', rowVersion: siteVersion },
    { key: 'ExportRetentionDays', valueType: 'integer', value: '14', rowVersion: null },
  ] }));
  await page.goto('/system/settings');
  await expect(page.getByRole('spinbutton')).toHaveValue('14');
  await page.getByLabel('SiteName').fill('新站点');
  const patch = page.waitForRequest((req) => req.url().endsWith('/api/v1/settings') && req.method() === 'PATCH');
  await page.getByRole('button', { name: '保存参数' }).click();
  expect((await patch).postDataJSON()).toEqual({
    settings: { SiteName: '新站点' }, rowVersions: { SiteName: siteVersion },
  });
});

test('整数系统参数不受固定上限限制', async ({ page }) => {
  await page.route('**/api/v1/auth/me', (route) => route.fulfill({ json: {
    id: 'admin', userName: 'admin', displayName: '管理员', roles: [], menus: [],
    permissions: ['settings.manage'], buttonCodes: ['btn.settings.save'],
    accessibleRoutes: [{ path: '/system/settings', title: '系统参数', parentTitles: [], code: 'menu.settings' }],
  } }));
  await page.route('**/api/v1/auth/csrf', (route) => route.fulfill({ json: { token: 'test', headerName: 'X-CSRF-TOKEN' } }));
  await page.route('**/api/v1/notifications/unread-count', (route) => route.fulfill({ json: { count: 0 } }));
  await page.route('**/api/v1/settings', (route) => route.fulfill({ json: [
    { key: 'JobMaxAttempts', valueType: 'integer', value: '60', rowVersion: null },
  ] }));

  await page.goto('/system/settings');
  const input = page.getByRole('spinbutton');
  await expect(input).toHaveValue('60');
  await expect(input).not.toHaveAttribute('max', '30');
  await input.fill('61');
  const patch = page.waitForRequest((request) =>
    request.url().endsWith('/api/v1/settings') && request.method() === 'PATCH',
  );
  await page.getByRole('button', { name: '保存参数' }).click();
  expect((await patch).postDataJSON()).toEqual({
    settings: { JobMaxAttempts: '61' }, rowVersions: { JobMaxAttempts: null },
  });
});
