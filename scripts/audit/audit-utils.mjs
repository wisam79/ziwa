import { existsSync, readdirSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

export const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..');
export const APP_DIR = join(ROOT, 'src', 'Ziwa.App');
export const TOKENS_PATH = join(APP_DIR, 'Themes', 'Tokens.axaml');
export const HEADLESS_TESTS_DIR = join(ROOT, 'tests', 'Ziwa.App.Tests');

export function createReporter() {
  const errors = [];
  const warnings = [];

  function report(severity, ruleId, relPath, line, message, fixHint, rawLines) {
    if (rawLines && isSuppressed(rawLines, line, ruleId)) return;
    const item = { severity, ruleId, file: relPath, line, message, fixHint };
    if (severity === 'error') {
      errors.push(item);
    } else {
      warnings.push(item);
    }
  }

  return { errors, warnings, report };
}

export function toRel(absPath) {
  return absPath.slice(ROOT.length + 1).replace(/\\/g, '/');
}

export function walkFiles(dir, predicate, results = []) {
  if (!existsSync(dir)) return results;
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    if (entry.name === 'bin' || entry.name === 'obj' || entry.name === '.git') continue;
    const full = join(dir, entry.name);
    if (entry.isDirectory()) {
      walkFiles(full, predicate, results);
    } else if (entry.isFile() && predicate(full)) {
      results.push(full);
    }
  }
  return results;
}

export function lineNumberAt(text, index) {
  if (index <= 0) return 1;
  let line = 1;
  for (let i = 0; i < index && i < text.length; i += 1) {
    if (text.charCodeAt(i) === 10) line += 1;
  }
  return line;
}

export function stripXmlCommentsPreservingLines(text) {
  return text.replace(/<!--[\s\S]*?-->/g, (comment) =>
    comment.replace(/[^\r\n]/g, ' '),
  );
}

export function isSuppressed(rawLines, lineNum, ruleId) {
  const candidates = [rawLines[lineNum - 1] ?? '', rawLines[lineNum - 2] ?? ''];
  for (const line of candidates) {
    const match = line.match(/avalonia-audit-ignore:\s*([^\s*->]+)/i);
    if (match) {
      const target = match[1].trim();
      if (target === 'all' || target === ruleId) return true;
    }
  }
  return false;
}

/**
 * Quote-aware XML/AXAML tag tokenizer (handles '>' inside Style Selector="..." cleanly).
 */
export function tokenizeAxamlTags(text) {
  const tokens = [];
  let i = 0;
  const len = text.length;
  while (i < len) {
    const lt = text.indexOf('<', i);
    if (lt === -1) break;
    if (text.startsWith('<?', lt) || text.startsWith('<!', lt)) {
      const gt = text.indexOf('>', lt + 2);
      i = gt === -1 ? len : gt + 1;
      continue;
    }
    const isClosing = text[lt + 1] === '/';
    let cursor = isClosing ? lt + 2 : lt + 1;
    let nameEnd = cursor;
    while (nameEnd < len && /[A-Za-z0-9_.:-]/.test(text[nameEnd])) {
      nameEnd += 1;
    }
    const tagName = text.slice(cursor, nameEnd);
    if (!tagName) {
      i = lt + 1;
      continue;
    }
    let quote = null;
    cursor = nameEnd;
    while (cursor < len) {
      const ch = text[cursor];
      if (quote) {
        if (ch === quote) quote = null;
      } else if (ch === '"' || ch === "'") {
        quote = ch;
      } else if (ch === '>') {
        break;
      }
      cursor += 1;
    }
    if (cursor >= len) break;
    const rawTag = text.slice(lt, cursor + 1);
    const isSelfClosing = !isClosing && cursor > lt && text[cursor - 1] === '/';
    const attrs = text.slice(nameEnd, isSelfClosing ? cursor - 1 : cursor);
    tokens.push({
      tagName,
      isClosing,
      isSelfClosing,
      attrs,
      start: lt,
      end: cursor + 1,
      rawTag,
    });
    i = cursor + 1;
  }
  return tokens;
}

export function getAttr(attrs, name) {
  const escaped = name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const m = attrs.match(new RegExp(`(?:^|\\s)${escaped}\\s*=\\s*"([^"]*)"`));
  return m ? m[1] : null;
}

export function extractMethodBodyAfterIndex(text, startIndex) {
  const openBrace = text.indexOf('{', startIndex);
  if (openBrace === -1) return null;
  let depth = 0;
  let inString = false;
  let inChar = false;
  for (let i = openBrace; i < text.length; i += 1) {
    const ch = text[i];
    const prev = i > 0 ? text[i - 1] : '';
    if (inString) {
      if (ch === '"' && prev !== '\\') inString = false;
      continue;
    }
    if (inChar) {
      if (ch === "'" && prev !== '\\') inChar = false;
      continue;
    }
    if (ch === '"') {
      inString = true;
    } else if (ch === "'") {
      inChar = true;
    } else if (ch === '{') {
      depth += 1;
    } else if (ch === '}') {
      depth -= 1;
      if (depth === 0) {
        return text.slice(openBrace, i + 1);
      }
    }
  }
  return null;
}
