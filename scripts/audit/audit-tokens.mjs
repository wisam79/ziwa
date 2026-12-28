import { existsSync, readFileSync } from 'node:fs';
import {
  TOKENS_PATH,
  lineNumberAt,
  stripXmlCommentsPreservingLines,
  toRel,
} from './audit-utils.mjs';

export function checkTokensParity(report) {
  if (!existsSync(TOKENS_PATH)) {
    report(
      'error',
      'tokens-theme-parity',
      toRel(TOKENS_PATH),
      1,
      'ملف Tokens.axaml غير موجود.',
      'أعد إنشاء src/Ziwa.App/Themes/Tokens.axaml مع قاموسي Light وDark.',
    );
    return { themeKeys: new Set(), lightCount: 0, darkCount: 0 };
  }

  const raw = readFileSync(TOKENS_PATH, 'utf8');
  const rawLines = raw.split(/\r?\n/);
  const stripped = stripXmlCommentsPreservingLines(raw);
  const rel = toRel(TOKENS_PATH);

  const lightMatch = stripped.match(/<ResourceDictionary\s+x:Key="Light"[^>]*>([\s\S]*?)<\/ResourceDictionary>/);
  const darkMatch = stripped.match(/<ResourceDictionary\s+x:Key="Dark"[^>]*>([\s\S]*?)<\/ResourceDictionary>/);

  if (!lightMatch || !darkMatch) {
    report(
      'error',
      'tokens-theme-parity',
      rel,
      1,
      'قاموسا ThemeDictionaries (Light وDark) غير مكتملين في Tokens.axaml.',
      'تأكد من وجود <ResourceDictionary x:Key="Light"> و<ResourceDictionary x:Key="Dark">.',
      rawLines,
    );
    return { themeKeys: new Set(), lightCount: 0, darkCount: 0 };
  }

  const extractKeys = (block, blockStart) => {
    const map = new Map();
    for (const m of block.matchAll(/x:Key="([^"]+)"/g)) {
      map.set(m[1], lineNumberAt(stripped, blockStart + m.index));
    }
    return map;
  };

  const lightKeys = extractKeys(lightMatch[1], lightMatch.index);
  const darkKeys = extractKeys(darkMatch[1], darkMatch.index);

  for (const [k, line] of lightKeys) {
    if (!darkKeys.has(k)) {
      report(
        'error',
        'tokens-theme-parity',
        rel,
        line,
        `المفتاح "${k}" موجود في ثيم Light ومفقود في ثيم Dark.`,
        `أضف x:Key="${k}" إلى قاموس Dark في Tokens.axaml.`,
        rawLines,
      );
    }
  }
  for (const [k, line] of darkKeys) {
    if (!lightKeys.has(k)) {
      report(
        'error',
        'tokens-theme-parity',
        rel,
        line,
        `المفتاح "${k}" موجود في ثيم Dark ومفقود في ثيم Light.`,
        `أضف x:Key="${k}" إلى قاموس Light في Tokens.axaml.`,
        rawLines,
      );
    }
  }

  return {
    themeKeys: new Set([...lightKeys.keys(), ...darkKeys.keys()]),
    lightCount: lightKeys.size,
    darkCount: darkKeys.size,
  };
}
