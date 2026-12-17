import { expect, test, type APIRequestContext, type Page } from '@playwright/test';
import { readFile } from 'node:fs/promises';

const BASE_URL = process.env.E2E_BASE_URL ?? 'http://127.0.0.1:51506';
const SEED_PASSWORD = process.env.E2E_SEED_PASSWORD ?? '';
const EDITION = process.env.E2E_EDITION ?? 'framework';

async function apiLogin(request: APIRequestContext, userName: string, password = SEED_PASSWORD): Promise<string> {
  const csrfRes = await request.get(`${BASE_URL}/api/v1/auth/csrf`);
  expect(csrfRes.ok()).toBeTruthy();
  const csrf = (await csrfRes.json()) as { token: string; headerName: string };

  const loginRes = await request.post(`${BASE_URL}/api/v1/auth/login`, {
    headers: { [csrf.headerName]: csrf.token },
    data: { userName, password },
  });
  expect(loginRes.ok()).toBeTruthy();

  const csrfAfter = await request.get(`${BASE_URL}/api/v1/auth/csrf`);
  expect(csrfAfter.ok()).toBeTruthy();
  const nextCsrf = (await csrfAfter.json()) as { token: string };
  return nextCsrf.token;
}

async function uiLogin(page: Page, userName: string, password = SEED_PASSWORD): Promise<void> {
  await page.goto('/login');
  const userInput = page
    .locator('input[autocomplete="username"], input[placeholder*="用户名"], input[placeholder*="Username"]')
    .first();
  const passInput = page.locator('input[type="password"]').first();
  await userInput.fill(userName);
  await passInput.fill(password);
  await page.getByRole('button', { name: /登\s*录|Sign In|Log In/i }).click();
  await expect(page).not.toHaveURL(/\/login(?:\?|$)/, { timeout: 30_000 });
}

async function uiLogout(page: Page): Promise<void> {
  const acctBtn = page.getByRole('button', { name: /账户菜单|Account menu/i });
  await acctBtn.click();
  await page.getByRole('menuitem', { name: /退出登录|Sign out|Log out/i }).click();
  await expect(page).toHaveURL(/\/login(?:\?|$)/, { timeout: 15_000 });
}

function formatZonedYmdHms(date: Date, timeZone: string): string {
  const formatter = new Intl.DateTimeFormat('en-CA', {
    timeZone,
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
    hourCycle: 'h23',
  });
  const parts: Record<string, string> = {};
  for (const p of formatter.formatToParts(date)) {
    if (p.type !== 'literal') parts[p.type] = p.value;
  }
  return `${parts.year}-${parts.month}-${parts.day} ${parts.hour === '24' ? '00' : parts.hour}:${parts.minute}:${parts.second}`;
}

export async function parseCsvRows(filePath: string): Promise<string[][]> {
  const raw = (await readFile(filePath, 'utf8')).replace(/^\uFEFF/, '').trim();
  if (!raw) return [];
  return raw.split(/\r?\n/).map((line) => line.split(','));
}

