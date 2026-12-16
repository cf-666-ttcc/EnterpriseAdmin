import { spawnSync } from 'node:child_process';

const res = spawnSync(
  process.platform === 'win32' ? 'npx.cmd' : 'npx',
  ['vite', 'build'],
  {
    stdio: 'inherit',
    env: { ...process.env, VITE_EDITION: 'framework' },
    shell: process.platform === 'win32',
  },
);
process.exit(res.status ?? 1);
