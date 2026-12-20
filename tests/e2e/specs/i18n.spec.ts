import { expect, type Locator, type Page } from '@playwright/test';
import { edition, full, routes, test } from '../fixtures/i18n';

const han = /\p{Script=Han}/u;
const english = /[a-z]{3}/i;
const untranslated = /\b(?:common|shell|dashboard|profile|organization|permissions|system|modules|schedules|notifications|audit|errors|expenses|assets|files|jobs)\.\w+|\{\w+\}|\bundefined\b/;

async function switchLocale(page: Page, locale: 'en-US' | 'zh-CN', behindDrawer = false) {
  const url = page.url();
  const button = page.getByTestId('header-locale-btn');
  // The drawer mask blocks pointer input. Exercise the same React handlers without dismissing the form.
  if (behindDrawer) await button.dispatchEvent('click');
  else await button.click();
  const item = page.getByRole('menuitem', { name: new RegExp(locale) });
  if (behindDrawer) await item.dispatchEvent('click');
  else await item.click();
  await expect(page.locator('html')).toHaveAttribute('lang', locale);
  await expect(page).toHaveURL(url);
}

async function expectEnglish(surface: Locator, preserved: readonly string[] = []) {
  await expect(surface).toBeVisible();
  await expect.poll(async () => {
    const text = await surface.innerText();
    return preserved.reduce((ui, value) => ui.replaceAll(value, ''), text)
      .split('\n').filter((line) => han.test(line) || untranslated.test(line));
  }, { message: `Untranslated text in ${surface}` }).toEqual([]);
  await expect(surface).toContainText(english, { useInnerText: true });
  await expect(surface.getByPlaceholder(han).filter({ visible: true })).toHaveCount(0);
}

// Each route must render its own business data, independently of the shell, tab and breadcrumb titles.
const content: Record<(typeof routes)[number][1], readonly string[]> = {
  dashboard: ['冬季调休安排', '海棠研发部', '林晓岚'],
  profile: ['测试工程师', '林晓岚', '海棠研发部'],
  notifications: ['冬季调休安排', '月末归档', '计划任务「旧报表」已过期未执行', '保留原始通知', ...(full ? ['顾南乔'] : [])],
  jobs: ['岗位导出'],
  files: ['差旅凭证.pdf'],
  departments: ['海棠研发部'],
  positions: ['质量专员', '海棠研发部'],
  users: ['陈小满', '海棠研发部', '质量专员'],
  roles: ['华东复核员'],
  menus: ['部门专属入口'],
  dictionaries: ['华东片区', '业务片区'],
  settings: ['DefaultTimezone', 'Asia/Shanghai'],
  announcements: ['冬季调休安排', '年会通知'],
  modules: ['部门扩容', '方清'],
  schedules: ['周五岗位汇总', '岗位导出', 'Asia/Shanghai'],
  audit: ['邵一凡', 'audit-ok'],
  expenses: ['高铁差旅报销', '原研发一部', '林晓岚', '328.50'],
  'expenses.pending': ['会务材料采购', '原研发一部', '顾南乔', '328.50'],
  'expenses.detail': ['保留历史说明', '高铁差旅报销', '原研发一部', '林晓岚', '328.50'],
  assets: ['研发工作站', '办公设备'],
};

