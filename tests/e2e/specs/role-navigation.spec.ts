import { expect, test } from '@playwright/test';

test('登录后返回原角色页并显示菜单关联的 API 权限', async ({ page }) => {
  const password = process.env.E2E_SEED_PASSWORD ?? '';
  test.skip(!password, '需要 E2E_SEED_PASSWORD');

  const target = '/permissions/roles?source=menu';
  await page.goto(target);
  await expect(page).toHaveURL('/login');
  await page.getByPlaceholder('请输入用户名').fill(process.env.E2E_SYSADMIN ?? 'sysadmin');
  await page.getByPlaceholder('请输入密码').fill(password);
  await page.getByRole('button', { name: '登 录' }).click();
  await expect(page).toHaveURL(target);

  const role = page.getByRole('row').filter({ hasText: 'DeptManager' });
  await role.getByRole('button', { name: '配置菜单与权限' }).click();
  const menu = page.getByRole('dialog').getByRole('row').filter({ hasText: 'btn.roles.edit' });
  await expect(menu.getByRole('cell', { name: 'roles.manage', exact: true })).toBeVisible();
});

test('布局与主题设置实时作用于真实业务页并在刷新后保留', async ({ page }) => {
  const password = process.env.E2E_SEED_PASSWORD ?? '';
  test.skip(!password, '需要 E2E_SEED_PASSWORD');

  const empUser = process.env.E2E_DEPT_A_EMPLOYEE ?? 'emp.a';
  const mgrUser = process.env.E2E_DEPT_A_MANAGER ?? 'mgr.a';

  // Login as emp.a -> login page must not show setting handle
  await page.goto('/login');
  await expect(page.locator('.ant-pro-setting-drawer-handle')).toHaveCount(0);
  await page.getByPlaceholder('请输入用户名').fill(empUser);
  await page.getByPlaceholder('请输入密码').fill(password);
  await page.getByRole('button', { name: '登 录' }).click();
  await expect(page).not.toHaveURL(/\/login$/);

  await page.goto('/expenses');
  await expect(page.locator('html')).toHaveAttribute('data-nav-theme', 'light');
  await expect(page.locator('html')).toHaveAttribute('data-pro-layout', 'mix');

  // Open SettingDrawer and test side -> top -> mix + splitMenus + realDark + colorPrimary
  const handle = page.locator('.ant-pro-setting-drawer-handle');
  await handle.click();
  const drawer = page.getByRole('dialog', { name: '布局与主题设置' });
  await expect(drawer).toBeVisible();

  await drawer.locator('.ant-pro-setting-drawer-block-checkbox-item-side').click();
  await expect(page.locator('.ant-pro-layout-side')).toBeVisible();

  await drawer.locator('.ant-pro-setting-drawer-block-checkbox-item-top').click();
  await expect(page.locator('.ant-pro-layout-top')).toBeVisible();

  await drawer.locator('.ant-pro-setting-drawer-block-checkbox-item-mix').click();
  await drawer.locator('.split-menus').click();
  await drawer.locator('.ant-pro-setting-drawer-block-checkbox-item-realDark').click();
  await drawer.locator('.ant-pro-setting-drawer-theme-color-block').nth(6).click();

  await expect(page.locator('html')).toHaveAttribute('data-nav-theme', 'realDark');
  await expect(page.locator('html')).toHaveAttribute('data-pro-layout', 'mix');
  await page.keyboard.press('Escape');

  // Verify dynamic navigation in splitMenus mode works against real backend menus
  await page.getByRole('menuitem', { name: /工作台/ }).click();
  await expect(page).toHaveURL('/');
  await page.getByRole('menuitem', { name: /费用管理/ }).click();
  await expect(page).toHaveURL('/expenses');

  // Reload preserves emp.a preferences
  await page.reload();
  await expect(page.locator('html')).toHaveAttribute('data-nav-theme', 'realDark');
  await expect(page.getByRole('heading', { name: '费用申请管理' })).toBeVisible();

  // Logout -> login page hides gear; login as mgr.a -> default light theme (per-account isolation)
  await page.getByRole('button', { name: '账户菜单' }).click();
  await page.getByRole('menuitem', { name: '退出登录' }).click();
  await expect(page).toHaveURL('/login');
  await expect(page.locator('.ant-pro-setting-drawer-handle')).toHaveCount(0);

  await page.getByPlaceholder('请输入用户名').fill(mgrUser);
  await page.getByPlaceholder('请输入密码').fill(password);
  await page.getByRole('button', { name: '登 录' }).click();
  await expect(page).not.toHaveURL(/\/login$/);
  await expect(page.locator('html')).toHaveAttribute('data-nav-theme', 'light');
  await expect(page.locator('html')).toHaveAttribute('data-pro-layout', 'mix');

  // Logout mgr.a, log back in as emp.a -> restore defaults cleanly
  await page.getByRole('button', { name: '账户菜单' }).click();
  await page.getByRole('menuitem', { name: '退出登录' }).click();
  await expect(page).toHaveURL('/login');

  await page.getByPlaceholder('请输入用户名').fill(empUser);
  await page.getByPlaceholder('请输入密码').fill(password);
  await page.getByRole('button', { name: '登 录' }).click();
  await expect(page).not.toHaveURL(/\/login$/);
  await expect(page.locator('html')).toHaveAttribute('data-nav-theme', 'realDark');

  await handle.click();
  await drawer.getByRole('button', { name: /恢复默认/ }).click();
  await expect(page.locator('html')).toHaveAttribute('data-nav-theme', 'light');
  await expect(page.locator('html')).toHaveAttribute('data-pro-layout', 'mix');
});
