import { expect, type Locator, type Page } from '@playwright/test';
import { test } from '../fixtures/contexts';

const SEED_PASSWORD = process.env.E2E_SEED_PASSWORD ?? 'DevSeed!2026';
const EDITION = process.env.E2E_EDITION ?? 'full';

// Minimal valid 1x1 PNG buffer
const TINY_PNG = Buffer.from(
  'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+X2dIAAAAASUVORK5CYII=',
  'base64',
);

async function login(page: Page, userName: string, target = '/', entry = '/login'): Promise<void> {
  await page.goto(entry);
  await page.getByPlaceholder('请输入用户名').fill(userName);
  await page.getByPlaceholder('请输入密码').fill(SEED_PASSWORD);
  const loginResponse = page.waitForResponse(res => res.request().method() === 'POST'
    && res.url().endsWith('/api/v1/auth/login'));
  await page.getByRole('button', { name: /登\s*录/ }).click();
  expect((await loginResponse).ok()).toBeTruthy();
  await expect(page).toHaveURL(target);
  if (target === '/') await expect(page.getByRole('heading', { name: /欢迎回来/ })).toBeVisible();
}

async function logout(page: Page): Promise<void> {
  await page.getByRole('button', { name: '账户菜单' }).click();
  await page.getByRole('menuitem', { name: '退出登录' }).click();
  await expect(page).toHaveURL('/login');
}

