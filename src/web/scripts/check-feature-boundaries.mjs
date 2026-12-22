import assert from 'node:assert/strict';
import { readdir, readFile } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import ts from 'typescript';

const featuresRoot = path.resolve(import.meta.dirname, '../src/features');

// Cross-feature references are public integration points, each tied to one caller and reason.
// Add a new edge only after reviewing whether it belongs in the caller, the target feature's
// public surface, or the app composition layer. Private page/component/utility imports are not
// accepted through this list.
export const allowedImports = [
  ['cache/pages/CacheManagementPage.tsx', 'modules/api/queryKeys', 'Cache administration invalidates module state after cache operations.'],
  ['cache/pages/CacheManagementPage.tsx', 'system/api/queryKeys', 'Cache administration invalidates system configuration caches.'],
  ['cache/components/CacheTargetEvictModal.tsx', 'organization/api', 'Cache targeting reads organization-owned user data through its API surface.'],
  ['cache/components/CacheTargetEvictModal.tsx', 'organization/api/queryKeys', 'Cache targeting invalidates user data through the owner query keys.'],
  ['cache/components/CacheTargetEvictModal.tsx', 'permissions/api', 'Cache targeting reads permission-owned role data through its API surface.'],
  ['cache/components/CacheTargetEvictModal.tsx', 'permissions/api/queryKeys', 'Cache targeting invalidates role data through the owner query keys.'],
  ['cache/components/CacheTargetEvictModal.tsx', 'system/api', 'Cache targeting reads system-owned dictionary data through its API surface.'],
  ['cache/components/CacheTargetEvictModal.tsx', 'system/api/queryKeys', 'Cache targeting invalidates dictionary data through the owner query keys.'],
  ['expenses/components/ExpenseImportModal.tsx', 'jobs/api/queryKeys', 'Expense import refreshes the job status query after enqueueing work.'],
  ['expenses/pages/ExpenseListPage.tsx', 'jobs/api/queryKeys', 'Expense export refreshes the job status query after enqueueing work.'],
  ['modules/components/ModuleAgentPolicyDrawer.tsx', 'agents/api/queryKeys', 'Module AI policy updates invalidate agent catalog and tooling caches.'],
  ['modules/pages/ModulesPage.tsx', 'agents/api/queryKeys', 'Module status changes refresh agent catalog and tooling caches.'],
  ['modules/pages/ModulesPage.tsx', 'files/api/queryKeys', 'Module status changes refresh file capability queries.'],
  ['modules/pages/ModulesPage.tsx', 'jobs/api/queryKeys', 'Module status changes refresh job capability queries.'],
  ['modules/pages/ModulesPage.tsx', 'notifications/api/queryKeys', 'Module status changes refresh notification capability queries.'],
  ['modules/pages/ModulesPage.tsx', 'system/api/queryKeys', 'Module status changes refresh system capability queries.'],
  ['monitoring/components/AlertDetailDrawer.tsx', 'agents/api', 'Alert detail drawer queries and triggers AI root-cause diagnosis through the agents API surface.'],
  ['monitoring/components/AlertDetailDrawer.tsx', 'agents/api/queryKeys', 'Alert detail drawer invalidates AI diagnosis queries through the owner query keys.'],
  ['monitoring/components/AlertDetailDrawer.tsx', 'agents/types', 'Alert detail drawer uses public AI diagnosis response types from agents.'],
  ['notifications/components/AnnouncementDraftModal.tsx', 'files/api', 'Announcement editing uses the file feature API for private attachments.'],
  ['notifications/components/AnnouncementDraftModal.tsx', 'files/api/queryKeys', 'Announcement editing invalidates file data through the owner query keys.'],
  ['organization/components/PositionTransfers.tsx', 'files/api', 'Position transfer import uses the private file API.'],
  ['organization/components/PositionTransfers.tsx', 'jobs/api', 'Position transfer import/export uses the jobs API.'],
  ['organization/components/PositionTransfers.tsx', 'jobs/api/queryKeys', 'Position transfer actions refresh the job status query.'],
  ['profile/pages/ProfilePage.tsx', 'auth', 'The profile security page composes the auth public password-change modal.'],
];