test.describe(`i18n ${edition}`, () => {
  for (const [path, key] of routes) {
    test(`${path} 保留业务数据并双向切换语言`, async ({ page }) => {
      const target = path.replace(':id', 'draft-01');
      await page.goto(target);
      await expect(page).toHaveURL(target);
      const view = page.getByTestId('pro-page-container');
      const heading = view.locator('h1');
      const values = content[key];
      const ready = view.getByText(values[0]).first();
      await expect(ready).toBeVisible({ timeout: 15000 });
      await expect(heading).toBeVisible();
      await expect(heading).toContainText(han);
      const original = await heading.innerText();
      const errors = page.locator('.ant-alert-error:visible, .ant-result-error:visible, .ant-message-error:visible');
      await expect(errors).toHaveCount(0);
      if (key === 'dashboard') {
        await expect(view.locator('a[href="/jobs?jobId=job-0"]')).toContainText(han);
        if (full) await expect(view.locator('.dashboard-highlight-card')).toContainText('657.00');
        else await expect(view.locator('a[href^="/expenses"], a[href^="/assets"]')).toHaveCount(0);
      }
      if (key === 'jobs') await expect(view.locator('tr[data-row-key]')).toHaveCount(full ? 3 : 1);
      if (key === 'files') await expect(view.getByRole('row').filter({ hasText: values[0] })).toContainText('通用文件');
      if (key === 'modules') await expect(view.getByTestId('module-status-files')).toContainText(han);
      const scheduleLabel = view.getByRole('row').filter({ hasText: '周五岗位汇总' });
      if (key === 'schedules') await expect(scheduleLabel).toContainText(han);

      await switchLocale(page, 'en-US');
      await expect(heading).toContainText(english);
      await expect(heading).not.toHaveText(original);
      if (key !== 'jobs') await expect(ready).toBeVisible();
      const localizedValues = key === 'jobs' ? [] : values;
      for (const value of localizedValues) await expect(view).toContainText(value, { useInnerText: true });
      const preserved = localizedValues.filter((value) => han.test(value));
      if (key === 'profile' || key === 'dashboard') preserved.push('林');
      await expectEnglish(view, preserved);
      await expect(errors).toHaveCount(0);
      if (key === 'dashboard') {
        await expect(view.locator('a[href="/jobs?jobId=job-0"]')).toContainText(/export|position/i);
        if (full) await expect(view.locator('.dashboard-highlight-card')).toContainText('657.00');
      }
      if (key === 'jobs') {
        await expect(view.locator('tr[data-row-key="job-0"]')).toContainText(/position export/i);
        if (full) {
          await expect(view.locator('tr[data-row-key="job-1"]')).toContainText(/import/i);
          await expect(view.locator('tr[data-row-key="job-2"]')).toContainText(/export/i);
        }
      }
      if (key === 'modules') {
        await expect(view.getByTestId('module-status-files')).toContainText(english);
        await expect(view.locator('tr[data-row-key="files"] strong')).toContainText(/file|storage/i);
      }
      if (key === 'schedules') await expect(scheduleLabel).toContainText('positions.weekly-export');
      if (key === 'settings') {
        await expect(view.getByTestId('settings-tab-regional')).toContainText(english);
        await expect(view.locator('.ant-form-item-extra')).toContainText('IANA');
      }
      if (key === 'notifications') {
        const titles = view.locator('.notification-list .ant-typography');
        await expect(titles.filter({ hasText: '月末归档' })).toContainText(/expir|miss/i);
        if (full) await expect(titles.filter({ hasText: '顾南乔' })).toContainText(/328\.50/);
      }
      if (key === 'expenses' || key === 'expenses.pending') {
        await expect(view.locator('tr[data-row-key] .ant-tag')).toContainText(key === 'expenses' ? /draft/i : /pend|await/i);
      }

      await switchLocale(page, 'zh-CN');
      await expect(heading).toHaveText(original);
      await expect(ready).toBeVisible();
      if (key === 'schedules') await expect(scheduleLabel).toContainText(han);
      if (key === 'modules') await expect(view.getByTestId('module-status-files')).toContainText(han);
      if (key === 'settings') await expect(view.getByTestId('settings-tab-regional')).toContainText(han);
      for (const value of values) await expect(view).toContainText(value, { useInnerText: true });
      await expect(errors).toHaveCount(0);
    });
  }
});

