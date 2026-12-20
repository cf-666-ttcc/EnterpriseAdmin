import { expect, test } from '@playwright/test';
import { readFile, writeFile } from 'node:fs/promises';

test.beforeEach(async ({ page }) => {
  test.setTimeout(90000);
  await page.goto('/login');
  await page.getByPlaceholder('请输入用户名').fill('sysadmin');
  await page.getByPlaceholder('请输入密码').fill(process.env.E2E_SEED_PASSWORD!);
  await page.getByRole('button', { name: /登\s*录/ }).click();
  await expect(page.getByRole('heading', { name: /欢迎回来|Welcome back/i })).toBeVisible({ timeout: 30000 });
});

test('F06-A/C CSV import and filtered download after refresh', async ({ page }, info) => {
  const code = '00' + Date.now();
  await page.goto('/organization/positions');
  await page.getByRole('button', { name: /导入 CSV|Import CSV/i }).click();
  const dialog = page.getByRole('dialog');
  // downloadProtectedFile fetches the protected CSV and then creates a Blob URL.
  // That browser-side Blob download is not guaranteed to emit Playwright's
  // page-level `download` event, so assert the actual protected response.
  const templateResponse = page.waitForResponse((response) => {
    const url = new URL(response.url());
    return url.pathname === '/api/v1/transfers/positions/template'
      && response.request().method() === 'GET';
  });
  await dialog.getByText(/下载 v1 模板|Download v1 Template/i).click();
  const template = await templateResponse;
  expect(template.status()).toBe(200);
  expect(template.headers()['content-disposition']).toMatch(/positions-v1\.csv/i);
  expect((await template.text()).replace(/^\uFEFF/, '')).toContain(
    'positionCode,positionName,departmentCode,sortOrder',
  );
  const header = 'positionCode,positionName,departmentCode,sortOrder\r\n';
  const csv = header + code + 'A,目标岗位,DEPT-A,1\r\n' + code + 'B,其他岗位,DEPT-B,2\r\n';
  const invalid = header + Array.from({ length: 8 }, (_, i) => `${code}${i},合成岗位,DEPT-A,1\r\n`).join('')
    + code + '8,,DEPT-A,\r\n' + code + '9,无效部门,UNKNOWN,\r\n';
  await dialog.locator('input[type=file]').setInputFiles({ name: 'invalid.csv', mimeType: 'text/csv', buffer: Buffer.from(invalid) });
  await expect(dialog.getByText(/有效 8 行，错误 2 行，已写入 0 行|8 valid, 2 invalid, 0 written/i)).toBeVisible({ timeout: 15000 });
  await expect(dialog.getByText('positionName')).toBeVisible();
  await expect(dialog.getByText('departmentCode')).toBeVisible();
  await expect(dialog.getByText(/确认入队|Confirm & Enqueue/i)).toHaveCount(0);
  await dialog.screenshot({ path: info.outputPath('preview.png') });
  await dialog.locator('input[type=file]').setInputFiles({ name: 'two.csv', mimeType: 'text/csv', buffer: Buffer.from(csv) });
  await expect(dialog.getByText(/有效 2 行，错误 0 行|2 valid, 0 invalid/i)).toBeVisible();
  await dialog.getByText(/确认入队|Confirm & Enqueue/i).click();
  await expect(dialog.getByText(/处理成功|Completed successfully/i)).toBeVisible({ timeout: 30000 });
  await expect(dialog.getByText(/共 2 行，已写入 2 行|2 rows total, 2 rows written/i)).toBeVisible();
  const refresh = page.waitForResponse(r => new URL(r.url()).pathname === '/api/v1/positions' && r.request().method() === 'GET');
  await dialog.locator('.ant-modal-close').click();
  expect((await refresh).ok()).toBe(true);
  await expect(dialog).toBeHidden();
  await expect(page.locator('button.ant-btn-loading', { hasText: '查询' })).toHaveCount(0);
  const keyword = page.getByPlaceholder(/编码或岗位名称|Code or position name/i);
  await keyword.fill(code + 'A');
  await page.getByTestId('pro-grid-content').getByRole('button', { name: /查\s*询|Search/i }).click();
  await expect(page).toHaveURL(new RegExp('keyword=' + code + 'A'));
  await page.reload();
  await expect(page.getByText(code + 'A', { exact: true })).toBeVisible();
  await keyword.fill(code + 'B');
  await page.getByRole('button', { name: /导出 CSV|Export CSV/i }).click();
  await page.getByText(/全部筛选结果|All Filtered Results/i).click();
  const downloadResponse = page.waitForResponse((response) => {
    const url = new URL(response.url());
    return /^\/api\/v1\/jobs\/[^/]+\/result$/.test(url.pathname)
      && response.request().method() === 'GET';
  });
  await dialog.getByText(/下载结果|Download Result/i).click({ timeout: 30000 });
  const file = await downloadResponse;
  expect(file.status()).toBe(200);
  const dest = info.outputPath('positions.csv');
  const actual = (await file.text()).replace(/^\uFEFF/, '');
  await writeFile(dest, actual, 'utf8');
  expect(actual).toBe(header + code + 'A,目标岗位,DEPT-A,1\r\n');
  await info.attach('实际导出', { path: dest, contentType: 'text/csv' });
  console.log('F06-C actual', actual);
});

