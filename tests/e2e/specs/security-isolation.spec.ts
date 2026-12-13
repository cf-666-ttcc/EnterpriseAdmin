import { expect, test } from '@playwright/test';

const API_BASE = process.env.E2E_API_URL ?? process.env.E2E_BASE_URL ?? 'http://localhost:5010';
const E2E_PASSWORD = process.env.E2E_SEED_PASSWORD ?? '';
const DEPT_A_MANAGER = process.env.E2E_DEPT_A_MANAGER ?? 'mgr.a';
const FINANCE_USER = process.env.E2E_FINANCE ?? 'finance';
const DISABLED_USER = process.env.E2E_DISABLED_USER ?? 'disabled_user';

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

async function resolveB1ExpenseId(
  request: import('@playwright/test').APIRequestContext,
): Promise<string> {
  if (process.env.E2E_B1_EXPENSE_ID) {
    return process.env.E2E_B1_EXPENSE_ID;
  }

  // Dynamically discover seeded [B1] expense via company-wide finance read access
  const loginResp = await apiLogin(request, FINANCE_USER, E2E_PASSWORD);
  expect(loginResp.ok()).toBeTruthy();

  const listResp = await request.get(`${API_BASE}/api/v1/expenses`, {
    params: { keyword: '[B1]', pageSize: '10' },
  });
  expect(listResp.ok()).toBeTruthy();
  const body = (await listResp.json()) as { items: { id: string; reason: string }[] };
  const b1 = body.items.find((item) => item.reason.includes('[B1]'));
  expect(b1?.id).toBeTruthy();
  return b1!.id;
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

  test('A 部门主管无法查看或审批 B 部门单据 B1 (404)', async ({ playwright }) => {
    test.skip(!E2E_PASSWORD, '需要 E2E_SEED_PASSWORD');

    const discoveryCtx = await playwright.request.newContext();
    const b1ExpenseId = await resolveB1ExpenseId(discoveryCtx);
    await discoveryCtx.dispose();

    const mgrCtx = await playwright.request.newContext();
    try {
      const loginResp = await apiLogin(mgrCtx, DEPT_A_MANAGER, E2E_PASSWORD);
      expect(loginResp.ok()).toBeTruthy();

      const getB1 = await mgrCtx.get(`${API_BASE}/api/v1/expenses/${b1ExpenseId}`);
      expect(getB1.status()).toBe(404);

      const csrfResp = await mgrCtx.get(`${API_BASE}/api/v1/auth/csrf`);
      const { token } = (await csrfResp.json()) as { token: string };
      const approveB1 = await mgrCtx.post(`${API_BASE}/api/v1/expenses/${b1ExpenseId}/approve`, {
        headers: { 'X-CSRF-TOKEN': token },
        data: { rowVersion: '00000000-0000-0000-0000-000000000001' },
      });
      expect(approveB1.status()).toBe(404);
    } finally {
      await mgrCtx.dispose();
    }
  });

  test('财务账号请求审批返回 403', async ({ request }) => {
    test.skip(!E2E_PASSWORD, '需要 E2E_SEED_PASSWORD');

    const b1ExpenseId = await resolveB1ExpenseId(request);

    const csrfResp = await request.get(`${API_BASE}/api/v1/auth/csrf`);
    const { token } = (await csrfResp.json()) as { token: string };
    const approveResp = await request.post(`${API_BASE}/api/v1/expenses/${b1ExpenseId}/approve`, {
      headers: { 'X-CSRF-TOKEN': token },
      data: { rowVersion: '00000000-0000-0000-0000-000000000001' },
    });
    expect(approveResp.status()).toBe(403);
  });

  test('已禁用账号登录返回 401 且不泄露账号状态细节', async ({ request }) => {
    test.skip(!E2E_PASSWORD, '需要 E2E_SEED_PASSWORD');

    const loginResp = await apiLogin(request, DISABLED_USER, E2E_PASSWORD);
    expect(loginResp.status()).toBe(401);
    const body = (await loginResp.json()) as { code?: string };
    expect(body.code).toBe('INVALID_CREDENTIALS');
  });
});