test('用户筛选、勾选和新建抽屉在切换语言时保留输入', async ({ page }) => {
  const query = new URLSearchParams({ keyword: '小满', isActive: 'true', pageSize: '10' });
  const users = page.waitForRequest((request) => {
    const url = new URL(request.url());
    return url.pathname === '/api/v1/users' && [...query].every(([key, value]) => url.searchParams.get(key) === value);
  });
  await page.goto(`/organization/users?${query}`);
  await users;
  const row = page.getByRole('row').filter({ hasText: '陈小满' });
  const checkbox = row.getByRole('checkbox');
  const keyword = page.getByRole('textbox', { name: /关键字|Keyword/ });
  await expect(keyword).toHaveValue('小满');
  await checkbox.check();
  await switchLocale(page, 'en-US');
  await expect(checkbox).toBeChecked();
  await expect(keyword).toHaveValue('小满');
  await page.locator('button.ant-btn-primary:has(.anticon-plus)').click();
  const drawer = page.getByRole('dialog');
  const name = drawer.locator('input[id="displayName"]');
  await expect(name).toBeVisible();
  await name.fill('未保存姓名');
  await drawer.locator('button.ant-btn-primary').click();
  await expect(drawer.locator('.ant-form-item-explain-error').first()).toContainText(english);
  await expectEnglish(drawer);
  await switchLocale(page, 'zh-CN', true);
  await expect(drawer.locator('.ant-drawer-title')).toContainText(han);
  await expect(name).toHaveValue('未保存姓名');
  await expect(keyword).toHaveValue('小满');
  await expect(checkbox).toBeChecked();
});

for (const [path, field] of [
  ['/organization/departments', 'code'],
  ...(full ? [['/expenses', 'amount'], ['/assets', 'assetCode']] : []),
]) {
  test(`${path} 新建弹窗使用英文标签和校验提示`, async ({ page }) => {
    await page.goto(path);
    const create = page.locator('button.ant-btn-primary:has(.anticon-plus)');
    await expect(create).toBeVisible();
    await switchLocale(page, 'en-US');
    await create.click();
    const dialog = page.getByRole('dialog');
    await expect(dialog.locator(`input[id="${field}"], input[id$="_${field}"]`)).toBeVisible();
    await dialog.locator('button.ant-btn-primary').click();
    await expect(dialog.locator('.ant-form-item-explain-error').first()).toContainText(english);
    await expectEnglish(dialog);
    if (path === '/expenses') await expect(dialog.locator('.ant-select')).toContainText('CNY');
  });
}

for (const [path, testId] of [
  ['/profile', ''],
  ['/system/settings', 'setting-input-DefaultTimezone'],
  ['/jobs/recurring', 'recurring-timezone-select'],
  ['/system/announcements', 'announcement-schedule-tz'],
]) {
  test(`${path} 时区下拉保留 IANA 标识并翻译说明`, async ({ page }) => {
    await page.goto(path);
    const select = testId ? page.getByTestId(testId) : page.locator('.ant-select:has(input[id="timezone"])');
    if (path === '/jobs/recurring') {
      await expect(page.getByText('周五岗位汇总')).toBeVisible();
      await page.getByTestId('recurring-create-btn').click();
      await expect(select).toContainText('Asia/Shanghai');
    }
    else if (path === '/system/announcements') await expect(page.getByTestId('announcement-preview-btn-draft')).toBeVisible();
    else await expect(select).toContainText(/Asia\/Shanghai.*\p{Script=Han}/u);
    await switchLocale(page, 'en-US', path === '/jobs/recurring');
    if (path === '/jobs/recurring') {
      await expect(page.getByTestId('recurring-template-select')).toContainText('positions.export');
      await expectEnglish(page.getByRole('dialog'), ['岗位导出', '导出岗位清单']);
    }
    if (path === '/system/announcements') {
      await page.getByTestId('announcement-preview-btn-draft').click();
      await page.getByTestId('announcement-publish-mode').locator('label:has(input[value="scheduled"])').click();
      const preview = page.getByTestId('announcement-publish-modal');
      await expect(preview).toContainText('周五下午集合');
      await expectEnglish(preview, ['年会通知', '周五下午集合', '林晓岚']);
    }
    await expect(select).toContainText('Asia/Shanghai');
    await expect(select).not.toContainText(han);
    await select.click();
    const option = page.locator('.ant-select-item-option:visible').filter({ hasText: 'America/New_York' });
    await expect(option).toBeVisible();
    await expect(option).not.toContainText(han);
    await option.click();
    await expect(select).toContainText('America/New_York');
    if (path === '/jobs/recurring') {
      const name = page.getByTestId('recurring-task-name-input');
      await name.fill('未保存计划');
      await switchLocale(page, 'zh-CN', true);
      await expect(name).toHaveValue('未保存计划');
      await expect(select).toContainText('America/New_York');
    }
    if (path === '/system/settings') {
      await page.getByTestId('settings-save-btn').click();
      const diff = page.getByTestId('settings-diff-modal');
      await expect(diff).toContainText('America/New_York');
      await expectEnglish(diff);
      await switchLocale(page, 'zh-CN', true);
      await expect(diff).toContainText('默认显示时区');
      await expect(diff).toContainText('America/New_York');
    }
  });
}

