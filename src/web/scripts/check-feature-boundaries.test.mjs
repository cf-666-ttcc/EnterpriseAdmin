import assert from 'node:assert/strict';
import test from 'node:test';
import { validateFeatureImports } from './check-feature-boundaries.mjs';

test('allows a reviewed public dependency edge', () => {
  const result = validateFeatureImports(
    [{ source: 'billing/page.tsx', resolved: 'jobs/api', specifier: '@/features/jobs/api' }],
    [['billing/page.tsx', 'jobs/api', 'Billing enqueues export jobs.']],
  );

  assert.deepEqual(result.violations, []);
  assert.equal(result.crossImports, 1);
});

test('rejects an unregistered cross-feature import', () => {
  const result = validateFeatureImports(
    [{ source: 'billing/page.tsx', resolved: 'jobs/api', specifier: '@/features/jobs/api' }],
    [],
  );

  assert.ok(result.violations.some((violation) => violation.includes('has no reviewed boundary entry')));
});

test('rejects a cycle even when both edges are explicitly listed', () => {
  const result = validateFeatureImports(
    [
      { source: 'billing/page.tsx', resolved: 'jobs/api', specifier: '@/features/jobs/api' },
      { source: 'jobs/page.tsx', resolved: 'billing/api', specifier: '@/features/billing/api' },
    ],
    [
      ['billing/page.tsx', 'jobs/api', 'Billing enqueues export jobs.'],
      ['jobs/page.tsx', 'billing/api', 'Jobs reads billing status.'],
    ],
  );

  assert.ok(result.violations.some((violation) => violation.includes('Feature dependency cycle: billing -> jobs -> billing')));
});

test('rejects stale allowlist entries', () => {
  const result = validateFeatureImports(
    [],
    [['billing/page.tsx', 'jobs/api', 'Billing enqueues export jobs.']],
  );

  assert.ok(result.violations.some((violation) => violation.includes('Stale boundary entry')));
});
