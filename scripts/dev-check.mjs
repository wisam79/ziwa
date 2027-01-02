#!/usr/bin/env node
// Local checks share the CI policy scripts. Selecting tests is not running them.
import { spawnSync } from 'node:child_process';
import { readdirSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('../', import.meta.url));
const tests = readdirSync(new URL('./tests/', import.meta.url))
  .filter(name => name.endsWith('.test.mjs')).sort().map(name => `scripts/tests/${name}`);
if (!tests.length) throw new Error('لم يُعثر على اختبارات أدوات التطوير.');
const steps = [
  ['--test', ...tests],
  ['scripts/docs-gate.mjs', '--strict-refs'],
  ['scripts/code-size-gate.mjs'],
  ['scripts/release.mjs', '--check'],
  ['scripts/installer-policy-check.mjs'],
  ['scripts/avalonia-audit.mjs', '--strict'],
  ['scripts/smart-test-select.mjs', '--working-tree'],
];

for (const args of steps) {
  console.log(`\n> node ${args.join(' ')}`);
  const result = spawnSync(process.execPath, args, { cwd: root, stdio: 'inherit' });
  if (result.error) throw result.error;
  if (result.status !== 0) {
    console.error(`فشل الفحص: ${args.join(' ')}`);
    process.exit(result.status ?? 1);
  }
}
console.log('\nنجحت فحوص الأدوات والسياسات. لم يُنفّذ بناء .NET أو اختباراته.');
