import { expect, test, type Page } from '@playwright/test';

async function mockSettingsBase(page: Page, groups: unknown[]) {
  await page.route('**/api/v1/auth/me', (route) =>
    route.fulfill({
      json: {
        id: 'admin',
        userName: 'admin',
        displayName: '管理员',
        roles: [],
        menus: [],
        permissions: ['settings.manage'],
        buttonCodes: ['btn.settings.save'],
        enabledModules: ['core', 'system', 'files', 'jobs', 'organization', 'permissions', 'logging', 'profile'],
        accessibleRoutes: [{ path: '/system/settings', title: '系统参数', parentTitles: [], code: 'menu.settings' }],
      },
    }),
  );
  await page.route('**/api/v1/auth/csrf', (route) =>
    route.fulfill({ json: { token: 'test', headerName: 'X-CSRF-TOKEN' } }),
  );
  await page.route('**/api/v1/notifications/unread-count', (route) =>
    route.fulfill({ json: { count: 0 } }),
  );
  await page.route('**/api/v1/settings/public', (route) =>
    route.fulfill({
      json: {
        siteName: '测试站点',
        primaryColor: '#1890ff',
        logoUrl: null,
        hasCustomLogo: false,
        defaultLocale: 'zh-CN',
        defaultTimezone: 'Asia/Shanghai',
        defaultDateFormat: 'YYYY-MM-DD',
      },
    }),
  );
  await page.route('**/api/v1/settings/groups', (route) => route.fulfill({ json: groups }));
}

test('分组参数预览差异并仅提交变更项，附带原因与乐观版本号', async ({ page }) => {
  await mockSettingsBase(page, [
    {
      group: 'brand',
      displayName: '品牌与外观',
      versionNumber: 3,
      items: [
        {
          key: 'SiteName',
          displayName: '站点名称',
          valueType: 'string',
          value: '测试站点',
          defaultValue: '企业后台管理',
          source: 'Saved',
          description: '系统显示名称',
        },
        {
          key: 'BrandPrimaryColor',
          displayName: '品牌主色',
          valueType: 'string',
          value: '#1890ff',
          defaultValue: '#1890ff',
          source: 'Default',
          description: '品牌主色',
        },
      ],
    },
    {
      group: 'files',
      displayName: '文件与批处理',
      versionNumber: 1,
      items: [
        {
          key: 'ExportRetentionDays',
          displayName: '导出保留天数',
          valueType: 'integer',
          value: '14',
          defaultValue: '14',
          source: 'Default',
          description: '导出文件保留天数',
        },
      ],
    },
  ]);

  await page.route('**/api/v1/settings/groups/brand', (route) =>
    route.fulfill({
      json: {
        group: 'brand',
        displayName: '品牌与外观',
        versionNumber: 4,
        items: [
          {
            key: 'SiteName',
            displayName: '站点名称',
            valueType: 'string',
            value: '新站点',
            defaultValue: '企业后台管理',
            source: 'Saved',
            description: '系统显示名称',
          },
          {
            key: 'BrandPrimaryColor',
            displayName: '品牌主色',
            valueType: 'string',
            value: '#1890ff',
            defaultValue: '#1890ff',
            source: 'Default',
            description: '品牌主色',
          },
        ],
      },
    }),
  );

  await page.goto('/system/settings');
  await expect(page.getByTestId('setting-source-SiteName')).toContainText('已覆盖');
  await expect(page.getByTestId('setting-source-BrandPrimaryColor')).toContainText('默认值');

  await page.getByTestId('setting-input-SiteName').fill('新站点');
  await page.getByTestId('settings-save-btn').click();

  const diffModal = page.getByTestId('settings-diff-modal');
  await expect(diffModal).toBeVisible();
  await expect(diffModal).toContainText('测试站点');
  await expect(diffModal).toContainText('新站点');
  await page.getByTestId('settings-reason-input').fill('更新站点品牌名称');

  const patch = page.waitForRequest(
    (req) => req.url().endsWith('/api/v1/settings/groups/brand') && req.method() === 'PATCH',
  );
  await page.getByTestId('settings-confirm-save-btn').click();

  expect((await patch).postDataJSON()).toEqual({
    expectedVersion: 3,
    reason: '更新站点品牌名称',
    values: { SiteName: '新站点' },
  });
});

