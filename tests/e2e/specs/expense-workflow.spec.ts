import { expect, test, type Page } from '@playwright/test';

/**
 * Acceptance credentials are provided via environment variables (never hardcoded in source).
 * Seeded by `dotnet run -- --seed` in local/CI test environments.
 */
const E2E_PASSWORD = process.env.E2E_SEED_PASSWORD ?? '';
const ACCOUNTS = {
  deptAEmployee: process.env.E2E_DEPT_A_EMPLOYEE ?? 'emp_a',
  deptAManager: process.env.E2E_DEPT_A_MANAGER ?? 'mgr_a',
  finance: process.env.E2E_FINANCE ?? 'finance_user',
  auditor: process.env.E2E_AUDITOR ?? 'auditor_user',
};

async function loginAs(page: Page, userName: string, password: string): Promise<void> {
  await page.goto('/login');
  await page.getByPlaceholder('请输入用户名').fill(userName);
  await page.getByPlaceholder('请输入密码').fill(password);
  await page.getByRole('button', { name: '登 录' }).click();
  await expect(page).not.toHaveURL(/\/login$/);
}

async function logout(page: Page): Promise<void> {
  const userBtn = page.locator('header button').last();
  await userBtn.click();
  await page.getByText('退出登录').click();
  await expect(page).toHaveURL(/\/login$/);
}

test.describe('核心费用申请端到端闭环 (Batch C)', () => {
  test.skip(!E2E_PASSWORD, '需要通过环境变量 E2E_SEED_PASSWORD 提供测试环境种子账号密码');

  test('员工创建草稿 -> 提交 -> 主管审批 -> 财务查看与导出 -> 审计查询', async ({ page }) => {
    const uniqueReason = `E2E 差旅报销-${Date.now()}`;

    // 1. A 部门员工登录、创建草稿并提交
    await loginAs(page, ACCOUNTS.deptAEmployee, E2E_PASSWORD);
    await page.goto('/expenses');
    await page.getByRole('button', { name: '新建申请' }).click();
    await page.getByPlaceholder('例如：1280.50').fill('268.50');
    await page.getByPlaceholder('请详细说明费用用途、发生时间与关联项目').fill(uniqueReason);
    await page.getByRole('button', { name: '保存草稿' }).click();
    await expect(page.getByText(uniqueReason)).toBeVisible();

    // 进入详情页提交审批
    const row = page.locator('tr', { hasText: uniqueReason });
    await row.getByRole('link', { name: '详情' }).click();
    await expect(page.getByText('草稿')).toBeVisible();
    await page.getByRole('button', { name: '提交审批' }).click();
    await page.getByRole('button', { name: '确认提交' }).click();
    await expect(page.getByText('待审批')).toBeVisible();
    await logout(page);

    // 2. A 部门主管登录并审批通过
    await loginAs(page, ACCOUNTS.deptAManager, E2E_PASSWORD);
    await page.goto('/expenses/pending');
    const pendingRow = page.locator('tr', { hasText: uniqueReason });
    await expect(pendingRow).toBeVisible();
    await pendingRow.getByRole('button', { name: '通过' }).click();
    await page.getByRole('button', { name: '通 过' }).click();
    await expect(page.getByText('已审批通过')).toBeVisible();
    await logout(page);

    // 3. 财务登录查看并触发 CSV 导出
    await loginAs(page, ACCOUNTS.finance, E2E_PASSWORD);
    await page.goto('/expenses');
    await expect(page.getByText(uniqueReason)).toBeVisible();
    await page.getByRole('button', { name: '导出 CSV' }).click();
    await expect(page).toHaveURL(/\/jobs$/);
    await expect(page.getByText('任务中心')).toBeVisible();
    await logout(page);

    // 4. 审计员登录查询审计日志
    await loginAs(page, ACCOUNTS.auditor, E2E_PASSWORD);
    await page.goto('/audit');
    await expect(page.getByText('审计日志（只读）')).toBeVisible();
    await page.getByPlaceholder('按动作过滤（如 Expense.Approved）').fill('Expense.Approved');
    await page.getByPlaceholder('按动作过滤（如 Expense.Approved）').press('Enter');
    await expect(page.locator('tbody tr').first()).toBeVisible();
  });
});
