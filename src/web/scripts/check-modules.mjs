import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { matchRoutes } from 'react-router-dom';
import { createServer } from 'vite';

const args = process.argv.slice(2);
let edition = process.env.VITE_EDITION === 'framework' ? 'framework' : 'full';
let config = 'Release';
let contractFile;

for (const arg of args) {
  if (arg.startsWith('--edition=')) {
    edition = arg.slice('--edition='.length);
  } else if (arg.startsWith('--contract=')) {
    contractFile = arg.slice('--contract='.length);
  } else {
    config = arg;
  }
}

process.env.VITE_EDITION = edition;
const defaultFileName = edition === 'framework' ? 'module-contract.framework.json' : 'module-contract.json';
const file = contractFile ?? `../../tests/EnterpriseAdmin.UnitTests/bin/${config}/net10.0/${defaultFileName}`;
const contract = JSON.parse(await readFile(file, 'utf8'));

const server = await createServer({
  // Keep this SSR check from replacing the running dev server's optimized dependencies.
  cacheDir: `node_modules/.vite-check-modules-${edition}`,
  server: { middlewareMode: true, hmr: false },
  // Resolve ProComponents' extensionless antd imports through Vite during module checks.
  ssr: { noExternal: ['@ant-design/pro-components'] },
  optimizeDeps: { noDiscovery: true, include: [] },
  appType: 'custom',
});
try {
  const { featureRoutes, registeredComponentKeys, findFeatureRoute, jobLabels, buildEdition } =
    await server.ssrLoadModule('/src/app/router/features.ts');
  const { validateFeatureRoutes } = await server.ssrLoadModule('/src/app/router/featureRoute.ts');
  const {
    findAccessibleRoute,
    hasAccessibleRoutePattern,
    resolveMenuSelection,
    buildBreadcrumbTrail,
    isSafeReturnPath,
  } = await server.ssrLoadModule('/src/shared/utils/navigation.ts');

  // 1. Backend-frontend module contract parity
  assert.equal(buildEdition, edition, `Expected frontend buildEdition '${edition}', got '${buildEdition}'`);
  if (contract.edition) {
    assert.equal(contract.edition, edition, `Backend contract edition '${contract.edition}' does not match '${edition}'`);
  }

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

  const openApi = JSON.parse(await readFile(edition === 'framework' ? 'openapi.framework.json' : 'openapi.json', 'utf8'));
  for (const [path, status] of [
    ['/api/v1/imports/{id}/confirm', '202'], ['/api/v1/imports/{id}/errors', '202'],
    ['/api/v1/exports', '202'], ['/api/v1/announcements', '201'], ['/api/v1/announcements/{id}/publish', '202'],
  ]) {
    const responses = openApi.paths[path].post.responses;
    assert.deepEqual(Object.keys(responses).filter(code => code.startsWith('2')), [status], path);
    assert.equal(responses[status].headers.Location.required, true, path);
  }
  for (const page of ['notifications/pages/AnnouncementsPage', 'notifications/pages/NotificationsPage',
    'organization/components/PositionTransfers', 'organization/components/UserBatchModal']) {
    const source = await readFile(`src/features/${page}.tsx`, 'utf8');
    assert.doesNotMatch(source, /\bapiRequest\b|\/api\/v1\/|queryKey:\s*\[|btn\.(announcements|positions)\./, page);
  }
  const filesPage = await readFile('src/features/files/pages/FilesPage.tsx', 'utf8');
  assert.doesNotMatch(filesPage, /['"](?:announcement|positions-csv)['"]/);

  if (edition === 'framework') {
    assert.equal(
      routes.some((r) => r.path.startsWith('/expenses') || r.path.startsWith('/assets')),
      false,
      'Framework edition must not register example routes',
    );
    assert.equal(
      [...jobLabels.keys()].some((k) => /expense|asset/i.test(k)),
      false,
      'Framework edition must not register example job labels',
    );
  }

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
  if (edition === 'full') {
    for (const [path, expected] of [
      ['/expenses/pending', 'PendingApprovalPage'],
      ['/expenses/42', 'ExpenseDetailPage'],
    ]) {
      assert.equal(matchRoutes(featureRoutes, path).at(-1).route.componentKey, expected);
      assert.equal(findFeatureRoute(path)?.componentKey, expected);
      assert.equal(findAccessibleRoute(contract.routes, path)?.componentKey, expected);
    }
  } else {
    assert.equal(findFeatureRoute('/profile')?.componentKey, 'ProfilePage');
    assert.equal(findFeatureRoute('/organization/users')?.componentKey, 'UsersPage');
    assert.equal(findFeatureRoute('/expenses'), undefined);
    assert.equal(findFeatureRoute('/assets'), undefined);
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
  // Parameterized route /items/:id must NOT authorize sibling static route /items/pending
  const scopedRoutes = [
    { path: '/items', title: '业务列表', code: 'menu.items', parentTitles: [] },
    { path: '/items/:id', title: '业务详情', code: 'menu.items.detail', parentTitles: [] },
  ];
  assert.equal(hasAccessibleRoutePattern(scopedRoutes, '/items/pending'), false);
  assert.equal(hasAccessibleRoutePattern(scopedRoutes, '/items/:id'), true);
  // Unauthorized route: registered in frontend, absent from user's accessibleRoutes
  assert.equal(findFeatureRoute('/logging/operations')?.componentKey, 'OperationLogsPage');
  assert.equal(findAccessibleRoute([{ path: '/jobs', title: '任务中心', code: 'menu.jobs', parentTitles: [] }], '/logging/operations'), undefined);
  // Unknown path: absent from both
  assert.equal(findFeatureRoute('/does-not-exist'), undefined);
  assert.equal(findAccessibleRoute(dynamicAccessible, '/does-not-exist'), undefined);

  // 4. Malformed menu config resilience & active menu resolution
  const malformedMenus = [
    null,
    { code: 'bad.url', title: '恶意链接', path: 'javascript:alert(1)', children: [] },
    {
      code: 'dir.org',
      title: '组织架构',
      path: null,
      children: [{ code: 'menu.users', title: '用户管理', path: '/organization/users', children: [] }],
    },
  ];
  const detailSelection = resolveMenuSelection(malformedMenus, '/organization/users/42', '/organization/users');
  assert.deepEqual(detailSelection, { selectedKeys: ['/organization/users'], openKeys: ['dir.org'] });

  const crumb = buildBreadcrumbTrail(
    [
      { path: '/organization/users', title: '用户管理', code: 'menu.users', parentTitles: ['组织架构'] },
      { path: '/organization/users/:id', title: '用户详情', code: 'menu.users.detail', parentTitles: ['组织架构', '用户管理'] },
    ],
    '/organization/users/42',
  );
  assert.equal(crumb.at(-1)?.title, '用户详情');
  assert.equal(crumb.find((c) => c.title === '用户管理')?.path, '/organization/users');

  // 5. Return URL validation blocks open redirects and /login loops
  assert.equal(isSafeReturnPath('/organization/users?page=2'), true);
  assert.equal(isSafeReturnPath('/login'), false);
  assert.equal(isSafeReturnPath('/login?next=/profile'), false);
  assert.equal(isSafeReturnPath('//evil.example/phish'), false);
  assert.equal(isSafeReturnPath('/\\evil.example'), false);
  assert.equal(isSafeReturnPath('https://evil.example'), false);

  console.log(`[${edition}] Verified ${routes.length} routes, page imports, ${jobLabels.size} job labels, and navigation invariants.`);
} finally {
  await server.close();
}
