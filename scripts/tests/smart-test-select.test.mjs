import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, unlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { test } from 'node:test';
import { fileURLToPath } from 'node:url';

const selector = fileURLToPath(new URL('../smart-test-select.mjs', import.meta.url));
const appTest = 'tests/Ziwa.App.Tests/PhotoTests.Selection.cs';
const source = 'public sealed partial class PhotoTests { [AvaloniaFact] public void Select() {} }';

function repository(t) {
  const cwd = mkdtempSync(join(tmpdir(), 'ziwa-test-selection-'));
  t.after(() => rmSync(cwd, { recursive: true, force: true }));
  const env = { ...process.env };
  for (const key of Object.keys(env)) {
    if (key.startsWith('GIT_') || key.startsWith('GITHUB_')) delete env[key];
  }
  const run = (file, args, extra = {}) => execFileSync(file, args, {
    cwd, encoding: 'utf8', env: { ...env, ...extra }, stdio: ['ignore', 'pipe', 'pipe'],
  }).trim();
  const git = (...args) => run('git', args);
  const write = (file, text = '') => {
    const path = join(cwd, file);
    mkdirSync(dirname(path), { recursive: true });
    writeFileSync(path, text);
    return path;
  };
  git('init', '-q');
  write('.gitignore', 'ignored/\n');
  write(appTest, source);
  write('src/Ziwa.App/Screen.cs', 'original');
  // Tree objects give real Git diffs without commits or a configured author.
  const tree = () => {
    git('add', '-A');
    return git('write-tree');
  };
  const base = tree();
  return {
    write, git,
    deleteFile: (file) => unlinkSync(join(cwd, file)),
    local: () => run(process.execPath, [selector, '--working-tree', '--base', base]),
    ci: (...args) => {
      const head = tree();
      const output = write('ignored/output');
      run(process.execPath, [selector, '--base', base, '--head', head, '--github-output', ...args],
        { GITHUB_OUTPUT: output });
      return Object.fromEntries(readFileSync(output, 'utf8').trim().split(/\r?\n/).map(line => line.split('=')));
    },
  };
}

test('local changes include staged, unstaged and untracked files without narrowing source coverage', (t) => {
  const repo = repository(t);
  repo.write(appTest, `${source}\n// changed`);
  repo.git('add', '--', appTest);
  repo.write('src/Ziwa.App/Screen.cs', 'edited');
  repo.write('tests/Ziwa.App.Tests/NewTests.cs', 'public class NewTests { [Fact] public void Test() {} }');
  repo.write('docs/دليل العمل.md');
  repo.write('ignored/Other.cs');
  const text = repo.local();
  assert.match(text, /changed files: 4\b/);
  assert.match(text, /دليل العمل/);
  assert.doesNotMatch(text, /Other.cs/);
  assert.match(text, /app: true\r?\n/);
  assert.match(text, /dotnet test tests\/Ziwa.App.Tests -c Release --filter "FullyQualifiedName~NewTests\|FullyQualifiedName~PhotoTests"/);
  assert.equal(repo.ci().app_filter, '');
});

test('partial test class is selected from the requested tree; helpers widen coverage', (t) => {
  const repo = repository(t);
  repo.write(appTest, `${source}\n// changed`);
  assert.equal(repo.ci().app_filter, 'FullyQualifiedName~PhotoTests');
  repo.write('tests/Ziwa.App.Tests/TestAppBuilder.cs', 'public class TestAppBuilder {}');
  const output = repo.ci();
  assert.equal(output.run_app, 'true');
  assert.equal(output.app_filter, '');
});

test('deleted tests do not produce non-existent class filters', (t) => {
  const repo = repository(t);
  repo.deleteFile(appTest);
  assert.doesNotMatch(repo.local(), /FullyQualifiedName/);
  const output = repo.ci();
  assert.equal(output.run_app, 'true');
  assert.equal(output.app_filter, '');
});

test('Windows-only change does not suppress a concurrent cross-platform UI test', (t) => {
  const repo = repository(t);
  repo.write('src/Ziwa.Platform.Windows/Printer.cs');
  assert.equal(repo.ci().run_linux_app, 'false');
  repo.write(appTest, `${source}\n// changed`);
  assert.equal(repo.ci().run_linux_app, 'true');
});

test('agent resources do not invoke .NET; force-full still selects all projects', (t) => {
  const repo = repository(t);
  assert.match(repo.local(), /mode=skip /);
  repo.write('.agents/skills/example/SKILL.md');
  repo.write('AGENTS.md');
  assert.equal(repo.ci().run_dotnet, 'false');
  const all = repo.ci('--full');
  for (const suite of ['domain', 'application', 'infrastructure', 'rendering', 'app', 'linux_app']) {
    assert.equal(all[`run_${suite}`], 'true');
  }
});