function normalize(value) {
  return value.split(path.sep).join('/').replace(/^\.\//, '').replace(/\.(tsx?|jsx?)$/, '');
}

function targetFeatureImport(importerPath, specifier) {
  if (specifier.startsWith('@/features/')) {
    return normalize(specifier.slice('@/features/'.length));
  }

  if (!specifier.startsWith('.')) return null;
  const absoluteTarget = path.resolve(path.dirname(importerPath), specifier);
  const relativeTarget = path.relative(featuresRoot, absoluteTarget);
  if (relativeTarget === '..' || relativeTarget.startsWith(`..${path.sep}`) || path.isAbsolute(relativeTarget)) {
    return null;
  }
  return normalize(relativeTarget);
}

function collectModuleSpecifiers(sourceFile) {
  const specifiers = [];
  for (const statement of sourceFile.statements) {
    if ((ts.isImportDeclaration(statement) || ts.isExportDeclaration(statement))
        && statement.moduleSpecifier && ts.isStringLiteral(statement.moduleSpecifier)) {
      specifiers.push(statement.moduleSpecifier.text);
    }
    if (ts.isImportEqualsDeclaration(statement)
        && ts.isExternalModuleReference(statement.moduleReference)
        && statement.moduleReference.expression && ts.isStringLiteral(statement.moduleReference.expression)) {
      specifiers.push(statement.moduleReference.expression.text);
    }
  }

  function visit(node) {
    if (ts.isCallExpression(node)
        && node.expression.kind === ts.SyntaxKind.ImportKeyword
        && node.arguments.length === 1
        && ts.isStringLiteral(node.arguments[0])) {
      specifiers.push(node.arguments[0].text);
    }
    ts.forEachChild(node, visit);
  }
  visit(sourceFile);
  return specifiers;
}

async function listSourceFiles(directory) {
  const entries = await readdir(directory, { withFileTypes: true });
  const files = [];
  for (const entry of entries) {
    const absolute = path.join(directory, entry.name);
    if (entry.isDirectory()) files.push(...await listSourceFiles(absolute));
    else if (entry.isFile() && /\.tsx?$/.test(entry.name)) files.push(absolute);
  }
  return files;
}

export function validateFeatureImports(imports, allowedEntries) {
  const allowed = new Map(allowedEntries.map(([source, target, reason]) => {
    const key = `${normalize(source)} -> ${normalize(target)}`;
    assert.ok(reason.trim(), `Missing reason for ${key}`);
    return [key, { reason, used: false }];
  }));

  const graph = new Map();
  const violations = [];
  for (const { source, resolved, specifier } of imports) {
    const normalizedSource = normalize(source);
    const sourceFeature = normalizedSource.split('/')[0];
    const normalizedTarget = normalize(resolved);
    const targetFeature = normalizedTarget.split('/')[0];
    if (targetFeature === sourceFeature) continue;

    const key = `${normalizedSource} -> ${normalizedTarget}`;
    const allowance = allowed.get(key);
    if (!allowance) {
      violations.push(`${normalizedSource}: ${specifier} (${sourceFeature} -> ${targetFeature}) has no reviewed boundary entry`);
      continue;
    }
    allowance.used = true;
    const dependencies = graph.get(sourceFeature) ?? new Set();
    dependencies.add(targetFeature);
    graph.set(sourceFeature, dependencies);
  }

  for (const [key, allowance] of allowed) {
    if (!allowance.used) violations.push(`Stale boundary entry '${key}': ${allowance.reason}`);
  }

  const state = new Map();
  const stack = [];
  const cycles = [];
  function visit(feature) {
    const current = state.get(feature) ?? 0;
    if (current === 2) return;
    if (current === 1) {
      const start = stack.indexOf(feature);
      cycles.push([...stack.slice(start), feature].join(' -> '));
      return;
    }

    state.set(feature, 1);
    stack.push(feature);
    for (const dependency of graph.get(feature) ?? []) visit(dependency);
    stack.pop();
    state.set(feature, 2);
  }
  for (const feature of graph.keys()) visit(feature);
  for (const cycle of cycles) violations.push(`Feature dependency cycle: ${cycle}`);

  return { crossImports: imports.length, featureCount: graph.size, cycles, violations };
}

async function main() {
  const imports = [];
  for (const file of await listSourceFiles(featuresRoot)) {
    const source = normalize(path.relative(featuresRoot, file));
    const sourceText = await readFile(file, 'utf8');
    const sourceFile = ts.createSourceFile(file, sourceText, ts.ScriptTarget.Latest, true,
      file.endsWith('.tsx') ? ts.ScriptKind.TSX : ts.ScriptKind.TS);

    for (const specifier of collectModuleSpecifiers(sourceFile)) {
      const resolved = targetFeatureImport(file, specifier);
      if (!resolved || resolved.split('/')[0] === source.split('/')[0]) continue;
      imports.push({ source, resolved, specifier });
    }
  }

  const result = validateFeatureImports(imports, allowedImports);
  if (result.violations.length > 0) {
    console.error('Feature boundary check failed:');
    for (const violation of result.violations) console.error(`- ${violation}`);
    process.exitCode = 1;
  } else {
    console.log(`Validated ${result.crossImports} reviewed cross-feature imports across ${result.featureCount} features; no dependency cycles.`);
  }
}

if (path.resolve(process.argv[1] ?? '') === fileURLToPath(import.meta.url)) await main();