test('批量操作预览切换阻断原因并保持禁止提交', async ({ page }) => {
  await page.route('**/api/v1/users/batches/preview', (route) => route.fulfill({ json: {
    id: 'batch', rows: [{ id: 'employee', name: '陈小满', department: '海棠研发部', position: '质量专员',
      roles: ['Reviewer'], version: '12345678', blocked: 'LAST_SYSTEM_ADMIN_PROTECTED' }],
  } }));
  await page.goto('/organization/users');
  await switchLocale(page, 'en-US');
  await page.getByRole('row').filter({ hasText: '陈小满' }).getByRole('checkbox').check();
  await page.getByRole('button', { name: /Batch Actions/ }).click();
  const dialog = page.getByRole('dialog');
  await dialog.locator('.ant-select').click();
  await page.locator('.ant-select-item-option:visible').filter({ hasText: 'Disable' }).click();
  const confirm = dialog.locator('button.ant-btn-primary');
  await confirm.click();
  await expect(dialog).toContainText('Keep at least one active system administrator.');
  await expectEnglish(dialog, ['陈小满', '海棠研发部', '质量专员']);
  await expect(confirm).toBeDisabled();
  await switchLocale(page, 'zh-CN', true);
  await expect(dialog).toContainText('至少保留一名有效系统管理员');
  await expect(confirm).toBeDisabled();
});

test('参数恢复预览同步切换字段名并保留恢复原因', async ({ page }) => {
  await page.route('**/api/v1/settings/history?*', (route) => route.fulfill({ json: {
    page: 1, pageSize: 20, total: 1, items: [{ id: 'old', group: 'regional', versionNumber: 1,
      values: { DefaultTimezone: 'America/New_York' }, reason: '区域调整', actorName: '林晓岚',
      createdAtUtc: '2026-12-15T08:00:00Z', diff: [] }],
  } }));
  await page.goto('/system/settings');
  await page.getByTestId('settings-history-btn').click();
  await page.getByTestId('settings-restore-btn-old').click();
  const diff = page.getByTestId('settings-restore-diff');
  await expect(diff).toContainText('默认显示时区');
  const reason = page.getByTestId('settings-restore-reason-input');
  await reason.fill('保留恢复原因');
  await switchLocale(page, 'en-US', true);
  await expect(diff).toContainText('Default Time Zone');
  await expect(diff).toContainText('America/New_York');
  await expect(reason).toHaveValue('保留恢复原因');
  await expectEnglish(page.getByTestId('settings-history-drawer'), ['区域调整', '林晓岚']);
});

if (full) {
  test('费用 CSV 中文表头和行错误在切换语言后保留数据', async ({ page }) => {
    await page.goto('/expenses');
    await page.locator('button:has(.anticon-upload)').click();
    const dialog = page.getByRole('dialog');
    await dialog.locator('#expense-import-csv').fill('币种,金额,事由\nXYZ,0,高铁差旅\nCNY,12.30,会议材料');
    const confirm = dialog.locator('button.ant-btn-primary');
    await confirm.click();
    await expect(dialog.locator('tr[data-row-key]')).toHaveCount(2);
    await expect(dialog).toContainText('币种仅支持');
    await switchLocale(page, 'en-US', true);
    await expect(dialog).toContainText('Use CNY, USD, or EUR.');
    await expect(dialog).toContainText('Enter a positive decimal string');
    await expect(dialog).toContainText('高铁差旅');
    await expect(dialog).toContainText('12.30');
    await expectEnglish(dialog, ['高铁差旅', '会议材料']);
    await expect(confirm).toBeDisabled();
  });
}

