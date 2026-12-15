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
  const { featureRoutes, jobLabels } = await server.ssrLoadModule('/src/app/features.ts');
  const { findAccessibleRoute } = await server.ssrLoadModule('/src/shared/navigation.ts');
  const routes = featureRoutes.map(({ path, componentKey, permissionCode }) => ({ path, componentKey, permissionCode }));
  const byPath = (a, b) => a.path.localeCompare(b.path);
  assert.deepEqual(routes.sort(byPath), contract.routes.sort(byPath));
  assert.equal(new Set(routes.map((r) => r.componentKey)).size, routes.length, 'Duplicate component key');
  assert.deepEqual([...jobLabels.keys()].sort(), contract.jobTypes.sort());
  for (const route of featureRoutes) {
    const page = await route.load();
    assert.equal(typeof page.default, 'function', route.componentKey);
  }
  for (const [path, expected] of [['/expenses/pending', 'PendingApprovalPage'], ['/expenses/42', 'ExpenseDetailPage']]) {
    assert.equal(matchRoutes(featureRoutes, path).at(-1).route.componentKey, expected);
    assert.equal(findAccessibleRoute(contract.routes, path)?.componentKey, expected);
  }
  console.log(`Verified ${routes.length} routes, page imports and ${jobLabels.size} job labels.`);
} finally {
  await server.close();
}
