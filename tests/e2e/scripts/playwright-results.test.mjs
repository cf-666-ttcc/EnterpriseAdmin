import assert from 'node:assert/strict';
import { test } from 'node:test';
import { isFirstPassRun, summarizeResults } from './playwright-results.mjs';

function report(tests, errors = []) {
  return { errors, stats: { duration: 1200 }, suites: [{ suites: [{ specs: [{
    file: 'isolated.spec.ts', line: 1, title: 'isolated', tests,
  }] }] }] };
}
const attempt = (status, retry = 0) => ({ status, retry, duration: 100, errors: [] });
const result = (status, results, expectedStatus = 'passed') => ({ status, results, expectedStatus });

test('a clean first attempt passes the stability gate', () => {
  const summary = summarizeResults(report([result('expected', [attempt('passed')])]));
  assert.equal(summary.firstPass, 1);
  assert.equal(isFirstPassRun(summary, 0), true);
  assert.equal(isFirstPassRun(summary, 1), false);
});

test('a retry rescue fails the gate even when the runner exits zero', () => {
  const summary = summarizeResults(report([result('flaky', [attempt('failed'), attempt('passed', 1)])]));
  assert.equal(summary.firstPass, 0);
  assert.equal(summary.retryPass, 1);
  assert.equal(summary.retryAttempts, 1);
  assert.equal(isFirstPassRun(summary, 0), false);
});

test('failed retries remain failures and record every retry attempt', () => {
  const summary = summarizeResults(report([result('unexpected', [attempt('timedOut'), attempt('failed', 1)])]));
  assert.equal(summary.failed, 1);
  assert.equal(summary.retryAttempts, 1);
  assert.equal(isFirstPassRun(summary, 0), false);
});

test('explicit skips differ from unexecuted and interrupted tests', () => {
  const summary = summarizeResults(report([
    result('skipped', [attempt('skipped')], 'skipped'),
    result('skipped', []),
    result('unexpected', [attempt('interrupted')]),
  ]));
  assert.equal(summary.total, 3);
  assert.equal(summary.skipped, 1);
  assert.equal(summary.notRun, 2);
  assert.equal(isFirstPassRun(summary, 0), false);
});

test('expected failures and unexpected passes do not count as first passes', () => {
  const summary = summarizeResults(report([
    result('expected', [attempt('failed')], 'failed'),
    result('unexpected', [attempt('passed')], 'failed'),
  ]));
  assert.equal(summary.expectedFailure, 1);
  assert.equal(summary.failed, 1);
  assert.equal(isFirstPassRun(summary, 0), false);
});

test('empty selections and runner errors cannot produce a passing result', () => {
  assert.equal(isFirstPassRun(summarizeResults(report([])), 0), false);
  const summary = summarizeResults(report([result('expected', [attempt('passed')])], [{ message: 'worker failed' }]));
  assert.equal(summary.errors, 1);
  assert.equal(isFirstPassRun(summary, 0), false);
});
