import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { matchRoutes } from 'react-router-dom';
import { createServer } from 'vite';

const config = process.argv[2] ?? 'Release';
const file = `../../tests/EnterpriseAdmin.UnitTests/bin/${config}/net10.0/module-contract.json`;
const contract = JSON.parse(await readFile(file, 'utf8'));
const server = await createServer({
  // Keep this SSR check from replacing the running dev server's optimized dependencies.
  cacheDir: 'node_modules/.vite-check-modules',
  server: { middlewareMode: true, hmr: false },
  // Resolve ProComponents' extensionless antd imports through Vite during module checks.
  ssr: { noExternal: ['@ant-design/pro-components'] },
  optimizeDeps: { noDiscovery: true, include: [] },
  appType: 'custom',
});
try {
  const { featureRoutes, registeredComponentKeys, findFeatureRoute, jobLabels } =
    await server.ssrLoadModule('/src/app/features.ts');
  const { validateFeatureRoutes } = await server.ssrLoadModule('/src/app/featureRoute.ts');
  const {
    findAccessibleRoute,
    hasAccessibleRoutePattern,
    resolveMenuSelection,
    buildBreadcrumbTrail,
    isSafeReturnPath,
  } = await server.ssrLoadModule('/src/shared/navigation.ts');

  // 1. Backend-frontend module contract parity
  const routes = featureRoutes.map(({ path, componentKey, permissionCode }) => ({
    path,
    componentKey,
    permissionCode,
  }));
  const byPath = (a, b) => a.path.localeCompare(b.path);
  assert.deepEqual(routes.sort(byPath), contract.routes.sort(byPath));
  assert.equal(validateFeatureRoutes(featureRoutes).length, 0, 'Registered routes must have zero validation issues');
  assert.equal(new Set(routes.map((r) => r.componentKey)).size, routes.length, 'Duplicate component key');
  assert.deepEqual([...jobLabels.keys()].sort(), contract.jobTypes.sort());

  for (const route of featureRoutes) {
    const page = await route.load();
    assert.equal(typeof page.default, 'function', route.componentKey);
  }

  // 2. Route registry validator catches duplicate paths, missing views, and invalid paths
  const dupIssues = validateFeatureRoutes([
    { path: '/dup', componentKey: 'PageA', load: async () => ({ default: () => null }) },
    { path: '/dup/', componentKey: 'PageB', load: async () => ({ default: () => null }) },
  ]);
  assert.ok(dupIssues.some((i) => i.code === 'DUPLICATE_PATH'), 'Should detect duplicate paths');

  const missingViewIssues = validateFeatureRoutes([
    { path: '/broken', componentKey: '', load: null },
    { path: 'https://evil.test', componentKey: 'EvilPage', load: async () => ({ default: () => null }) },
  ]);
  assert.ok(missingViewIssues.some((i) => i.code === 'MISSING_COMPONENT_KEY'), 'Should detect missing componentKey');
  assert.ok(missingViewIssues.some((i) => i.code === 'MISSING_LOADER'), 'Should detect missing loader');
  assert.ok(missingViewIssues.some((i) => i.code === 'INVALID_PATH'), 'Should detect invalid path');

  // 3. Static vs dynamic pattern precedence, dynamic placeholder, unauthorized, and unknown routes
  for (const [path, expected] of [
    ['/expenses/pending', 'PendingApprovalPage'],
    ['/expenses/42', 'ExpenseDetailPage'],
  ]) {
    assert.equal(matchRoutes(featureRoutes, path).at(-1).route.componentKey, expected);
    assert.equal(findFeatureRoute(path)?.componentKey, expected);
    assert.equal(findAccessibleRoute(contract.routes, path)?.componentKey, expected);
  }

  const dynamicAccessible = [
    ...contract.routes,
    { path: '/custom/report', title: '自定义报表', code: 'menu.custom_report', componentKey: null, parentTitles: [] },
    { path: '/custom/missing-view', title: '缺失视图', code: 'menu.missing', componentKey: 'NonExistentPage', parentTitles: [] },
  ];
  // Legal dynamic placeholder: authorized in DB routes, not registered in frontend routes
  assert.equal(findFeatureRoute('/custom/report'), undefined);
  assert.equal(findAccessibleRoute(dynamicAccessible, '/custom/report')?.code, 'menu.custom_report');
  // Missing view binding is distinguishable from registered components
  const missingViewRoute = findAccessibleRoute(dynamicAccessible, '/custom/missing-view');
  assert.equal(registeredComponentKeys.has(missingViewRoute.componentKey), false);
  // Parameterized route /expenses/:id must NOT authorize sibling static route /expenses/pending
  const empRoutes = [
    { path: '/expenses', title: '费用申请', code: 'menu.expenses', parentTitles: [] },
    { path: '/expenses/:id', title: '费用申请详情', code: 'menu.expenses.detail', parentTitles: [] },
  ];
  assert.equal(hasAccessibleRoutePattern(empRoutes, '/expenses/pending'), false);
  assert.equal(hasAccessibleRoutePattern(empRoutes, '/expenses/:id'), true);
  // Unauthorized route: registered in frontend, absent from user's accessibleRoutes
  assert.equal(findFeatureRoute('/audit')?.componentKey, 'AuditLogPage');
  assert.equal(findAccessibleRoute([{ path: '/expenses', title: '费用申请', code: 'menu.expenses', parentTitles: [] }], '/audit'), undefined);
  // Unknown path: absent from both
  assert.equal(findFeatureRoute('/does-not-exist'), undefined);
  assert.equal(findAccessibleRoute(dynamicAccessible, '/does-not-exist'), undefined);

  // 4. Malformed menu config resilience & active menu resolution
  const malformedMenus = [
    null,
    { code: 'bad.url', title: '恶意链接', path: 'javascript:alert(1)', children: [] },
    {
      code: 'dir.expenses',
      title: '费用管理',
      path: null,
      children: [{ code: 'menu.expenses', title: '费用申请', path: '/expenses', children: [] }],
    },
  ];
  const detailSelection = resolveMenuSelection(malformedMenus, '/expenses/42', '/expenses');
  assert.deepEqual(detailSelection, { selectedKeys: ['/expenses'], openKeys: ['dir.expenses'] });

  const crumb = buildBreadcrumbTrail(
    [
      { path: '/expenses', title: '费用申请', code: 'menu.expenses', parentTitles: ['费用管理'] },
      { path: '/expenses/:id', title: '费用申请详情', code: 'menu.expense_detail', parentTitles: ['费用管理', '费用申请'] },
    ],
    '/expenses/42',
  );
  assert.equal(crumb.at(-1)?.title, '费用申请详情');
  assert.equal(crumb.find((c) => c.title === '费用申请')?.path, '/expenses');

  // 5. Return URL validation blocks open redirects and /login loops
  assert.equal(isSafeReturnPath('/expenses?status=Draft'), true);
  assert.equal(isSafeReturnPath('/login'), false);
  assert.equal(isSafeReturnPath('/login?next=/expenses'), false);
  assert.equal(isSafeReturnPath('//evil.example/phish'), false);
  assert.equal(isSafeReturnPath('/\\evil.example'), false);
  assert.equal(isSafeReturnPath('https://evil.example'), false);

  console.log(`Verified ${routes.length} routes, page imports, ${jobLabels.size} job labels, and navigation invariants.`);
} finally {
  await server.close();
}
