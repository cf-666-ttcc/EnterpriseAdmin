import { expect, test } from '@playwright/test';

const role = {
  id: 'reviewer', name: 'Reviewer', isSystemProtected: false, rowVersion: '7',
  menuIds: ['root', 'view'],
  grants: [{
    permissionCode: 'expenses.read', scopeType: 'SpecificDepartments',
    includeSubDepartments: false, specificDepartmentIds: ['a'],
  }],
};
const menu = { type: 'Menu', isActive: true, isPublic: false, isVisible: true, children: [] };

test.beforeEach(async ({ page }) => {
  await page.route('**/api/v1/auth/me', (route) => route.fulfill({ json: {
    id: 'operator', userName: 'operator', displayName: '管理员', roles: ['Owner'], menus: [],
    permissions: ['roles.read', 'roles.manage', 'departments.read', 'users.read', 'users.manage'],
    buttonCodes: ['btn.roles.grant', 'btn.users.assign_roles'],
    accessibleRoutes: ['/permissions/roles', '/organization/users'].map((path) => ({
      path, title: path, parentTitles: [], code: path,
    })),
  } }));
  await page.route('**/api/v1/auth/csrf', (route) => route.fulfill({ json: { token: 'test', headerName: 'X-CSRF-TOKEN' } }));
  await page.route('**/api/v1/settings', (route) => route.fulfill({ json: [] }));
  await page.route('**/api/v1/notifications/unread-count', (route) => route.fulfill({ json: { count: 0 } }));
  await page.route('**/api/v1/roles', (route) => route.fulfill({ json: [
    role, { ...role, id: 'owner', name: 'Owner' }, { ...role, id: 'system', name: 'System', isSystemProtected: true },
  ] }));
  await page.route('**/api/v1/departments/tree', (route) => route.fulfill({ json: [
    { id: 'a', code: 'A', name: '财务部', children: [] }, { id: 'b', code: 'B', name: '销售部', children: [] },
  ] }));
  await page.route('**/api/v1/menus/tree', (route) => route.fulfill({ json: [{
    ...menu, id: 'root', title: '费用', code: 'root', type: 'Directory', children: [
      { ...menu, id: 'view', parentId: 'root', title: '查看费用', code: 'view', permissionCode: 'expenses.read' },
      { ...menu, id: 'edit', parentId: 'root', title: '编辑费用', code: 'edit', permissionCode: 'expenses.edit' },
    ],
  }] }));
  await page.route('**/api/v1/permissions/catalog', (route) => route.fulfill({ json: [
    { code: 'expenses.read', resource: 'expenses', operation: 'read', displayName: '查看费用', supportsDataScope: true },
    { code: 'expenses.edit', resource: 'expenses', operation: 'edit', displayName: '编辑费用', supportsDataScope: false },
  ] }));
});

test('筛选资源后只联动选中项，预览部门变更并提交全部授权', async ({ page }) => {
  await page.route('**/api/v1/roles/reviewer/grants', (route) => route.fulfill({ json: role }));
  await page.goto('/permissions/roles');
  await page.getByRole('row').filter({ hasText: 'Reviewer' }).getByRole('button', { name: '配置菜单与权限' }).click();
  const drawer = page.getByRole('dialog');
  const save = drawer.getByRole('button', { name: '保存授权变更' });
  await expect(save).toBeDisabled();
  await drawer.getByRole('button', { name: '全部折叠' }).click();
  const search = drawer.getByLabel('搜索菜单与按钮');
  await search.fill('EDIT');
  await expect(drawer.getByLabel('选择资源 root')).toBeDisabled();
  await expect(drawer.getByRole('button', { name: /清\s*空/ })).toBeDisabled();
  await expect(drawer.getByLabel('选择资源 view')).toHaveCount(0);
  await drawer.getByLabel('选择资源 edit').check();
  await expect(drawer.getByLabel('启用权限 expenses.edit')).toBeChecked();
  await search.press('Enter');
  await search.fill('');
  await expect(drawer.getByRole('button', { name: '全部展开' })).toBeVisible();
  await drawer.getByLabel('搜索 API 权限').fill('查看');
  await expect(drawer.getByLabel('启用权限 expenses.edit')).toHaveCount(0);
  await drawer.getByLabel('包含下级部门').check();
  await drawer.getByLabel('expenses.read 指定部门').click();
  await page.getByText('销售部 (B)', { exact: true }).click();
  await page.keyboard.press('Escape');
  await drawer.getByRole('button', { name: '预览 3 项变更' }).click();
  await expect(drawer.getByRole('list', { name: '授权变更明细' })).toBeFocused();
  await expect(drawer.getByRole('listitem').filter({ hasText: '变更数据范围' }))
    .toContainText(/财务部.*→.*含下级.*销售部/);
  const request = page.waitForRequest('**/api/v1/roles/reviewer/grants');
  await save.click();
  expect((await request).postDataJSON()).toEqual({
    rowVersion: '7', menuIds: ['root', 'view', 'edit'],
    grants: [
      { ...role.grants[0], includeSubDepartments: true, specificDepartmentIds: ['a', 'b'] },
      { permissionCode: 'expenses.edit', scopeType: 'Company', includeSubDepartments: false, specificDepartmentIds: [] },
    ],
  });
  await expect(drawer).toBeHidden();
});

