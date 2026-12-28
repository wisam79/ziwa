#!/usr/bin/env node
/**
 * code-size-gate.mjs — بوابة حدّ حجم الملفات البرمجية في Ziwa Studio (<= 500 سطر)
 *
 * الاستخدام:
 *   node scripts/code-size-gate.mjs
 *   node scripts/code-size-gate.mjs --max=500
 */
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { dirname, extname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const TARGET_DIRS = ['src', 'tests', 'scripts'];
const EXTENSIONS = new Set(['.cs', '.axaml', '.mjs']);
const SKIP_DIRS = new Set(['bin', 'obj', 'node_modules', '.git']);

const maxArg = process.argv.find((arg) => arg.startsWith('--max='));
const parsedMax = maxArg ? Number.parseInt(maxArg.slice('--max='.length), 10) : 500;
const MAX_LINES = Number.isFinite(parsedMax) && parsedMax > 0 ? parsedMax : 500;

function toRel(absPath) {
  return absPath.slice(ROOT.length + 1).replace(/\\/g, '/');
}

function walkSourceFiles(dir, results = []) {
  if (!existsSync(dir)) return results;
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (SKIP_DIRS.has(entry.name)) continue;
    const full = join(dir, entry.name);
    if (entry.isDirectory()) {
      walkSourceFiles(full, results);
    } else if (
      entry.isFile() &&
      EXTENSIONS.has(extname(entry.name).toLowerCase()) &&
      !entry.name.endsWith('.g.cs')
    ) {
      results.push(full);
    }
  }
  return results;
}

function countLines(filePath) {
  const content = readFileSync(filePath, 'utf8');
  if (content.length === 0) return 0;
  const normalized = content.endsWith('\n') ? content.slice(0, -1) : content;
  return normalized.length === 0 ? 0 : normalized.split(/\r?\n/).length;
}

function main() {
  const files = TARGET_DIRS.flatMap((rel) => walkSourceFiles(join(ROOT, rel)));
  const violations = [];
  let maxSeen = 0;
  let largestFile = '';

  for (const filePath of files) {
    const lines = countLines(filePath);
    const rel = toRel(filePath);
    if (lines > maxSeen) {
      maxSeen = lines;
      largestFile = rel;
    }
    if (lines > MAX_LINES) {
      violations.push({ file: rel, lines });
    }
  }

  violations.sort((a, b) => b.lines - a.lines);

  console.log(`📏 بوابة حجم الملفات (الحد الأقصى: ${MAX_LINES} سطر)`);
  console.log(`  · عدد الملفات المفحوصة: ${files.length}`);
  console.log(`  · أكبر ملف: ${largestFile} (${maxSeen} سطر)`);

  if (violations.length > 0) {
    console.error(`\n❌ تم العثور على ${violations.length} ملف يتجاوز الحد الأقصى (${MAX_LINES} سطر):`);
    for (const v of violations) {
      console.error(`  - ${v.lines} سطر: ${v.file}`);
    }
    process.exit(1);
  }

  console.log(`  ✅ جميع الملفات (${files.length}) ضمن الحد الأقصى (${MAX_LINES} سطر).`);
}

main();
