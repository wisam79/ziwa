#!/usr/bin/env node
/**
 * smart-test-select.mjs — Smart affected-only test suite selection for Ziwa Studio CI & Release.
 *
 * Usage:
 *   node scripts/smart-test-select.mjs [--base <ref>] [--head <ref>] [--full] [--github-output]
 *   node scripts/smart-test-select.mjs --working-tree [--base <ref>]
 */
import { execFileSync } from 'node:child_process';
import { appendFileSync, existsSync, readFileSync } from 'node:fs';
import { basename } from 'node:path';

const ALL_SUITES = ['domain', 'rendering', 'application', 'infrastructure', 'app'];
const ZERO_SHA = /^0+$/;

function getArg(flag, fallback = null) {
  const idx = process.argv.indexOf(flag);
  return idx >= 0 && idx + 1 < process.argv.length ? process.argv[idx + 1] : fallback;
}

function runGit(args) {
  return execFileSync('git', args, { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
}

// A null head compares the base tree with the index and working copy together.
function revisions(base, head) {
  return head === null ? [base] : [base, head];
}

function isVersionOnlyBuildPropsChange(base, head) {
  try {
    const diff = runGit(['diff', '-U0', ...revisions(base, head), '--', 'Directory.Build.props']);
    if (!diff) return false;
    const changedLines = diff
      .split(/\r?\n/)
      .filter((l) => (l.startsWith('+') || l.startsWith('-')) && !l.startsWith('+++') && !l.startsWith('---'));
    return changedLines.length > 0 && changedLines.every((l) => /<[\/]?Version>/.test(l));
  } catch {
    return false;
  }
}

function getChangedFiles(base, head) {
  if (!base || ZERO_SHA.test(base)) {
    return null;
  }
  try {
    // Include both sides of cross-project renames. NUL preserves spaces and Arabic filenames.
    const tracked = runGit(['diff', '--name-only', '--no-renames', '-z', ...revisions(base, head), '--']);
    const added = head === null ? runGit(['ls-files', '--others', '--exclude-standard', '-z']) : '';
    return [...new Set((tracked + added).split('\0').filter(Boolean))].sort();
  } catch (error) {
    if (head === null) throw error;
    return null;
  }
}

function testClass(file, head) {
  const name = basename(file, '.cs').split('.')[0];
  if (!file.endsWith('.cs') || !/^[A-Za-z_]\w*Tests$/.test(name)) return null;
  try {
    const source = head === null ? readFileSync(file, 'utf8') : runGit(['show', `${head}:${file}`]);
    // Helpers, deleted files and ambiguous class names require the entire suite.
    const classes = [...source.matchAll(/^\s*public\s+(?:(?:sealed|partial)\s+)*class\s+(\w+)/gm)];
    return classes.length === 1 && classes[0][1] === name && /\[(?:Avalonia)?(?:Fact|Theory)\b/.test(source)
      ? name : null;
  } catch {
    return null;
  }
}

function isNonRuntimeFile(file) {
  const lower = file.toLowerCase();
  if (lower.startsWith('docs/') || lower.startsWith('changelog/') || lower.startsWith('.agents/') || lower.startsWith('installer/')) {
    return true;
  }
  if (lower.endsWith('.md') || lower === 'changelog.md' || lower === 'readme.md') {
    return true;
  }
  if (lower.startsWith('scripts/') && lower.endsWith('.mjs')) {
    return true;
  }
  return false;
}

function computeSelection(base, head, forceFull) {
  const suites = Object.fromEntries(ALL_SUITES.map((s) => [s, false]));
  const testOnlyClasses = Object.fromEntries(ALL_SUITES.map((s) => [s, new Set()]));
  const broadSuites = new Set();

  if (forceFull) {
    for (const s of ALL_SUITES) {
      suites[s] = true;
      broadSuites.add(s);
    }
    return { mode: 'full', reason: 'forced via --full', changedFiles: [], suites, broadSuites, testOnlyClasses };
  }

  const changedFiles = getChangedFiles(base, head);
  if (changedFiles === null) {
    for (const s of ALL_SUITES) {
      suites[s] = true;
      broadSuites.add(s);
    }
    return { mode: 'full', reason: 'base ref unavailable or initial commit', changedFiles: [], suites, broadSuites, testOnlyClasses };
  }

  if (changedFiles.length === 0) {
    return { mode: 'skip', reason: 'no file differences', changedFiles, suites, broadSuites, testOnlyClasses };
  }

  const markBroad = (...names) => {
    for (const name of names) {
      suites[name] = true;
      broadSuites.add(name);
    }
  };

  let allNonRuntime = true;
  let linuxAppTouched = false;
  let windowsOnlyTouched = false;

  for (const file of changedFiles) {
    if (isNonRuntimeFile(file)) {
      continue;
    }

    allNonRuntime = false;

    if (file === 'Directory.Packages.props' || file === 'Ziwa.sln' || file.startsWith('.github/workflows/')) {
      markBroad(...ALL_SUITES);
      linuxAppTouched = true;
      continue;
    }

    if (file === 'Directory.Build.props') {
      if (!isVersionOnlyBuildPropsChange(base, head)) {
        markBroad(...ALL_SUITES);
        linuxAppTouched = true;
      }
      continue;
    }

    if (file.startsWith('src/Ziwa.Domain/')) {
      markBroad(...ALL_SUITES);
      linuxAppTouched = true;
    } else if (file.startsWith('src/Ziwa.Application/')) {
      markBroad('application', 'infrastructure', 'app');
      linuxAppTouched = true;
    } else if (file.startsWith('src/Ziwa.Rendering/')) {
      markBroad('rendering', 'infrastructure');
      if (file.endsWith('/SceneRenderer.cs') || file.includes('/Scene/') || file.includes('/Typography/')) {
        markBroad('app');
        linuxAppTouched = true;
      }
    } else if (file.startsWith('src/Ziwa.Infrastructure/')) {
      markBroad('infrastructure');
      if (file.includes('DependencyInjection/') || file.includes('/Updates/') || file.includes('/Ai/')) {
        markBroad('app');
        linuxAppTouched = true;
      }
    } else if (file.startsWith('src/Ziwa.Platform.Windows/')) {
      markBroad('app');
      windowsOnlyTouched = true;
    } else if (file.startsWith('src/Ziwa.App/')) {
      markBroad('app');
      linuxAppTouched = true;
    } else if (file.startsWith('tests/Ziwa.')) {
      const m = file.match(/^tests\/Ziwa\.(Domain|Rendering|Application|Infrastructure|App)\.Tests\/(.+)$/);
      if (m) {
        const suite = m[1].toLowerCase();
        suites[suite] = true;
        if (suite === 'app') linuxAppTouched = true;
        const className = testClass(file, head);
        if (className) {
          testOnlyClasses[suite].add(className);
        } else {
          broadSuites.add(suite);
        }
      } else {
        markBroad(...ALL_SUITES);
        linuxAppTouched = true;
      }
    } else {
      markBroad(...ALL_SUITES);
      linuxAppTouched = true;
    }
  }

  const anySuite = ALL_SUITES.some((s) => suites[s]);
  const mode = !anySuite ? (allNonRuntime ? 'skip-docs' : 'build-only') : 'affected';
  const reason = mode === 'skip-docs'
    ? 'only docs/agent resources/scripts/installer files changed'
    : mode === 'build-only'
      ? 'version-only build props change'
      : 'dependency-aware affected suite selection';

  const runLinuxApp = suites.app && (linuxAppTouched || !windowsOnlyTouched);
  return { mode, reason, changedFiles, suites, broadSuites, testOnlyClasses, runLinuxApp };
}

function buildFilter(suite, broadSuites, testOnlyClasses) {
  if (broadSuites.has(suite) || testOnlyClasses[suite].size === 0) {
    return '';
  }
  return [...testOnlyClasses[suite]].sort().map((c) => `FullyQualifiedName~${c}`).join('|');
}

function printLocalSuggestions(res) {
  console.log('  · الملفات المحلية (مقارنة بالشجرة المرجعية، بما فيها الملفات الجديدة):');
  for (const file of res.changedFiles) console.log(`    ${JSON.stringify(file)}`);
  if (!ALL_SUITES.some((s) => res.suites[s])) return;

  console.log('\nاقتراحات من أصناف الاختبار المعدّلة فقط، لم تُشغّل. تغطية CI أعلاه قد تكون أوسع.');
  for (const suite of ALL_SUITES) {
    if (!res.suites[suite]) continue;
    const filter = buildFilter(suite, new Set(), res.testOnlyClasses);
    const project = `tests/Ziwa.${suite[0].toUpperCase()}${suite.slice(1)}.Tests`;
    if (filter) {
      console.log(`dotnet test ${project} -c Release --filter "${filter}"`);
    } else {
      console.log(`  · ${project}: اختر اختبارًا مرتبطًا بالمصدر؛ لا يوجد صنف معدّل مؤكّد.`);
    }
  }
}

function main() {
  const local = process.argv.includes('--working-tree');
  if (local && ['--head', '--full', '--github-output'].some((flag) => process.argv.includes(flag))) {
    throw new Error('--working-tree supports only an optional --base <ref>');
  }
  const base = getArg('--base', local ? 'HEAD' : 'HEAD~1');
  const head = local ? null : getArg('--head', 'HEAD');
  const forceFull = process.argv.includes('--full');
  const writeGithub = process.argv.includes('--github-output');

  const res = computeSelection(base, head, forceFull);
  const runDotnet = res.mode === 'full' || res.mode === 'affected';
  const runLinuxApp = res.runLinuxApp ?? res.suites.app;

  const outputs = {
    mode: res.mode,
    run_dotnet: String(runDotnet),
    run_domain: String(res.suites.domain),
    run_rendering: String(res.suites.rendering),
    run_application: String(res.suites.application),
    run_infrastructure: String(res.suites.infrastructure),
    run_app: String(res.suites.app),
    run_linux_app: String(runLinuxApp),
    domain_filter: buildFilter('domain', res.broadSuites, res.testOnlyClasses),
    rendering_filter: buildFilter('rendering', res.broadSuites, res.testOnlyClasses),
    application_filter: buildFilter('application', res.broadSuites, res.testOnlyClasses),
    infrastructure_filter: buildFilter('infrastructure', res.broadSuites, res.testOnlyClasses),
    app_filter: buildFilter('app', res.broadSuites, res.testOnlyClasses),
  };

  console.log(`🎯 Smart Test Select — mode=${res.mode} (${res.reason})`);
  console.log(`  · changed files: ${res.changedFiles.length}`);
  console.log(`  · run_dotnet: ${outputs.run_dotnet}`);
  for (const s of ALL_SUITES) {
    const f = outputs[`${s}_filter`];
    console.log(`  · ${s}: ${outputs[`run_${s}`]}${f ? ` (filter: ${f})` : ''}`);
  }

  if (local) printLocalSuggestions(res);

  if (writeGithub && process.env.GITHUB_OUTPUT && existsSync(process.env.GITHUB_OUTPUT)) {
    const lines = Object.entries(outputs).map(([k, v]) => `${k}=${v}`).join('\n') + '\n';
    appendFileSync(process.env.GITHUB_OUTPUT, lines, 'utf8');
  }

  if (writeGithub && process.env.GITHUB_STEP_SUMMARY) {
    const summary = [
      '### 🎯 Smart Test Selection',
      `- **Mode:** \`${res.mode}\` (${res.reason})`,
      `- **Changed files:** ${res.changedFiles.length}`,
      `- **Suites:** ${ALL_SUITES.filter((s) => res.suites[s]).map((s) => `\`${s}\``).join(', ') || '_none (skipped)_'}`,
      '',
    ].join('\n');
    appendFileSync(process.env.GITHUB_STEP_SUMMARY, summary, 'utf8');
  }
}

main();