test.describe('F01 个人中心与 S0 通用工作台端到端回归', () => {
  test('F07-A: 首页无示例耦合验证与个人中心入口可达', async ({ page }) => {
    const requestedUrls: string[] = [];
    page.on('request', (req) => requestedUrls.push(req.url()));

    await login(page, 'sysadmin');

    if (EDITION === 'framework') {
      expect(requestedUrls.some((u) => u.includes('/api/v1/expenses') || u.includes('/api/v1/assets') || u.includes('/api/v1/dashboard/summary'))).toBe(false);
    }

    await page.getByRole('button', { name: '账户菜单' }).click();
    await page.getByRole('menuitem', { name: '个人中心' }).click();
    await expect(page).toHaveURL('/profile');
    await expect(page.getByRole('heading', { name: '个人中心' })).toBeVisible();
    await expect(page.getByText('sysadmin@example.local')).toBeVisible();
  });

  test('F01-A & F01-B: 暗色主题跨设备持久化、同浏览器切号隔离、改时区不改主题且恢复跟随系统', async ({ contexts }) => {
    test.setTimeout(120_000);
    const ctx1 = await contexts.newBrowserContext();
    const page1 = await ctx1.newPage();
    let resetDone = false;

    try {
      await login(page1, 'emp.a');
      await page1.goto('/profile');
      await expect(page1.getByRole('heading', { name: '个人中心' })).toBeVisible();

      // 1. Switch theme to realDark in appearance group and save
      const themeSelect = page1.locator('.ant-form-item', { hasText: '主题模式' }).locator('.ant-select');
      await themeSelect.click();
      await page1.locator('.ant-select-item-option', { hasText: '暗色主题' }).click();
      await page1.getByRole('button', { name: '保存外观偏好' }).click();
      await expect(page1.locator('html')).toHaveAttribute('data-nav-theme', 'realDark');

      // 2. Change timezone only in locale group -> dark theme stays intact (F01-B)
      const tzSelect = page1.locator('.ant-form-item', { hasText: '显示时区' }).locator('.ant-select');
      await tzSelect.click();
      await page1.locator('.ant-select-item-option', { hasText: 'America/New_York' }).click();
      await page1.getByRole('button', { name: '保存语言与时间' }).click();
      await expect(page1.locator('html')).toHaveAttribute('data-nav-theme', 'realDark');
      await expect(page1.getByText(/America\/New_York.*2026-12-14 11:30:00/)).toBeVisible();

      // 3. Second browser context ("Device 2") logs in as emp.a -> dark theme & timezone restored (F01-A)
      const ctx2 = await contexts.newBrowserContext();
      const page2 = await ctx2.newPage();
      await login(page2, 'emp.a');
      await expect(page2.locator('html')).toHaveAttribute('data-nav-theme', 'realDark');

      // 4. Same browser switches emp.a -> emp.b -> emp.a (no leakage to emp.b, emp.a restores dark theme)
      await logout(page1);

      await login(page1, 'emp.b');
      await expect(page1.locator('html')).toHaveAttribute('data-nav-theme', 'light');

      await logout(page1);

      await login(page1, 'emp.a');
      await expect(page1.locator('html')).toHaveAttribute('data-nav-theme', 'realDark');

      // 5. Reset both appearance and locale back to follow-system to leave clean state
      await page1.goto('/profile');
      const resetButtons = page1.getByRole('button', { name: '恢复跟随系统' });
      await resetButtons.nth(0).click();
      await expect(page1.locator('html')).toHaveAttribute('data-nav-theme', 'light');
      await resetButtons.nth(1).click();
      await expect(page1.getByText(/Asia\/Shanghai.*2026-12-15 00:30:00/)).toBeVisible();
      resetDone = true;
    } finally {
      if (!resetDone) {
        await ctx1.clearCookies();
        await login(page1, 'emp.a', '/profile', '/profile');
        const resetButtons = page1.getByRole('button', { name: '恢复跟随系统' });
        await resetButtons.nth(0).click();
        await resetButtons.nth(1).click();
      }
    }
  });

  test('默认首页按账号生效，深链接优先，关闭提醒后仍能手动查看通知', async ({ page }) => {
    const unread: string[] = [];
    page.on('request', req => {
      if (req.url().endsWith('/notifications/unread-count')) unread.push(req.url());
    });
    test.setTimeout(120_000);
    await login(page, 'emp.b', '/profile', '/profile');
    const save = async (group: string, button: Locator) => {
      const response = page.waitForResponse(res => res.request().method() === 'PATCH'
        && res.url().endsWith(`/me/preferences/${group}`));
      await button.click();
      expect((await response).ok()).toBeTruthy();
    };
    try {
      await page.locator('.ant-form-item', { hasText: '登录后默认进入' }).locator('.ant-select').click();
      await page.locator('.ant-select-item-option', { hasText: '任务中心 (/jobs)' }).click();
      await save('home', page.getByRole('button', { name: '保存首页偏好' }));
      await page.locator('.ant-form-item', { hasText: '站内通知提醒' }).locator('.ant-select').click();
      await page.locator('.ant-select-item-option', { hasText: '关闭' }).click();
      await save('notifications', page.getByRole('button', { name: '保存消息偏好' }));
      await logout(page);
      await login(page, 'emp.a');
      await logout(page);
      unread.length = 0;
      await login(page, 'emp.b', '/jobs');
      const history = page.waitForResponse(res => res.url().includes('/api/v1/notifications?'));
      await page.getByRole('button', { name: '站内通知' }).click();
      expect((await history).ok()).toBeTruthy();
      expect(unread).toHaveLength(0);
    } finally {
      await page.context().clearCookies();
      await login(page, 'emp.b', '/profile?from=link', '/profile?from=link');
      const resets = page.getByRole('button', { name: /恢复默认$/ });
      await save('home', resets.first());
      await save('notifications', resets.last());
    }
    await expect.poll(() => unread.length).toBeGreaterThan(0);
    await logout(page);
    await login(page, 'emp.b');
  });

  test('不可用的个人首页回到工作台并提示原因', async ({ page }) => {
    await page.route('**/api/v1/me/preferences', async route => {
      const response = await route.fetch();
      const prefs = await response.json();
      prefs.home.effective.defaultHomePath = '/removed';
      await route.fulfill({ response, json: prefs });
    });
    await login(page, 'emp.a');
    await expect(page.getByText('默认首页已不可用或无访问权限，已返回工作台')).toBeVisible();
  });

  test('F01-C: 头像暂存取消保留旧态、保存生效与恢复首字头像', async ({ page }) => {
    await login(page, 'emp.b');
    await page.goto('/profile');
    await expect(page.getByRole('heading', { name: '个人中心' })).toBeVisible();

    // 1. Stage avatar then cancel -> does not persist
    await page.locator('input[aria-label="上传头像图片"]').setInputFiles({
      name: 'cancel-avatar.png',
      mimeType: 'image/png',
      buffer: TINY_PNG,
    });
    await expect(page.getByRole('button', { name: '保存头像' })).toBeVisible();
    await page.getByRole('button', { name: '取消' }).click();
    await expect(page.getByRole('button', { name: '保存头像' })).toHaveCount(0);

    // 2. Stage avatar then save -> persisted & rendered with /api/v1/files/.../preview
    await page.locator('input[aria-label="上传头像图片"]').setInputFiles({
      name: 'saved-avatar.png',
      mimeType: 'image/png',
      buffer: TINY_PNG,
    });
    await page.getByRole('button', { name: '保存头像' }).click();
    await expect(page.getByRole('button', { name: '恢复首字头像' })).toBeVisible();

    // Reload page -> avatar still rendered
    await page.reload();
    await expect(page.locator('img[alt="当前头像"]')).toBeVisible();

    // 3. Remove avatar -> falls back to initials
    await page.getByRole('button', { name: '恢复首字头像' }).click();
    await expect(page.getByRole('button', { name: '恢复首字头像' })).toHaveCount(0);
  });
});