test('整数系统参数不受固定上限限制', async ({ page }) => {
  await mockSettingsBase(page, [
    {
      group: 'files',
      displayName: '文件与批处理',
      versionNumber: 0,
      items: [
        {
          key: 'JobMaxAttempts',
          displayName: '任务最大重试次数',
          valueType: 'integer',
          value: '60',
          defaultValue: '60',
          source: 'Default',
          description: '最大尝试次数',
        },
      ],
    },
  ]);

  await page.route('**/api/v1/settings/groups/files', (route) =>
    route.fulfill({
      json: {
        group: 'files',
        displayName: '文件与批处理',
        versionNumber: 1,
        items: [
          {
            key: 'JobMaxAttempts',
            displayName: '任务最大重试次数',
            valueType: 'integer',
            value: '61',
            defaultValue: '60',
            source: 'Saved',
            description: '最大尝试次数',
          },
        ],
      },
    }),
  );

  await page.goto('/system/settings');
  const input = page.getByRole('spinbutton');
  await expect(input).toHaveValue('60');
  await expect(input).not.toHaveAttribute('max', '30');
  await input.fill('61');
  await page.getByTestId('settings-save-btn').click();
  await page.getByTestId('settings-reason-input').fill('调整任务重试次数');

  const patch = page.waitForRequest(
    (request) => request.url().endsWith('/api/v1/settings/groups/files') && request.method() === 'PATCH',
  );
  await page.getByTestId('settings-confirm-save-btn').click();
  expect((await patch).postDataJSON()).toEqual({
    expectedVersion: 0,
    reason: '调整任务重试次数',
    values: { JobMaxAttempts: '61' },
  });
});

test('默认语言、时区与日期格式支持下拉选择并仅提交变更项', async ({ page }) => {
  await mockSettingsBase(page, [
    {
      group: 'regional',
      displayName: '区域与时间',
      versionNumber: 2,
      items: [
        {
          key: 'DefaultLocale',
          displayName: '默认语言',
          valueType: 'string',
          value: 'zh-CN',
          defaultValue: 'zh-CN',
          source: 'Saved',
          description: '站点默认语言与地区',
        },
        {
          key: 'DefaultTimezone',
          displayName: '默认时区',
          valueType: 'string',
          value: 'Asia/Shanghai',
          defaultValue: 'Asia/Shanghai',
          source: 'Saved',
          description: '默认显示时区',
        },
        {
          key: 'DefaultDateFormat',
          displayName: '默认日期格式',
          valueType: 'string',
          value: 'YYYY-MM-DD',
          defaultValue: 'YYYY-MM-DD',
          source: 'Saved',
          description: '默认日期格式',
        },
      ],
    },
  ]);

  await page.route('**/api/v1/settings/groups/regional', (route) =>
    route.fulfill({
      json: {
        group: 'regional',
        displayName: '区域与时间',
        versionNumber: 3,
        items: [],
      },
    }),
  );

  await page.goto('/system/settings');

  await page.getByTestId('setting-input-DefaultLocale').click();
  await page.locator('.ant-select-item-option', { hasText: 'English (en-US)' }).click();

  await page.getByTestId('setting-input-DefaultTimezone').click();
  await page.locator('.ant-select-item-option', { hasText: 'America/New_York' }).click();

  await page.getByTestId('setting-input-DefaultDateFormat').click();
  await page.locator('.ant-select-item-option', { hasText: 'YYYY/MM/DD' }).click();

  await page.getByTestId('settings-save-btn').click();
  await page.getByTestId('settings-reason-input').fill('更新区域默认值');

  const patch = page.waitForRequest(
    (req) => req.url().endsWith('/api/v1/settings/groups/regional') && req.method() === 'PATCH',
  );
  await page.getByTestId('settings-confirm-save-btn').click();
  expect((await patch).postDataJSON()).toEqual({
    expectedVersion: 2,
    reason: '更新区域默认值',
    values: {
      DefaultLocale: 'en-US',
      DefaultTimezone: 'America/New_York',
      DefaultDateFormat: 'YYYY/MM/DD',
    },
  });
});
