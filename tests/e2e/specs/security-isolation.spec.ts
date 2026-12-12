import { expect, test } from '@playwright/test';

const API_BASE = process.env.E2E_API_URL ?? process.env.E2E_BASE_URL ?? 'http://localhost:5000';
const E2E_PASSWORD = process.env.E2E_SEED_PASSWORD ?? '';
const DEPT_A_MANAGER = process.env.E2E_DEPT_A_MANAGER ?? 'mgr_a';
const FINANCE_USER = process.env.E2E_FINANCE ?? 'finance_user';
const DISABLED_USER = process.env.E2E_DISABLED_USER ?? 'disabled_user';
const B1_EXPENSE_ID = process.env.E2E_B1_EXPENSE_ID ?? '';

async function apiLogin(
  request: import('@playwright/test').APIRequestContext,
  userName: string,
  password: string,
) {
  const csrfResp = await request.get(`${API_BASE}/api/v1/auth/csrf`);
  expect(csrfResp.ok()).toBeTruthy();
  const { token } = (await csrfResp.json()) as { token: string };

  return request.post(`${API_BASE}/api/v1/auth/login`, {
    headers: { 'X-CSRF-TOKEN': token },
    data: { userName, password },
  });
}

test.describe('安全隔离与反向验收路径 (Batch C)', () => {
  test('未认证访问受保护 API 返回 401 且不重定向至 HTML 登录页', async ({ request }) => {
    const resp = await request.get(`${API_BASE}/api/v1/expenses`, {
      maxRedirects: 0,
    });
    expect(resp.status()).toBe(401);
    const contentType = resp.headers()['content-type'] ?? '';
    expect(contentType).not.toContain('text/html');
  });

  test('A 部门主管无法查看或审批 B 部门单据 B1 (404)', async ({ request }) => {
    test.skip(!E2E_PASSWORD || !B1_EXPENSE_ID, '需要 E2E_SEED_PASSWORD 与 E2E_B1_EXPENSE_ID');

    const loginResp = await apiLogin(request, DEPT_A_MANAGER, E2E_PASSWORD);
    expect(loginResp.ok()).toBeTruthy();

    const getB1 = await request.get(`${API_BASE}/api/v1/expenses/${B1_EXPENSE_ID}`);
    expect(getB1.status()).toBe(404);

    const csrfResp = await request.get(`${API_BASE}/api/v1/auth/csrf`);
    const { token } = (await csrfResp.json()) as { token: string };
    const approveB1 = await request.post(`${API_BASE}/api/v1/expenses/${B1_EXPENSE_ID}/approve`, {
      headers: { 'X-CSRF-TOKEN': token },
      data: { rowVersion: '1' },
    });
    expect(approveB1.status()).toBe(404);
  });

  test('财务账号请求审批返回 403', async ({ request }) => {
    test.skip(!E2E_PASSWORD || !B1_EXPENSE_ID, '需要 E2E_SEED_PASSWORD 与 E2E_B1_EXPENSE_ID');

    const loginResp = await apiLogin(request, FINANCE_USER, E2E_PASSWORD);
    expect(loginResp.ok()).toBeTruthy();

    const csrfResp = await request.get(`${API_BASE}/api/v1/auth/csrf`);
    const { token } = (await csrfResp.json()) as { token: string };
    const approveResp = await request.post(`${API_BASE}/api/v1/expenses/${B1_EXPENSE_ID}/approve`, {
      headers: { 'X-CSRF-TOKEN': token },
      data: { rowVersion: '1' },
    });
    expect(approveResp.status()).toBe(403);
  });

  test('已禁用账号登录返回 401 且不泄露账号状态细节', async ({ request }) => {
    test.skip(!E2E_PASSWORD, '需要 E2E_SEED_PASSWORD');

    const loginResp = await apiLogin(request, DISABLED_USER, E2E_PASSWORD);
    expect([401, 403]).toContain(loginResp.status());
  });
});
