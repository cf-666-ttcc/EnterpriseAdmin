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
