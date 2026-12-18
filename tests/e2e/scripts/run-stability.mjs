import { spawn, execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { createWriteStream } from 'node:fs';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { resolve, join } from 'node:path';
import { finished } from 'node:stream/promises';
import { fileURLToPath } from 'node:url';
import { parseArgs } from 'node:util';
import { isFirstPassRun, summarizeResults } from './playwright-results.mjs';

const { values, positionals } = parseArgs({
  options: { rounds: { type: 'string', default: '5' }, output: { type: 'string' } },
  allowPositionals: true,
});
const rounds = Number(values.rounds);
if (!Number.isInteger(rounds) || rounds < 1) throw new Error('--rounds must be a positive integer.');
const override = positionals.find(arg => /^--(trace|workers|retries|config|reporter|timeout|max-failures|repeat-each|output)(=|$)/.test(arg) || arg === '-c');
if (override) throw new Error(`Stability runs must retain the default configuration: ${override}`);
if (!process.env.npm_execpath) throw new Error('Run this script with npm run test:stability.');

const root = fileURLToPath(new URL('../', import.meta.url));
const output = resolve(root, values.output ?? `artifacts/stability-${new Date().toISOString().replaceAll(':', '-')}`);
await mkdir(resolve(output, '..'), { recursive: true });
await mkdir(output);
const configHash = createHash('sha256').update(await readFile(join(root, 'playwright.config.ts'))).digest('hex');
const head = execFileSync('git', ['rev-parse', 'HEAD'], { cwd: root, encoding: 'utf8' }).trim();
const results = [];
for (let round = 1; round <= rounds; round++) {
  const dir = join(output, `round-${String(round).padStart(2, '0')}`);
  await mkdir(dir);
  const args = ['test', '--', `--output=${join(dir, 'test-results')}`, ...positionals];
  const started = Date.now();
  console.log(`Round ${round}/${rounds}: npm ${args.join(' ')}`);
  const log = createWriteStream(join(dir, 'runner.log'));
  const child = spawn(process.execPath, [process.env.npm_execpath, ...args], {
    cwd: root,
    env: {
      ...process.env,
      PLAYWRIGHT_HTML_OPEN: 'never',
      PLAYWRIGHT_HTML_OUTPUT_DIR: join(dir, 'playwright-report'),
      PLAYWRIGHT_JSON_OUTPUT_FILE: join(dir, 'results.json'),
    },
    stdio: ['ignore', 'pipe', 'pipe'],
  });
  child.stdout.pipe(log, { end: false });
  child.stderr.pipe(log, { end: false });
  const exitCode = await new Promise((done, reject) => {
    child.on('error', reject);
    child.on('close', (code, signal) => {
      if (signal) reject(new Error(`Round ${round} was interrupted by ${signal}.`));
      else done(code);
    });
  });
  log.end();
  await finished(log);
  const report = JSON.parse(await readFile(join(dir, 'results.json'), 'utf8'));
  const summary = summarizeResults(report);
  const result = {
    round, head, configHash, command: ['npm', ...args], exitCode,
    elapsedMs: Date.now() - started, ...summary, firstPassOnly: isFirstPassRun(summary, exitCode),
  };
  await writeFile(join(dir, 'summary.json'), JSON.stringify(result, null, 2) + '\n');
  results.push(result);
  const { tests, ...counts } = result;
  console.log(JSON.stringify(counts));
}
await writeFile(join(output, 'summary.json'), JSON.stringify(results, null, 2) + '\n');
console.log(`Evidence: ${output}`);
process.exitCode = results.every(result => result.firstPassOnly) ? 0 : 1;