test('F02-B/C batch preview preserves roles and blocks the last admin', async ({ page }, info) => {
  await page.goto('/organization/users');
  const admin = page.getByRole('row').filter({ hasText: 'sysadmin' });
  const dialog = page.getByRole('dialog', { name: '批量变更' });
  await admin.getByRole('checkbox').check();
  await page.getByRole('button', { name: /批量变更（1）/ }).click();
  await dialog.locator('.ant-select').click();
  await page.locator('.ant-select-item-option', { hasText: '停用' }).click();
  await dialog.getByText('预览变更').click();
  await expect(dialog.getByText(/至少保留一名有效系统管理员/)).toBeVisible();
  await expect(dialog.getByRole('button', { name: '确认变更' })).toBeDisabled();
  await dialog.locator('.ant-modal-close').click();
  await expect(dialog).toBeHidden();
  await admin.getByRole('checkbox').uncheck();
  for (const username of ['emp.a', 'emp.b']) {
    await page.getByRole('row').filter({ hasText: username }).getByRole('checkbox').check();
  }
  await page.getByRole('button', { name: /批量变更（2）/ }).click();
  await dialog.locator('.ant-select').click();
  await page.locator('.ant-select-item-option', { hasText: '调岗' }).click();
  await dialog.locator('.ant-form-item', { hasText: '目标部门' }).locator('.ant-select').click();
  await page.locator('.ant-select-tree-title', { hasText: '(HQ)' }).click();
  await dialog.getByText('预览变更').click();
  await expect(dialog.getByText('选中 2 人，可处理 2 人')).toBeVisible();
  await expect(dialog.getByText('Employee', { exact: true })).toHaveCount(2);
  await dialog.screenshot({ path: info.outputPath('transfer-preview.png') });
  await dialog.locator('.ant-modal-close').click();
});

test('F04-A/B publish, read and acknowledge through inbox', async ({ page }, info) => {
  const title = 'S2-' + Date.now();
  const filename = title + '.txt';
  await page.goto('/system/announcements');
  await page.getByText('新建公告').click();
  const dialog = page.getByRole('dialog');
  await dialog.getByLabel('标题').fill(title);
  await dialog.getByLabel('正文').fill('合成公告正文');
  await dialog.getByText('需要确认').click();
  await dialog.getByText('全体在职用户').click();
  await dialog.locator('input[type=file]').setInputFiles({ name: filename, mimeType: 'text/plain', buffer: Buffer.from(title) });
  await expect(dialog.getByText(filename)).toBeVisible();
  await dialog.getByText('保存草稿').click();
  const row = page.getByRole('row').filter({ hasText: title });
  const detailRequest = page.waitForResponse(r => /\/api\/v1\/announcements\/[a-f0-9-]+$/.test(r.url()) && r.request().method() === 'GET');
  await row.getByRole('button', { name: /编\s*辑/ }).click();
  expect((await detailRequest).status()).toBe(200);
  await expect(dialog.getByLabel('正文')).toHaveValue('合成公告正文');
  await dialog.getByLabel('摘要').fill('合成公告摘要');
  const editRequest = page.waitForResponse(r => r.url().includes('/announcements/') && r.request().method() === 'PATCH');
  await dialog.getByText('保存草稿').click();
  expect((await editRequest).status()).toBe(200);
  await expect(dialog).toHaveCount(0);
  await row.getByText('预览受众').click();
  await expect(dialog.getByText('合成公告正文')).toBeVisible();
  await dialog.getByRole('button', { name: '立即发布' }).click();
  await expect(row.getByText('已发布')).toBeVisible();
  await page.goto('/notifications');
  await expect(async () => {
    await page.reload();
    await expect(page.getByText(title)).toBeVisible({ timeout: 2500 });
  }).toPass({ timeout: 30000 });
  await page.getByText('全部已读').click();
  await page.locator('.ant-segmented').getByText('待确认').click();
  await page.getByText('查看详情').first().click();
  await expect(dialog.getByText('合成公告正文')).toBeVisible();
  const attachmentResponse = page.waitForResponse(r => r.url().includes('/me/announcements/') && r.url().includes('/files/'));
  await dialog.getByText(filename).click();
  const attachment = await attachmentResponse;
  expect(attachment.status()).toBe(200);
  const link = attachment.url();
  const dest = info.outputPath('attachment.txt');
  await writeFile(dest, await attachment.text(), 'utf8');
  expect(await readFile(dest, 'utf8')).toBe(title);
  await dialog.getByText('我已知悉').click();
  await expect(dialog.getByText(/已确认/)).toBeVisible();
  await page.goto('/system/announcements');
  await row.getByText('查看回执').click();
  await expect(dialog.getByText(/已确认 1/)).toBeVisible();
  await dialog.screenshot({ path: info.outputPath('receipt.png') });
  await dialog.locator('.ant-modal-close').click();
  await row.getByRole('button', { name: /撤\s*回/ }).click();
  await page.locator('.ant-popconfirm').getByRole('button', { name: /确\s*定|确\s*认/ }).click();
  await expect(row.getByText('已撤回')).toBeVisible();
  expect((await page.request.get(link)).status()).toBe(404);
  console.log('F03-C', link, 'withdrawn=404');
  await page.goto('/files');
  const file = page.getByRole('row').filter({ hasText: filename });
  await expect(file).toContainText('公告附件');
  await expect(file.getByRole('button', { name: /预\s*览|下\s*载/ })).toHaveCount(0);
});
