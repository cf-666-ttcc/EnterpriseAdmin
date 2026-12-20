import { expect, test, type Page } from '@playwright/test';

const SEED_PASSWORD = process.env.E2E_SEED_PASSWORD ?? 'DevSeed!2026';

const TINY_PNG = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2dIAAAAASUVORK5CYII=',
  'base64',
);

async function login(page: Page, userName: string): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入用户名').fill(userName);
  await page.getByPlaceholder('请输入密码').fill(SEED_PASSWORD);
  await page.getByRole('button', { name: /登\s*录/ }).click();
  await expect(page).toHaveURL('/');
  await expect(page.getByRole('heading', { name: /欢迎回来/ })).toBeVisible();
}

test.describe('S1 岗位调岗、文件中心与通用组件回归', () => {
  test('F02 & F05-A: 岗位创建/编辑防串值、在岗停用阻断、用户调岗保留角色并记录历史快照', async ({ page }) => {
    test.setTimeout(60_000);
    const suffix = Date.now().toString().slice(-5);
    const codeA = `E2E-A-${suffix}`;
    const codeB = `E2E-B-${suffix}`;
    const nameA = `测试研发岗${suffix}`;
    const nameB = `测试市场岗${suffix}`;

    await login(page, 'sysadmin');

    // Navigate to PositionsPage
    await page.goto('/organization/positions');
    await expect(page.getByRole('heading', { name: '岗位管理' })).toBeVisible();

    // Create Position A (with description) in Dept A
    await page.getByRole('button', { name: /新建岗位/ }).click();
    const drawer = page.getByRole('dialog', { name: '新建岗位' });
    await expect(drawer).toBeVisible();
    await drawer.locator('.ant-form-item', { hasText: '所属部门' }).locator('.ant-select').click();
    await page.locator('.ant-select-tree-title', { hasText: '研发部（A部门）' }).click();
    await drawer.getByLabel('岗位编码').fill(codeA);
    await drawer.getByLabel('岗位名称').fill(nameA);
    await drawer.getByLabel('岗位说明').fill('含说明的岗位A');
    await drawer.getByRole('button', { name: '保 存' }).click();
    await expect(drawer).toBeHidden();
    await expect(page.getByRole('row').filter({ hasText: codeA })).toBeVisible();

    // Create Position B (WITHOUT description) in Dept B
    await page.getByRole('button', { name: /新建岗位/ }).click();
    await expect(drawer).toBeVisible();
    await drawer.locator('.ant-form-item', { hasText: '所属部门' }).locator('.ant-select').click();
    await page.locator('.ant-select-tree-title', { hasText: '市场部（B部门）' }).click();
    await drawer.getByLabel('岗位编码').fill(codeB);
    await drawer.getByLabel('岗位名称').fill(nameB);
    await drawer.getByRole('button', { name: '保 存' }).click();
    await expect(drawer).toBeHidden();
    await expect(page.getByRole('row').filter({ hasText: codeB })).toBeVisible();

    // F05-A: Edit record A (has description), close, then edit record B (empty description) -> no leakage
    await page.getByRole('row').filter({ hasText: codeA }).getByRole('button', { name: /编\s*辑/ }).click();
    const editDrawer = page.getByRole('dialog', { name: '编辑岗位' });
    await expect(editDrawer.getByLabel('岗位说明')).toHaveValue('含说明的岗位A');
    await editDrawer.getByRole('button', { name: '取 消' }).click();
    await expect(editDrawer).toBeHidden();

    await page.getByRole('row').filter({ hasText: codeB }).getByRole('button', { name: /编\s*辑/ }).click();
    await expect(editDrawer.getByLabel('岗位编码')).toHaveValue(codeB);
    await expect(editDrawer.getByLabel('岗位说明')).toHaveValue('');
    await editDrawer.getByRole('button', { name: '取 消' }).click();
    await expect(editDrawer).toBeHidden();

    let empTransferred = false;
    try {
      // Transfer emp.a to Dept B + Position B via UsersPage EditDrawer
      await page.goto('/organization/users?keyword=emp.a');
      await expect(page.getByRole('row').filter({ hasText: 'emp.a' })).toBeVisible();
      await page.getByRole('row').filter({ hasText: 'emp.a' }).getByRole('button', { name: /编\s*辑/ }).click();
      const userDrawer = page.getByRole('dialog', { name: '编辑用户 / 调岗' });
      await expect(userDrawer).toBeVisible();

      await userDrawer.locator('.ant-form-item').filter({ has: page.locator('label', { hasText: '主部门' }) }).locator('.ant-select').click();
      await page.locator('.ant-select-tree-title', { hasText: '市场部（B部门）' }).click();
      await userDrawer.locator('.ant-form-item').filter({ has: page.locator('label', { hasText: '主岗位' }) }).locator('.ant-select').click();
      await page.locator('.ant-select-item-option', { hasText: nameB }).click();
      const transferReason = `E2E 跨部门调岗验收 ${suffix}`;
      await userDrawer.getByLabel('调岗原因').fill(transferReason);
      await userDrawer.getByRole('button', { name: '保 存' }).click();
      await expect(userDrawer).toBeHidden();
      empTransferred = true;

      // Verify row shows new department & position while Employee role remains intact
      const empRow = page.getByRole('row').filter({ hasText: 'emp.a' });
      await expect(empRow).toContainText('市场部（B部门）');
      await expect(empRow).toContainText(nameB);
      await expect(empRow).toContainText('Employee');

      // Open DetailDrawer and verify assignment history snapshot
      await empRow.getByRole('button', { name: /详\s*情/ }).click();
      const detailDrawer = page.getByRole('dialog', { name: '用户详情与组织变更记录' });
      await expect(detailDrawer.getByText(transferReason)).toBeVisible();
      await expect(detailDrawer.getByText(`无 → ${nameB}`)).toBeVisible();
      await page.keyboard.press('Escape');

      // F02-C: Attempt to disable in-use position B -> blocked with 409 conflict
      await page.goto(`/organization/positions?keyword=${encodeURIComponent(codeB)}`);
      const posBRow = page.getByRole('row').filter({ hasText: codeB });
      await expect(posBRow).toContainText('1 人');
      await posBRow.getByRole('button', { name: /停\s*用/ }).click();
      const disableResponse = page.waitForResponse(
        (response) => response.request().method() === 'PATCH' && response.url().includes('/api/v1/positions/'),
      );
      await page.getByRole('tooltip').getByRole('button', { name: /确\s*认/ }).click();
      expect((await disableResponse).status()).toBe(409);
      await expect(page.getByText(/该岗位仍有 1 名在岗人员，无法直接停用/)).toBeVisible();
      await expect(posBRow).toContainText('启用');
    } finally {
      if (empTransferred) {
        await page.goto('/organization/users?keyword=emp.a');
        await page.getByRole('row').filter({ hasText: 'emp.a' }).getByRole('button', { name: /编\s*辑/ }).click();
        const userDrawer = page.getByRole('dialog', { name: '编辑用户 / 调岗' });
        await userDrawer.locator('.ant-form-item').filter({ has: page.locator('label', { hasText: '主部门' }) }).locator('.ant-select').click();
        await page.locator('.ant-select-tree-title', { hasText: '研发部（A部门）' }).click();
        await userDrawer.getByRole('button', { name: '保 存' }).click();
        await expect(userDrawer).toBeHidden();
      }
      // Clean up test positions by disabling them
      for (const code of [codeA, codeB]) {
        await page.goto(`/organization/positions?keyword=${encodeURIComponent(code)}`);
        const row = page.getByRole('row').filter({ hasText: code });
        if ((await row.count()) > 0 && (await row.getByRole('button', { name: /停\s*用/ }).count()) > 0) {
          await row.getByRole('button', { name: /停\s*用/ }).click();
          await page.getByRole('tooltip').getByRole('button', { name: /确\s*认/ }).click();
          await expect(row).toContainText('停用');
        }
      }
    }
  });

  test('F05-B & F05-C: 列偏好跨页隔离、URL 筛选恢复与加载失败重试区分', async ({ page }) => {
    await login(page, 'sysadmin');

    // Verify failure state is distinct from empty state and supports Retry
    let shouldFail = true;
    await page.route('**/api/v1/positions?*', async (route) => {
      if (shouldFail) {
        await route.fulfill({
          status: 500,
          contentType: 'application/problem+json',
          json: { title: '模拟服务异常', status: 500 },
        });
        return;
      }
      await route.continue();
    });

    await page.goto('/organization/positions');
    await expect(page.getByText('数据加载失败')).toBeVisible({ timeout: 10_000 });
    shouldFail = false;
    await page.getByRole('button', { name: '重 试' }).click();
    await expect(page.getByText('数据加载失败')).toHaveCount(0);
    await page.unroute('**/api/v1/positions?*');

    // Toggle column visibility on PositionsPage -> isolated from UsersPage
    try {
      await page.getByRole('button', { name: '列设置' }).click();
      const sortCheckbox = page.getByRole('checkbox', { name: '排序' });
      if (!(await sortCheckbox.isChecked())) {
        const initReset = page.waitForResponse(
          (res) => res.request().method() === 'PATCH' && res.url().endsWith('/me/preferences/tables'),
        );
        await page.locator('.ant-popover').getByRole('button', { name: '重置' }).click();
        await initReset;
      }
      const saveReq = page.waitForResponse(
        (res) => res.request().method() === 'PATCH' && res.url().endsWith('/me/preferences/tables'),
      );
      await sortCheckbox.click();
      await expect(sortCheckbox).not.toBeChecked();
      expect((await saveReq).ok()).toBe(true);
      await expect(page.getByRole('columnheader', { name: '排序' })).toHaveCount(0);

      await page.reload();
      await expect(page.getByRole('columnheader', { name: '排序' })).toHaveCount(0);

      // UsersPage still shows all its columns unaffected
      await page.goto('/organization/users');
      await expect(page.getByRole('columnheader', { name: '主岗位' })).toBeVisible();
    } finally {
      await page.goto('/organization/positions');
      await page.getByRole('button', { name: '列设置' }).click();
      const resetReq = page.waitForResponse(
        (res) => res.request().method() === 'PATCH' && res.url().endsWith('/me/preferences/tables'),
      );
      await page.locator('.ant-popover').getByRole('button', { name: '重置' }).click();
      await resetReq;
      await expect(page.getByRole('columnheader', { name: '排序' })).toBeVisible();
    }
  });

  test('F03: 我的文件上传、详情、预览、删除入回收站与恢复', async ({ page }) => {
    const fileName = `e2e-file-${Date.now().toString().slice(-5)}.png`;
    await login(page, 'emp.a');

    await page.goto('/files');
    await expect(page.getByRole('heading', { name: '我的文件' })).toBeVisible();

    await page.getByRole('button', { name: /上传文件/ }).click();
    const modal = page.getByRole('dialog', { name: '上传文件' });
    await expect(modal).toBeVisible();

    await modal.locator('input[aria-label="选择要上传的文件"]').setInputFiles({
      name: fileName,
      mimeType: 'image/png',
      buffer: TINY_PNG,
    });
    await expect(modal.getByText('已上传')).toBeVisible();
    await modal.getByRole('button', { name: '完 成' }).click();

    const row = page.getByRole('row').filter({ hasText: fileName });
    await expect(row).toBeVisible();
    await expect(row).toContainText('有效');

    // Open preview modal
    await row.getByRole('button', { name: /预\s*览/ }).click();
    const previewModal = page.getByRole('dialog', { name: `预览：${fileName}` });
    await expect(previewModal.locator(`img[alt="${fileName}"]`)).toBeVisible();
    await previewModal.getByRole('button', { name: '关 闭' }).click();

    // Delete to recycle bin, then restore back to Active
    await row.getByRole('button', { name: /更多操作/ }).click();
    await page.getByRole('menuitem', { name: '删除' }).click();
    await page.getByRole('dialog').getByRole('button', { name: /确\s*认/ }).click();
    await expect(row).toContainText('回收站');

    await row.getByRole('button', { name: /恢\s*复/ }).click();
    await expect(row).toContainText('有效');

    // Clean up by deleting back to recycle bin
    await row.getByRole('button', { name: /更多操作/ }).click();
    await page.getByRole('menuitem', { name: '删除' }).click();
    await page.getByRole('dialog').getByRole('button', { name: /确\s*认/ }).click();
    await expect(row).toContainText('回收站');
  });
});