test('模块预览显示依赖项并且只提示一次计划暂停', async ({ page }) => {
  await page.route('**/api/v1/modules/files/preview', (route) => route.fulfill({ json: {
    moduleKey: 'files', currentState: 'Enabled', targetState: 'Disabled', canExecute: false,
    blockers: ['MODULE_DEPENDENCY_BLOCKED:transfers'], warnings: [], activeScheduleCount: 2,
    inFlightJobCount: 0, willDrain: false, willRequireRestart: false, rowVersion: null,
    affectedMenus: [], affectedPermissions: [], affectedJobTypes: [], affectedCards: [],
  } }));
  await page.goto('/system/modules');
  await switchLocale(page, 'en-US');
  await page.getByTestId('module-disable-files').click();
  const blockers = page.getByTestId('module-preview-blockers');
  await expect(blockers).toContainText('Position Batches (transfers)');
  await expect(page.getByTestId('module-preview-warnings').locator('li')).toHaveCount(1);
  await expectEnglish(page.getByRole('dialog'));
  await expect(page.getByTestId('module-preview-confirm-btn')).toBeDisabled();
  await switchLocale(page, 'zh-CN', true);
  await expect(blockers).toContainText('岗位批处理 (transfers)');
});

test('文件用途筛选与表格同步翻译并还原', async ({ page }) => {
  await page.goto('/files?purpose=general');
  const purpose = page.locator('.ant-form-item').filter({ hasText: /用途|Purpose/ }).locator('.ant-select');
  const label = page.getByRole('row').filter({ hasText: '差旅凭证.pdf' }).locator('.ant-tag').first();
  await expect(label).toHaveText('通用文件');
  await switchLocale(page, 'en-US');
  await expect(label).toHaveText(english);
  await expect(label).not.toHaveText('general');
  await expect(purpose).toContainText('General File');
  await purpose.click();
  const options = page.locator('.ant-select-item-option:visible');
  await expect(options).toHaveCount(2);
  await expect(options).toHaveText([english, english]);
  await expectEnglish(page.locator('.ant-select-dropdown:visible'));
  await page.keyboard.press('Escape');
  await switchLocale(page, 'zh-CN');
  await expect(purpose).toContainText('通用文件');
  await expect(label).toHaveText('通用文件');
});

test('审计范围错误按错误码翻译并保留追踪信息', async ({ page }) => {
  let intercepted = false;
  await page.route(
    (url) => url.pathname === '/api/v1/audit-events',
    async (route) => {
      intercepted = true;
      await route.fulfill({
        status: 400, contentType: 'application/problem+json', json: {
          status: 400, code: 'AUDIT_INVALID_RANGE', detail: '开始时间不能晚于结束时间', traceId: 'range-trace-42',
        },
      });
    },
  );
  await page.goto('/audit');
  await expect.poll(() => intercepted).toBe(true);
  const alert = page.getByTestId('pro-page-container').locator('.ant-alert-error');
  await expect(alert).toContainText(/开始.*结束/, { timeout: 15000 });
  await expect(alert).toContainText('range-trace-42');
  await switchLocale(page, 'en-US');
  await expect(alert).toContainText(/start time.*end time/i, { timeout: 15000 });
  await expect(alert).toContainText('range-trace-42');
  await switchLocale(page, 'zh-CN');
  await expect(alert).toContainText(/开始.*结束/);
  await expect(alert).toContainText('range-trace-42');
});

test('顶部通知翻译系统模板并保留普通公告与历史标题', async ({ page }) => {
  await page.goto('/notifications');
  await expect(page.locator('.notification-list')).toContainText('冬季调休安排');
  const bell = page.locator('button:has(.anticon-bell)');
  const titles = page.locator('.ant-popover:visible .list-title-button');
  const expired = titles.filter({ hasText: '月末归档' });
  await switchLocale(page, 'en-US');
  await bell.click();
  await expectEnglish(expired, ['月末归档']);
  await expect(expired).toContainText(/expir|miss/i);
  await expect(titles.filter({ hasText: '冬季调休安排' })).toHaveText('冬季调休安排');
  await expect(titles.filter({ hasText: '旧报表' })).toHaveText('计划任务「旧报表」已过期未执行');
  await bell.click();
  await switchLocale(page, 'zh-CN');
  await bell.click();
  await expect(expired).toContainText(/过期|错过/);
});