test.describe('EnterpriseAdmin S3 Real Same-Origin Browser Acceptance (V01, V04, V05, V06, V07)', () => {
  test.skip(!SEED_PASSWORD, 'E2E_SEED_PASSWORD must be provided for real same-origin S3 acceptance.');

  test('V01: Real scheduled announcement -> worker execution -> read vs ack -> schedule trace -> withdraw', async ({
    browser,
  }, info) => {
    test.setTimeout(120_000);
    const suffix = Date.now().toString().slice(-6);
    const title = `S3-V01-Sched-${suffix}`;
    const bodyText = `V01 scheduled announcement body ${suffix}`;
    const attachmentName = `v01-${suffix}.txt`;
    const attachmentContent = `v01-attachment-${suffix}`;

    const adminCtx = await browser.newContext();
    const adminPage = await adminCtx.newPage();
    const empCtx = await browser.newContext();
    const empPage = await empCtx.newPage();

    try {
      await uiLogin(adminPage, 'sysadmin');
      await adminPage.goto('/system/announcements');
      await expect(adminPage.getByTestId('announcements-page')).toBeVisible();

      // 1. Create draft with attachment & requireAcknowledgement targeting all active users
      await adminPage.getByTestId('announcement-create-btn').click();
      const draftDialog = adminPage.getByRole('dialog');
      await draftDialog.getByLabel('标题').fill(title);
      await draftDialog.getByLabel('正文').fill(bodyText);
      await draftDialog.getByText('需要确认').click();
      await draftDialog.getByText('全体在职用户').click();
      await draftDialog.locator('input[type=file]').setInputFiles({
        name: attachmentName,
        mimeType: 'text/plain',
        buffer: Buffer.from(attachmentContent),
      });
      await expect(draftDialog.getByText(attachmentName)).toBeVisible();
      await draftDialog.getByRole('button', { name: '保存草稿' }).click();
      await expect(draftDialog).toBeHidden();

      // 2. Open preview -> switch to Scheduled publish -> schedule ~14 seconds in the future (real Worker executes!)
      const row = adminPage.getByRole('row').filter({ hasText: title });
      await expect(row).toBeVisible();
      await row.getByRole('button', { name: /预览受众/ }).click();

      const publishModal = adminPage.getByTestId('announcement-publish-modal');
      await expect(publishModal).toBeVisible();
      await adminPage.getByTestId('announcement-publish-mode').getByText('预约发布', { exact: true }).click();
      await expect(adminPage.getByTestId('announcement-dynamic-audience-notice')).toBeVisible();

      const dueDate = new Date(Date.now() + 14_000);
      const dueShanghai = formatZonedYmdHms(dueDate, 'Asia/Shanghai');
      const timeInput = adminPage
        .locator('[data-testid="announcement-schedule-time"] input, input[data-testid="announcement-schedule-time"]')
        .first();
      await timeInput.click();
      await timeInput.fill(dueShanghai);
      await timeInput.press('Enter');

      await adminPage.getByRole('dialog').getByRole('button', { name: /确认预约/ }).click();
      await expect(row.getByTestId('announcement-status-Scheduled')).toBeVisible({ timeout: 15_000 });
      await adminPage.screenshot({ path: info.outputPath('v01-scheduled.png') });

      // 3. Wait for REAL background ScheduleWorkerService + JobWorkerService to fire & deliver
      await expect(async () => {
        await adminPage.getByRole('button', { name: /^reload\s*刷\s*新$|^刷\s*新$/ }).click();
        await expect(row.getByTestId('announcement-status-Published')).toBeVisible({ timeout: 2_500 });
      }).toPass({ timeout: 45_000 });

      // 4. Verify real recipient inbox: read-all does NOT clear pending ack; open -> download attachment -> acknowledge
      await uiLogin(empPage, 'emp.a');
      await empPage.goto('/notifications');
      await expect(async () => {
        await empPage.getByRole('button', { name: /^reload\s*刷\s*新$|^刷\s*新$/ }).click();
        await expect(empPage.getByText(title)).toBeVisible({ timeout: 2_500 });
      }).toPass({ timeout: 30_000 });

      await empPage.getByRole('button', { name: '全部已读' }).click();
      await empPage.locator('.ant-segmented').getByText('待确认').click();
      await expect(empPage.getByText(title)).toBeVisible();

      await empPage.getByRole('button', { name: '查看详情' }).first().click();
      const detailDialog = empPage.getByRole('dialog');
      await expect(detailDialog.getByText(bodyText)).toBeVisible();

      const attachRespPromise = empPage.waitForResponse(
        (r) => r.url().includes('/me/announcements/') && r.url().includes('/files/'),
      );
      const attachDownloadPromise = empPage.waitForEvent('download');
      await detailDialog.getByText(attachmentName).click();
      const attachUrl = (await attachRespPromise).url();
      const attachFile = await attachDownloadPromise;
      const attachDest = info.outputPath('v01-attachment.txt');
      await attachFile.saveAs(attachDest);
      expect(await readFile(attachDest, 'utf8')).toBe(attachmentContent);

      await detailDialog.getByRole('button', { name: '我已知悉' }).click();
      await expect(detailDialog.getByText(/已确认/)).toBeVisible();
      await detailDialog.locator('.ant-modal-close').click();

      // 5. Admin inspects real schedule execution history via trace link
      await row.getByRole('button', { name: /查看计划/ }).click();
      await expect(adminPage).toHaveURL('/operations/schedules');
      await expect(adminPage.getByTestId('schedules-page')).toBeVisible();
      const schedRow = adminPage.getByRole('row').filter({ hasText: title }).first();
      await expect(schedRow).toBeVisible({ timeout: 15_000 });
      await schedRow.getByRole('button', { name: /执行记录/ }).click();
      const runsDrawer = adminPage.getByTestId('schedule-runs-drawer');
      await expect(runsDrawer).toBeVisible();
      await expect(runsDrawer.getByTestId('schedule-run-status-Succeeded').first()).toBeVisible({ timeout: 15_000 });
      await adminPage.screenshot({ path: info.outputPath('v01-schedule-runs.png') });

      // 6. Admin returns to announcements -> inspects receipts -> withdraws -> attachment returns 404 while receipts stay
      await adminPage.goto('/system/announcements');
      const rowAfter = adminPage.getByRole('row').filter({ hasText: title });
      await rowAfter.getByRole('button', { name: /查看回执/ }).click();
      await expect(adminPage.getByRole('dialog').getByText(/已确认 1/)).toBeVisible();
      await adminPage.getByRole('dialog').locator('.ant-modal-close').click();

      await rowAfter.getByRole('button', { name: /撤\s*回/ }).click();
      await adminPage.locator('.ant-popconfirm').getByRole('button', { name: /确\s*定|确\s*认/ }).click();
      await expect(rowAfter.getByTestId('announcement-status-Withdrawn')).toBeVisible();

      // Attachment URL revoked for recipient
      expect((await empPage.request.get(attachUrl)).status()).toBe(404);

      // Receipts remain accessible under auth after withdraw
      await rowAfter.getByRole('button', { name: /查看回执/ }).click();
      await expect(adminPage.getByRole('dialog').getByText(/已确认 1/)).toBeVisible();
    } finally {
      await empCtx.close();
      await adminCtx.close();
    }
  });

  test('V04: Grouped settings diff/reason/409 conflict/audited restore, Brand on login+shell+title, Dictionary deactivation', async ({
    browser,
    playwright,
  }, info) => {
    test.setTimeout(120_000);
    const suffix = Date.now().toString().slice(-5);
    const brandName = `QA-Brand-${suffix}`;
    const brandColor = '#722ed1';

    const ctxA = await browser.newContext();
    const pageA = await ctxA.newPage();
    const ctxB = await browser.newContext();
    const pageB = await ctxB.newPage();
    const apiCtx = await playwright.request.newContext();

    let originalSiteName = '企业后台管理';
    let originalColor = '#1890ff';
    let originalBrandRevisionId: string | null = null;
    let createdDictItemId: string | null = null;
    const dictVal = `qa_cat_${suffix}`;
    const dictLabel = `QA停用类别${suffix}`;
    const posCode = `V04-${suffix}`;

    try {
      const csrf = await apiLogin(apiCtx, 'sysadmin');

      // Capture baseline brand settings before test
      const pubBefore = (await (await apiCtx.get(`${BASE_URL}/api/v1/settings/public`)).json()) as {
        siteName: string;
        primaryColor: string;
      };
      originalSiteName = pubBefore.siteName;
      originalColor = pubBefore.primaryColor;

      // 1. Open /system/settings in Session A AND Session B (same initial group version)
      await uiLogin(pageA, 'sysadmin');
      await pageA.goto('/system/settings');
      await expect(pageA.getByTestId('settings-page')).toBeVisible();

      await uiLogin(pageB, 'sysadmin');
      await pageB.goto('/system/settings');
      await expect(pageB.getByTestId('settings-page')).toBeVisible();

      // Session A updates SiteName + BrandPrimaryColor with diff preview + reason
      await pageA.getByTestId('setting-input-SiteName').fill(brandName);
      await pageA.getByTestId('setting-input-BrandPrimaryColor').fill(brandColor);

      // Verify dirty-tab close guard prompts and Cancel preserves both tab and unsaved edits
      await pageA.getByTestId('workbench-tab-close-/system/settings').click();
      const dirtyConfirm = pageA.locator('.ant-modal-confirm');
      await expect(dirtyConfirm).toBeVisible();
      await dirtyConfirm.getByRole('button', { name: /取\s*消|Cancel/i }).click();
      await expect(dirtyConfirm).toBeHidden();
      await expect(pageA).toHaveURL(/\/system\/settings/);
      await expect(pageA.getByTestId('setting-input-SiteName')).toHaveValue(brandName);

      await pageA.getByTestId('settings-save-btn').click();
      await expect(pageA.getByTestId('settings-diff-modal')).toBeVisible();
      await expect(pageA.getByTestId('settings-change-diff')).toContainText(brandName);
      await pageA.getByTestId('settings-reason-input').fill(`V04 brand update ${suffix}`);
      const patchA = pageA.waitForResponse(
        (r) => r.url().includes('/api/v1/settings/groups/brand') && r.request().method() === 'PATCH',
      );
      await pageA.getByTestId('settings-confirm-save-btn').click();
      expect((await patchA).status()).toBe(200);

      // Verify brand propagates to shell & document.title AND unauthenticated login page!
      await expect(pageA).toHaveTitle(new RegExp(brandName));
      const anonCtx = await browser.newContext();
      const anonPage = await anonCtx.newPage();
      try {
        await anonPage.goto('/login');
        await expect(anonPage.getByTestId('login-brand-title')).toHaveText(brandName);
        await expect(anonPage).toHaveTitle(new RegExp(brandName));
        await anonPage.screenshot({ path: info.outputPath('v04-login-brand.png') });
      } finally {
        await anonCtx.close();
      }

      // 2. Session B submits stale version -> receives real 409 conflict & preserves edits until reload!
      await pageB.getByTestId('setting-input-SiteName').fill(`Stale-${suffix}`);
      await pageB.getByTestId('settings-save-btn').click();
      await pageB.getByTestId('settings-reason-input').fill('Stale concurrent edit');
      const patchB = pageB.waitForResponse(
        (r) => r.url().includes('/api/v1/settings/groups/brand') && r.request().method() === 'PATCH',
      );
      await pageB.getByTestId('settings-confirm-save-btn').click();
      expect((await patchB).status()).toBe(409);
      await expect(pageB.getByTestId('settings-conflict-alert')).toBeVisible();
      await expect(pageB.getByTestId('setting-input-SiteName')).toHaveValue(`Stale-${suffix}`);
      await pageB.getByTestId('settings-conflict-reload-btn').click();
      await expect(pageB.getByTestId('setting-input-SiteName')).toHaveValue(brandName);

      // 3. Make a second update so we can restore the previous revision via History Drawer
      const brandNameV2 = `QA-Brand-V2-${suffix}`;
      await pageA.getByTestId('setting-input-SiteName').fill(brandNameV2);
      await pageA.getByTestId('settings-save-btn').click();
      await pageA.getByTestId('settings-reason-input').fill(`V04 brand second update ${suffix}`);
      const patchA2 = pageA.waitForResponse(
        (r) => r.url().includes('/api/v1/settings/groups/brand') && r.request().method() === 'PATCH',
      );
      await pageA.getByTestId('settings-confirm-save-btn').click();
      expect((await patchA2).status()).toBe(200);
      await expect(pageA).toHaveTitle(new RegExp(brandNameV2));

      // Open Revision History -> restore the first QA brand revision (creates new version!)
      const histResp = await apiCtx.get(`${BASE_URL}/api/v1/settings/history?group=brand&page=1&pageSize=10`);
      const histJson = (await histResp.json()) as {
        items: { id: string; versionNumber: number; reason: string }[];
      };
      const targetRev = histJson.items.find((r) => r.reason === `V04 brand update ${suffix}`);
      expect(targetRev).toBeTruthy();
      originalBrandRevisionId = targetRev!.id;

      await pageA.getByTestId('settings-history-btn').click();
      await expect(pageA.getByTestId('settings-history-drawer')).toBeVisible();
      await pageA.getByTestId(`settings-restore-btn-${originalBrandRevisionId}`).click();
      await expect(pageA.getByTestId('settings-restore-modal')).toBeVisible();
      await expect(pageA.getByTestId('settings-restore-diff')).toContainText(brandName);
      await pageA.getByTestId('settings-restore-reason-input').fill(`V04 audited restore ${suffix}`);
      const restoreResp = pageA.waitForResponse(
        (r) => r.url().includes('/restore') && r.request().method() === 'POST',
      );
      await pageA.getByTestId('settings-restore-confirm-btn').click();
      expect((await restoreResp).status()).toBe(200);
      await expect(pageA).toHaveTitle(new RegExp(brandName));

      // 4. Dictionary deactivation: create active position_category item -> bind to a Position -> deactivate -> old readable + unrelated edit works, new form hides it
      const createItemRes = await apiCtx.post(`${BASE_URL}/api/v1/dictionaries/position_category/items`, {
        headers: { 'X-CSRF-TOKEN': csrf },
        data: { value: dictVal, label: dictLabel, sortOrder: 99, isActive: true },
      });
      expect(createItemRes.ok()).toBeTruthy();
      const createdItem = (await createItemRes.json()) as { id: string };
      createdDictItemId = createdItem.id;

      const deptTree = (await (await apiCtx.get(`${BASE_URL}/api/v1/departments/tree`)).json()) as {
        id: string;
        code: string;
        children?: { id: string; code: string }[];
      }[];
      const deptAId = deptTree[0]?.children?.find((d) => d.code === 'DEPT-A')?.id ?? deptTree[0]!.id;

      const createPosRes = await apiCtx.post(`${BASE_URL}/api/v1/positions`, {
        headers: { 'X-CSRF-TOKEN': csrf },
        data: { code: posCode, name: `V04岗位${suffix}`, departmentId: deptAId, category: dictVal, sortOrder: 5 },
      });
      expect(createPosRes.status()).toBe(201);

      // Deactivate dictionary item in DictionariesPage UI & observe reference warning!
      await pageA.goto('/system/dictionaries');
      await expect(pageA.getByTestId('dictionaries-page')).toBeVisible();
      await pageA.getByRole('button', { name: /岗位分类|岗位类别|position_category/i }).click();
      await pageA.getByTestId(`dict-edit-item-${dictVal}`).click();
      await pageA.getByTestId('dict-item-active-switch').click();
      await expect(pageA.getByTestId('dict-deactivate-warning')).toBeVisible();
      await expect(pageA.getByTestId('dict-deactivate-warning')).toContainText(/1 条/);
      await pageA.getByRole('dialog').getByRole('button', { name: /保\s*存|Save/i }).click();
      await expect(pageA.getByRole('dialog')).toBeHidden();

      // Verify old Position still displays label AND unrelated edit succeeds, while create form does NOT offer deactivated item
      await pageA.goto(`/organization/positions?keyword=${encodeURIComponent(posCode)}`);
      const posRow = pageA.getByRole('row').filter({ hasText: posCode });
      await expect(posRow).toContainText(dictLabel);
      await posRow.getByRole('button', { name: /编\s*辑/ }).click();
      const editDrawer = pageA.getByRole('dialog', { name: /编辑岗位/ });
      await editDrawer.getByLabel('岗位说明').fill('Unrelated edit with inactive dict');
      await editDrawer.getByRole('button', { name: /保\s*存/ }).click();
      await expect(editDrawer).toBeHidden();
      await expect(posRow).toContainText('Unrelated edit with inactive dict');

      await pageA.getByRole('button', { name: /新建岗位/ }).click();
      const createDrawer = pageA.getByRole('dialog', { name: /新建岗位/ });
      await createDrawer.locator('.ant-form-item', { hasText: '岗位类别' }).locator('.ant-select').click();
      await expect(pageA.locator('.ant-select-item-option', { hasText: dictLabel })).toHaveCount(0);
      await pageA.keyboard.press('Escape');
      await createDrawer.getByRole('button', { name: /取\s*消/ }).click();
    } finally {
      // Revert site brand cleanly so subsequent tests see baseline branding
      try {
        const csrf = await apiLogin(apiCtx, 'sysadmin');
        const groups = (await (await apiCtx.get(`${BASE_URL}/api/v1/settings/groups`)).json()) as {
          group: string;
          versionNumber: number;
        }[];
        const brandGroup = groups.find((g) => g.group === 'brand');
        if (brandGroup) {
          await apiCtx.patch(`${BASE_URL}/api/v1/settings/groups/brand`, {
            headers: { 'X-CSRF-TOKEN': csrf },
            data: {
              expectedVersion: brandGroup.versionNumber,
              reason: 'V04 cleanup restore baseline brand',
              values: { SiteName: originalSiteName, BrandPrimaryColor: originalColor },
            },
          });
        }
      } catch {
        // best-effort cleanup
      }
      void createdDictItemId;
      await apiCtx.dispose();
      await ctxB.close();
      await ctxA.close();
    }
  });

  test('V05: Fixed-UTC browser + app timezone switch (2026-12-16T00:30:00Z), date filter + real CSV export IDs, zh-CN <-> en-US', async ({
    browser,
    playwright,
  }, info) => {
    test.setTimeout(120_000);
    // Browser timezone fixed strictly to UTC — proves app effective timezone drives rendering & boundaries!
    const utcCtx = await browser.newContext({ timezoneId: 'UTC', locale: 'en-US' });
    const page = await utcCtx.newPage();
    const apiCtx = await playwright.request.newContext();

    try {
      const browserTz = await page.evaluate(() => Intl.DateTimeFormat().resolvedOptions().timeZone);
      expect(browserTz).toBe('UTC');

      await uiLogin(page, 'sysadmin');

      // Ensure our pre-seeded V05 boundary records exist (seeded by QA runner SQL with exact CreatedAtUtc timestamps,
      // including V05-PIVOT at 2026-12-16T00:30:00Z!)
      // 1. Set sysadmin locale prefs -> Asia/Shanghai + zh-CN -> verify 2026-12-16T00:30:00Z renders as 2026-12-16 08:30:00
      await page.goto('/profile');
      const tzSelect = page.locator('.ant-form-item', { hasText: /显示时区|Display Timezone/i }).locator('.ant-select');
      await tzSelect.click();
      await page.locator('.ant-select-item-option').filter({ hasText: /^Asia\/Shanghai/ }).click();
      const saveShResp = page.waitForResponse(
        (r) => r.request().method() === 'PATCH' && r.url().endsWith('/me/preferences/locale'),
      );
      await page.getByRole('button', { name: /保存语言与时间|Save Language/i }).click();
      expect((await saveShResp).ok()).toBeTruthy();
      await expect(page.getByText(/Asia\/Shanghai.*2026-12-15 00:30:00/)).toBeVisible();

      // Visit Positions filtered to local Shanghai date 2026-12-16 -> UTC [2026-12-15T16:00:00Z, 2026-12-16T16:00:00Z)
      await page.goto('/organization/positions?keyword=V05-&startDate=2026-12-16&endDate=2026-12-16');
      const pivotRowSh = page.getByRole('row').filter({ hasText: 'V05-PIVOT' });
      await expect(pivotRowSh).toBeVisible({ timeout: 15_000 });
      await expect(pivotRowSh).toContainText('2026-12-16 08:30:00');
      await expect(page.getByRole('row').filter({ hasText: 'V05-SH-IN' })).toBeVisible();
      await expect(page.getByRole('row').filter({ hasText: 'V05-SH-BEFORE' })).toHaveCount(0);
      await expect(page.getByRole('row').filter({ hasText: 'V05-SH-EXCL' })).toHaveCount(0);

      // Export real CSV under Shanghai filter & parse exact exported position codes
      await page.getByRole('button', { name: /导出 CSV|Export CSV/i }).click();
      await page.getByText(/全部筛选结果|All Filtered/i).click();
      const dlSh = page.waitForEvent('download');
      await page.getByRole('dialog').getByRole('button', { name: /下载结果|Download Result/i }).click({ timeout: 30_000 });
      const shPath = info.outputPath('v05-shanghai.csv');
      await (await dlSh).saveAs(shPath);
      const shCodes = (await parseCsvRows(shPath)).slice(1).map((r) => r[0]).sort();
      expect(shCodes).toEqual(['V05-LA-EXCL', 'V05-LA-IN', 'V05-PIVOT', 'V05-SH-IN']);
      await page.getByRole('dialog').locator('.ant-modal-close').click();

      // 2. Switch app timezone to America/Los_Angeles (still in UTC browser!) & verify persistence across reload
      await page.goto('/profile');
      await tzSelect.click();
      await page.locator('.ant-select-item-option').filter({ hasText: /^America\/Los_Angeles/ }).click();
      const saveLaResp = page.waitForResponse(
        (r) => r.request().method() === 'PATCH' && r.url().endsWith('/me/preferences/locale'),
      );
      await page.getByRole('button', { name: /保存语言与时间|Save Language/i }).click();
      expect((await saveLaResp).ok()).toBeTruthy();
      await page.reload();
      await expect(tzSelect).toContainText('America/Los_Angeles');

      // Same UTC record 2026-12-16T00:30:00Z now renders as 2026-12-15 16:30:00 and falls into LA local 2026-12-15!
      await page.goto('/organization/positions?keyword=V05-&startDate=2026-12-15&endDate=2026-12-15');
      const pivotRowLa = page.getByRole('row').filter({ hasText: 'V05-PIVOT' });
      await expect(pivotRowLa).toBeVisible({ timeout: 15_000 });
      await expect(pivotRowLa).toContainText('2026-12-15 16:30:00');
      await expect(page.getByRole('row').filter({ hasText: 'V05-SH-BEFORE' })).toBeVisible();
      await expect(page.getByRole('row').filter({ hasText: 'V05-LA-EXCL' })).toHaveCount(0);

      // Export real CSV under Los Angeles local 2026-12-15 -> UTC [2026-12-15T08:00:00Z, 2026-12-16T08:00:00Z)
      await page.getByRole('button', { name: /导出 CSV|Export CSV/i }).click();
      await page.getByText(/全部筛选结果|All Filtered/i).click();
      const dlLa = page.waitForEvent('download');
      await page.getByRole('dialog').getByRole('button', { name: /下载结果|Download Result/i }).click({ timeout: 30_000 });
      const laPath = info.outputPath('v05-los-angeles.csv');
      await (await dlLa).saveAs(laPath);
      const laCodes = (await parseCsvRows(laPath)).slice(1).map((r) => r[0]).sort();
      expect(laCodes).toEqual(['V05-LA-IN', 'V05-PIVOT', 'V05-SH-BEFORE', 'V05-SH-IN']);
      await page.getByRole('dialog').locator('.ant-modal-close').click();
      await page.screenshot({ path: info.outputPath('v05-la-positions.png') });

      // 3. Switch zh-CN -> en-US while active URL filters stay preserved; verify English UI across core + S3 pages
      await page.getByTestId('header-locale-btn').click();
      await page.getByRole('menuitem', { name: /English/i }).click();
      await expect(page.locator('html')).toHaveAttribute('lang', 'en-US');
      await expect(page).toHaveURL(/keyword=V05-/);
      await expect(page).toHaveURL(/startDate=2026-12-15/);
      await expect(page.getByRole('heading', { name: 'Positions' })).toBeVisible();

      await page.goto('/operations/schedules');
      await expect(page.getByRole('heading', { name: /Scheduled Jobs|Schedules/i })).toBeVisible();
      await page.goto('/system/modules');
      await expect(page.getByRole('heading', { name: /Module Management|Modules/i })).toBeVisible();
      await page.screenshot({ path: info.outputPath('v05-en-us-modules.png') });

      // Switch back to zh-CN + reset locale prefs to follow system
      await page.getByTestId('header-locale-btn').click();
      await page.getByRole('menuitem', { name: /简体中文/ }).click();
      await expect(page.locator('html')).toHaveAttribute('lang', 'zh-CN');
    } finally {
      try {
        const csrf = await apiLogin(apiCtx, 'sysadmin');
        const prefs = (await (await apiCtx.get(`${BASE_URL}/api/v1/me/preferences`)).json()) as {
          locale: { rowVersion: string | null };
        };
        await apiCtx.patch(`${BASE_URL}/api/v1/me/preferences/locale`, {
          headers: { 'X-CSRF-TOKEN': csrf },
          data: { rowVersion: prefs.locale.rowVersion, resetToDefault: true },
        });
      } catch {
        // best-effort cleanup
      }
      await apiCtx.dispose();
      await utcCtx.close();
    }
  });

  test('V06: Framework-only low-priv workbench, zero example APIs, search/favorites/tabs/cards/error isolation, narrow+keyboard, A->B->A, real custom-home fallback', async ({
    browser,
    playwright,
  }, info) => {
    test.setTimeout(120_000);
    const ctx = await browser.newContext();
    const page = await ctx.newPage();
    const adminApi = await playwright.request.newContext();
    const requestedUrls: string[] = [];
    page.on('request', (req) => requestedUrls.push(req.url()));

    try {
      // 1. Login as low-privilege emp.a & verify zero example API requests in Framework edition
      await uiLogin(page, 'emp.a');
      await expect(page).toHaveURL('/');
      await expect(page.getByTestId('dashboard-favorites-card')).toBeVisible();
      await expect(page.getByTestId('dashboard-card-recent-jobs').first()).toBeVisible();
      await expect(page.getByTestId('workbench-tabbar')).toBeVisible();
      await expect(page.getByTestId('workbench-tab-/')).toBeVisible();

      if (EDITION === 'framework') {
        const forbidden = requestedUrls.filter(
          (u) =>
            u.includes('/api/v1/expenses') ||
            u.includes('/api/v1/assets') ||
            u.includes('/api/v1/dashboard/summary'),
        );
        expect(forbidden).toEqual([]);
      }

      // 2. Menu search via keyboard shortcut + star favorite + navigate via Enter -> desktop tab opens
      await page.keyboard.press('Control+k');
      await expect(page.getByTestId('menu-search-modal')).toBeVisible();
      await page.getByTestId('menu-search-input').fill('任务');
      await page.getByTestId('menu-search-fav-menu.jobs').click();
      await page.getByTestId('menu-search-input').press('Enter');
      await expect(page).toHaveURL('/jobs');
      await expect(page.getByTestId('workbench-tab-/jobs')).toBeVisible();

      // Open a 3rd tab (/files) via SPA sidebar navigation, test fullscreen toggle & close others
      await page.getByRole('link', { name: /我的文件/ }).click();
      await expect(page).toHaveURL('/files');
      await expect(page.getByTestId('workbench-tab-/files')).toBeVisible();
      await page.getByTestId('workbench-tab-fullscreen').click();
      await expect(page.locator('[data-fullscreen="true"]')).toBeVisible();
      await page.keyboard.press('Escape');
      await expect(page.locator('[data-fullscreen="true"]')).toHaveCount(0);

      // Verify close-others closes /jobs while keeping pinned / and active /files
      await page.getByTestId('workbench-tab-more').click();
      await page.getByRole('menuitem', { name: /关闭其他|Close Others/i }).click();
      await expect(page.getByTestId('workbench-tab-/jobs')).toHaveCount(0);
      await expect(page.getByTestId('workbench-tab-/')).toBeVisible();
      await expect(page.getByTestId('workbench-tab-/files')).toBeVisible();

      // Navigate back home -> verify favorite persisted on dashboard card
      await page.getByTestId('workbench-tab-/').click();
      await expect(page.getByTestId('dashboard-favorite-link-menu.jobs')).toBeVisible();

      // 3. Targeted single-card error isolation (only /me/announcements/recent fails -> other cards stay healthy, retry recovers)
      let failAnnouncementsCard = true;
      await page.route('**/api/v1/me/announcements/recent*', async (route) => {
        if (failAnnouncementsCard) {
          await route.fulfill({
            status: 500,
            contentType: 'application/problem+json',
            json: { title: '公告卡片模拟故障', status: 500 },
          });
          return;
        }
        await route.continue();
      });
      await page.reload();
      await expect(page.getByTestId('dashboard-card-recent-announcements-error')).toBeVisible();
      await expect(page.getByTestId('dashboard-card-recent-jobs').first()).toBeVisible();
      failAnnouncementsCard = false;
      await page.getByTestId('dashboard-card-recent-announcements-retry').click();
      await expect(page.getByTestId('dashboard-card-recent-announcements-error')).toHaveCount(0);
      await page.unroute('**/api/v1/me/announcements/recent*');

      // 4. Narrow viewport (390x844): desktop tabbar hides cleanly & page remains operable
      await page.setViewportSize({ width: 390, height: 844 });
      await expect(page.getByTestId('workbench-tabbar')).toHaveCount(0);
      await expect(page.getByTestId('dashboard-favorites-card')).toBeVisible();
      await page.setViewportSize({ width: 1280, height: 800 });

      // 5. Set custom default home to /files for emp.a -> then disable `files` module via real backend API -> real fallback to `/`!
      await page.goto('/profile');
      await page.locator('.ant-form-item', { hasText: '登录后默认进入' }).locator('.ant-select').click();
      await page.locator('.ant-select-item-option', { hasText: '(/files)' }).click();
      const saveHomeResp = page.waitForResponse(
        (r) => r.request().method() === 'PATCH' && r.url().endsWith('/me/preferences/home'),
      );
      await page.getByRole('button', { name: '保存首页偏好' }).click();
      expect((await saveHomeResp).ok()).toBeTruthy();

      // 6. Same-context account switch A -> B -> A WITHOUT clearing storage/cookies!
      await uiLogout(page);
      await uiLogin(page, 'emp.b');
      await expect(page).toHaveURL('/');
      // emp.b MUST NOT see emp.a's favorite or open tabs
      await expect(page.getByTestId('dashboard-favorite-link-menu.jobs')).toHaveCount(0);
      await expect(page.getByTestId('workbench-tab-/files')).toHaveCount(0);
      await expect(page.getByTestId('workbench-tab-/profile')).toHaveCount(0);

      // Disable transfers then files via real backend API while emp.a's custom home is /files
      const adminCsrf = await apiLogin(adminApi, 'sysadmin');
      const toggleModule = async (key: string, targetState: 'Enabled' | 'Disabled') => {
        const prev = (await (
          await adminApi.post(`${BASE_URL}/api/v1/modules/${key}/preview`, {
            headers: { 'X-CSRF-TOKEN': adminCsrf },
            data: { targetState },
          })
        ).json()) as { rowVersion: string; canExecute: boolean };
        expect(prev.canExecute).toBe(true);
        const put = await adminApi.put(`${BASE_URL}/api/v1/modules/${key}/state`, {
          headers: { 'X-CSRF-TOKEN': adminCsrf },
          data: { targetState, rowVersion: prev.rowVersion, reason: `V06 test ${targetState}` },
        });
        expect(put.ok()).toBeTruthy();
      };

      await toggleModule('transfers', 'Disabled');
      await toggleModule('files', 'Disabled');
      try {
        await uiLogout(page);
        await uiLogin(page, 'emp.a');
        // Real custom home fallback after module disable -> lands on / with clear reason notice (no loop)
        await expect(page).toHaveURL('/');
        await expect(
          page.getByText(
            /默认首页所属模块已停用|默认首页已不可用或无访问权限|module for your custom home page is disabled|custom home page is unavailable/i,
          ),
        ).toBeVisible({
          timeout: 15_000,
        });
        // emp.a's own favorite for /jobs is restored cleanly!
        await expect(page.getByTestId('dashboard-favorite-link-menu.jobs')).toBeVisible();
        await page.screenshot({ path: info.outputPath('v06-custom-home-fallback.png') });
      } finally {
        await toggleModule('files', 'Enabled');
        await toggleModule('transfers', 'Enabled');
      }
    } finally {
      // Cleanup emp.a home prefs
      try {
        const empApi = await playwright.request.newContext();
        const empCsrf = await apiLogin(empApi, 'emp.a');
        const prefs = (await (await empApi.get(`${BASE_URL}/api/v1/me/preferences`)).json()) as {
          home: { rowVersion: string | null };
        };
        await empApi.patch(`${BASE_URL}/api/v1/me/preferences/home`, {
          headers: { 'X-CSRF-TOKEN': empCsrf },
          data: { rowVersion: prefs.home.rowVersion, resetToDefault: true },
        });
        await empApi.dispose();
      } catch {
        // best-effort
      }
      await adminApi.dispose();
      await ctx.close();
    }
  });

  test('V07: Runtime module management preview (hard dep block) -> disable -> nav vanishes -> deep-link & API blocked -> re-enable (schedules stay paused)', async ({
    browser,
    playwright,
  }, info) => {
    test.setTimeout(120_000);
    const ctx = await browser.newContext();
    const page = await ctx.newPage();
    const apiCtx = await playwright.request.newContext();

    try {
      await uiLogin(page, 'sysadmin');
      await page.goto('/system/modules');
      await expect(page.getByTestId('modules-page')).toBeVisible();

      // 1. Core required module is readonly (no disable button)
      await expect(page.getByTestId('module-readonly-system')).toBeVisible();

      // 2. Hard dependency block in preview: disabling `files` while `transfers` is enabled MUST show blocker & disable confirm
      await page.getByTestId('module-disable-files').click();
      await expect(page.getByTestId('module-preview-modal')).toBeVisible();
      await expect(page.getByTestId('module-preview-blockers')).toBeVisible();
      await expect(page.getByTestId('module-preview-blockers')).toContainText(/transfers/);
      await expect(page.getByTestId('module-preview-confirm-btn')).toBeDisabled();
      await page.screenshot({ path: info.outputPath('v07-hard-dep-block.png') });
      await page.getByRole('dialog').locator('.ant-modal-close').click();

      // 3. Create an Active schedule on `schedules` (using `jobs.file_cleanup`) so we prove disable pauses it & re-enable does NOT auto-resume!
      const csrf = await apiLogin(apiCtx, 'sysadmin');
      const schedName = `V07-KeepPaused-${Date.now().toString().slice(-5)}`;
      const createSchedRes = await apiCtx.post(`${BASE_URL}/api/v1/schedules`, {
        headers: { 'X-CSRF-TOKEN': csrf },
        data: {
          name: schedName,
          jobType: 'jobs.file_cleanup',
          payloadVersion: 1,
          payloadJson: '{}',
          scheduleKind: 'Cron',
          cronExpression: '0 3 * * *',
          timezone: 'Asia/Shanghai',
          overlapPolicy: 'Skip',
          misfirePolicy: 'Skip',
        },
      });
      expect(createSchedRes.status()).toBe(201);
      const createdSched = (await createSchedRes.json()) as { id: string };

      // 4. Disable `announcements` module through UI preview -> confirm -> verify nav disappears, deep-link blocked, API 403 MODULE_DISABLED
      await page.getByTestId('module-disable-announcements').click();
      await expect(page.getByTestId('module-preview-modal')).toBeVisible();
      await expect(page.getByTestId('module-preview-confirm-btn')).toBeEnabled();
      await page.getByTestId('module-reason-input').fill('V07 E2E disable announcements verification');
      const disableResp = page.waitForResponse(
        (r) => r.url().endsWith('/api/v1/modules/announcements/state') && r.request().method() === 'PUT',
      );
      await page.getByTestId('module-preview-confirm-btn').click();
      expect((await disableResp).status()).toBe(200);
      await expect(page.getByTestId('module-status-announcements')).toContainText(/已停用|Disabled/i);

      // Workbench cards for announcements vanish immediately!
      await page.goto('/');
      await expect(page.getByTestId('dashboard-card-recent-announcements')).toHaveCount(0);
      await expect(page.getByTestId('dashboard-card-pending-ack')).toHaveCount(0);

      // Direct deep-link to disabled module shows explicit ModuleDisabledPage
      await page.goto('/system/announcements');
      await expect(page.getByTestId('module-disabled-page')).toBeVisible();
      await page.screenshot({ path: info.outputPath('v07-disabled-deeplink.png') });

      // Direct API call returns 403 MODULE_DISABLED
      const blockedApi = await apiCtx.get(`${BASE_URL}/api/v1/announcements`);
      expect(blockedApi.status()).toBe(403);
      const blockedBody = (await blockedApi.json()) as { code?: string };
      expect(blockedBody.code).toBe('MODULE_DISABLED');

      // 5. Disable & re-enable `schedules` to verify preview counts active schedules & previously Active schedule stays Paused on re-enable
      await page.goto('/system/modules');
      await page.getByTestId('module-disable-schedules').click();
      await expect(page.getByTestId('module-preview-modal')).toBeVisible();
      await expect(page.getByTestId('module-preview-modal')).toContainText(/活跃定时计划|active schedule/i);
      await page.getByTestId('module-reason-input').fill('V07 pause schedules check');
      await page.getByTestId('module-preview-confirm-btn').click();
      await expect(page.getByTestId('module-status-schedules')).toContainText(/已停用|Disabled/i);

      await page.getByTestId('module-enable-schedules').click();
      await page.getByTestId('module-reason-input').fill('V07 re-enable schedules check');
      await page.getByTestId('module-preview-confirm-btn').click();
      await expect(page.getByTestId('module-status-schedules')).toContainText(/已启用|Enabled/i);

      const schedAfter = (await (
        await apiCtx.get(`${BASE_URL}/api/v1/schedules/${createdSched.id}`)
      ).json()) as { status: string; pauseReason: string | null };
      expect(schedAfter.status).toBe('Paused');
      expect(schedAfter.pauseReason).toBe('MODULE_DISABLED');

      // 6. Re-enable `announcements` -> nav, deep-link, and historical data return cleanly
      await page.getByTestId('module-enable-announcements').click();
      await page.getByTestId('module-reason-input').fill('V07 E2E re-enable announcements');
      await page.getByTestId('module-preview-confirm-btn').click();
      await expect(page.getByTestId('module-status-announcements')).toContainText(/已启用|Enabled/i);

      await page.goto('/system/announcements');
      await expect(page.getByTestId('announcements-page')).toBeVisible();
    } finally {
      // Ensure announcements & schedules are always left Enabled
      try {
        const csrf = await apiLogin(apiCtx, 'sysadmin');
        const list = (await (await apiCtx.get(`${BASE_URL}/api/v1/modules`)).json()) as {
          key: string;
          status: string;
        }[];
        for (const key of ['files', 'transfers', 'schedules', 'announcements']) {
          const item = list.find((m) => m.key === key);
          if (item && item.status !== 'Enabled') {
            const prev = (await (
              await apiCtx.post(`${BASE_URL}/api/v1/modules/${key}/preview`, {
                headers: { 'X-CSRF-TOKEN': csrf },
                data: { targetState: 'Enabled' },
              })
            ).json()) as { rowVersion: string };
            await apiCtx.put(`${BASE_URL}/api/v1/modules/${key}/state`, {
              headers: { 'X-CSRF-TOKEN': csrf },
              data: { targetState: 'Enabled', rowVersion: prev.rowVersion, reason: 'V07 cleanup' },
            });
          }
        }
      } catch {
        // best-effort
      }
      await apiCtx.dispose();
      await ctx.close();
    }
  });
});
