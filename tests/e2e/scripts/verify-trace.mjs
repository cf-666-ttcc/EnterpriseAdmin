import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { once } from 'node:events';
import { mkdir, readFile, readdir, writeFile } from 'node:fs/promises';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';
import { yauzl } from 'playwright-core/lib/utilsBundle';
import { summarizeResults } from './playwright-results.mjs';

const { values } = parseArgs({ options: {
  mode: { type: 'string', default: 'failure' }, output: { type: 'string' },
} });
if (!['failure', 'retry', 'clean', 'timeout'].includes(values.mode)) throw new Error('--mode must be failure, retry, clean or timeout.');
if (!process.env.npm_execpath) throw new Error('Run this script with npm run test:trace.');
const root = fileURLToPath(new URL('../', import.meta.url));
const output = resolve(root, values.output ?? `artifacts/trace-${values.mode}-${new Date().toISOString().replaceAll(':', '-')}`);
await mkdir(resolve(output, '..'), { recursive: true });
await mkdir(output);
await writeFile(join(output, 'playwright.config.ts'), `import { defineConfig } from '@playwright/test';
import defaults from ${JSON.stringify(new URL('../playwright.config.ts', import.meta.url).href)};
export default defineConfig(defaults, { testDir: '.', testMatch: 'probe.spec.ts' });
`);
await writeFile(join(output, 'probe.spec.ts'), `import { expect } from '@playwright/test';
import { test } from ${JSON.stringify(new URL('../fixtures/contexts.ts', import.meta.url).href)};
import { createServer, type Server } from 'node:http';
import type { AddressInfo } from 'node:net';
let server: Server;
let origin: string;
test.beforeAll(async () => {
  server = createServer((_request, response) => {
    response.writeHead(200, { 'Content-Type': 'text/html' });
    response.end('<main><button>Continue</button><p data-testid="trace-marker">ready</p></main>');
  });
  await new Promise<void>(done => server.listen(0, '127.0.0.1', done));
  origin = 'http://127.0.0.1:' + (server.address() as AddressInfo).port;
});
test.afterAll(async () => {
  await new Promise<void>((done, reject) => server.close(error => error ? reject(error) : done()));
});
test('PW-03 isolated trace marker', async ({ contexts }, info) => {
  const first = await contexts.newBrowserContext();
  const second = await contexts.newBrowserContext();
  const request = await contexts.newRequestContext();
  const page = await first.newPage();
  await test.step('PW-03 create synthetic page', async () => {
    await page.goto(origin);
    await (await second.newPage()).goto(origin);
    expect((await request.get(origin)).status()).toBe(200);
    await page.getByRole('button', { name: 'Continue' }).click();
  });
  await test.step('PW-03 controlled marker assertion', async () => {
    if (process.env.ST01_PROBE_MODE === 'timeout') {
      await page.getByTestId('controlled-failure').waitFor({ timeout: 0 });
    } else {
      const fail = process.env.ST01_PROBE_MODE === 'failure'
        || (process.env.ST01_PROBE_MODE === 'retry' && info.retry === 0);
      await expect(page.getByTestId('trace-marker')).toHaveText(fail ? 'controlled-failure' : 'ready', { timeout: 1000 });
    }
  });
});
`);
const args = ['test', '--', '--config', join(output, 'playwright.config.ts'), '--output', join(output, 'test-results')];
console.log(`Isolated diagnostic (${values.mode}): npm ${args.join(' ')}`);
const result = spawnSync(process.execPath, [process.env.npm_execpath, ...args], {
  cwd: root, encoding: 'utf8', maxBuffer: 10_000_000,
  env: {
    ...process.env,
    ...(values.mode === 'retry' ? { CI: '1' } : {}),
    ST01_PROBE_MODE: values.mode,
    PLAYWRIGHT_HTML_OPEN: 'never',
    PLAYWRIGHT_HTML_OUTPUT_DIR: join(output, 'playwright-report'),
    PLAYWRIGHT_JSON_OUTPUT_FILE: join(output, 'results.json'),
  },
});
if (result.error) throw result.error;
if (result.signal) throw new Error(`Diagnostic interrupted by ${result.signal}.`);
await writeFile(join(output, 'runner.log'), result.stdout + result.stderr);
const summary = summarizeResults(JSON.parse(await readFile(join(output, 'results.json'), 'utf8')));
assert.equal(summary.errors, 0, 'Diagnostics must not have runner errors.');
const errors = summary.tests.flatMap(test => test.attempts.flatMap(attempt => attempt.errors));
assert(!errors.some(message => /teardown|central directory|dispose Playwright test contexts/i.test(message)),
  'Diagnostics must finish context and trace teardown without additional failures.');
const files = await readdir(join(output, 'test-results'), { recursive: true, withFileTypes: true });
const traces = files.filter(file => file.isFile() && file.name === 'trace.zip').map(file => join(file.parentPath, file.name));
const inspection = [];
for (const path of traces) {
  const archive = await new Promise((done, reject) => {
    yauzl.open(path, { lazyEntries: true }, (error, zip) => error ? reject(error) : done(zip));
  });
  const traceEntries = [];
  const events = [];
  for (let i = 0; i < archive.entryCount; i++) {
    const entryPromise = once(archive, 'entry');
    archive.readEntry();
    const [entry] = await entryPromise;
    if (!entry.fileName.endsWith('.trace')) continue;
    const stream = await new Promise((done, reject) => {
      archive.openReadStream(entry, (error, contents) => error ? reject(error) : done(contents));
    });
    const chunks = [];
    for await (const chunk of stream) chunks.push(chunk);
    events.push(...Buffer.concat(chunks).toString('utf8').split('\n').filter(Boolean).map(line => JSON.parse(line)));
    traceEntries.push(entry.fileName);
  }
  archive.close();
  const failureEvents = events.filter(event => (event.type === 'after' && event.error) || event.type === 'error');
  assert(traceEntries.length > 0, 'Trace archive must contain readable trace events.');
  assert(events.some(event => JSON.stringify(event).includes('PW-03 controlled marker assertion')), 'Trace must contain the failed step.');
  const expectedError = values.mode === 'timeout' ? 'Test timeout' : 'controlled-failure';
  assert(failureEvents.some(event => JSON.stringify(event.type === 'error' ? event.message : event.error).includes(expectedError)), 'Trace must retain the injected failure.');
  inspection.push({ path, traceEntries, failureEvents: failureEvents.length });
}
const diagnostic = { classification: 'isolated-fault-injection', mode: values.mode, rawExitCode: result.status, ...summary, traces: inspection };
await writeFile(join(output, 'summary.json'), JSON.stringify(diagnostic, null, 2) + '\n');
if (values.mode === 'clean') {
  assert.equal(result.status, 0);
  assert.equal(summary.firstPass, 1);
  assert.equal(traces.length, 0, 'retain-on-failure should discard a clean trace.');
} else {
  assert.equal(result.status, 1);
  assert.equal(values.mode === 'retry' ? summary.retryPass : summary.failed, 1);
  assert(traces.length > 0, 'Failure diagnostics must retain a valid trace.');
  if (values.mode === 'timeout') assert.equal(summary.tests[0].attempts[0].status, 'timedOut');
}
console.log(JSON.stringify({ mode: values.mode, rawExitCode: result.status, firstPass: summary.firstPass, retryPass: summary.retryPass, failed: summary.failed, traces: traces.length, output }));