test('调整数据范围后必须选择指定部门，取消后重新打开还原原始授权', async ({ page }) => {
  await page.goto('/permissions/roles');
  const open = page.getByRole('row').filter({ hasText: 'Reviewer' }).getByRole('button', { name: '配置菜单与权限' });
  await open.click();
  const drawer = page.getByRole('dialog');
  const scope = drawer.getByLabel('expenses.read 数据范围');
  await scope.click();
  await page.getByText('仅本人 (Self)', { exact: true }).click();
  await expect(drawer.getByLabel('expenses.read 指定部门')).toBeHidden();
  await scope.click();
  await page.getByText('指定部门 (Specific)', { exact: true }).last().click();
  const save = drawer.getByRole('button', { name: '保存授权变更' });
  await save.click();
  await expect(page.getByText(/请至少选择一个部门/)).toBeVisible();
  await drawer.getByRole('button', { name: /取\s*消/ }).click();
  await expect(drawer).toBeHidden();
  await open.click();
  await expect(drawer.getByText('财务部 (A)', { exact: true })).toBeVisible();
  await expect(save).toBeDisabled();
});

test('手机上本人角色和受保护角色只读且抽屉无横向溢出', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto('/permissions/roles');
  for (const name of ['Owner', 'System']) {
    await page.getByRole('row').filter({ hasText: name }).getByRole('button', { name: '配置菜单与权限' }).click();
    const drawer = page.getByRole('dialog');
    await expect(drawer.getByLabel('选择资源 view')).toBeDisabled();
    await expect(drawer.getByLabel('启用权限 expenses.read')).toBeDisabled();
    await expect(drawer.getByLabel('expenses.read 数据范围')).toBeDisabled();
    await expect(drawer.getByRole('button', { name: '保存授权变更' })).toHaveCount(0);
    const body = drawer.locator('.ant-drawer-body');
    expect(await body.evaluate((node) => node.scrollWidth <= node.clientWidth)).toBe(true);
    await page.keyboard.press('Escape');
    await expect(drawer).toBeHidden();
  }
});

test('分配角色回显异步加载的角色并保存新增项', async ({ page }) => {
  const user = { id: 'user', displayName: '张三', userName: 'zhang', roles: ['Reviewer'], isActive: true };
  await page.route('**/api/v1/users?*', (route) => route.fulfill({ json: { items: [user], total: 1 } }));
  await page.route('**/api/v1/users/user/roles', (route) => route.fulfill({ json: user }));
  await page.goto('/organization/users');
  await page.getByRole('row').filter({ hasText: '张三' }).getByRole('button', { name: /角\s*色/ }).click();
  const modal = page.getByRole('dialog');
  await expect(modal.getByText('Reviewer', { exact: true })).toBeVisible();
  await modal.getByRole('combobox').fill('Owner');
  await page.getByText('Owner', { exact: true }).click();
  await page.keyboard.press('Escape');
  const request = page.waitForRequest('**/api/v1/users/user/roles');
  await modal.getByRole('button', { name: '保存角色' }).click();
  expect((await request).postDataJSON()).toEqual({ roleIds: ['reviewer', 'owner'] });
  await expect(modal).toBeHidden();
});
