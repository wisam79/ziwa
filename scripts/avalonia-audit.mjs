#!/usr/bin/env node
/**
 * avalonia-audit.mjs — فاحص آلي ثابت لقواعد Avalonia UI 11.3 في Ziwa Studio
 *
 * الاستخدام:
 *   node scripts/avalonia-audit.mjs
 *   node scripts/avalonia-audit.mjs --strict
 *   node scripts/avalonia-audit.mjs --json
 */
import { auditAxamlFiles } from './audit/audit-axaml.mjs';
import { auditAppCsharpFiles, auditHeadlessTests } from './audit/audit-csharp.mjs';
import { checkTokensParity } from './audit/audit-tokens.mjs';
import {
  APP_DIR,
  HEADLESS_TESTS_DIR,
  createReporter,
  walkFiles,
} from './audit/audit-utils.mjs';

const STRICT = process.argv.includes('--strict');
const JSON_OUTPUT = process.argv.includes('--json');

function main() {
  const { errors, warnings, report } = createReporter();
  const axamlFiles = walkFiles(APP_DIR, (p) => p.endsWith('.axaml'));
  const csAppFiles = walkFiles(APP_DIR, (p) => p.endsWith('.cs'));
  const testFiles = walkFiles(HEADLESS_TESTS_DIR, (p) => p.endsWith('.cs'));

  const { themeKeys, lightCount, darkCount } = checkTokensParity(report);
  auditAxamlFiles(axamlFiles, themeKeys, report);
  auditAppCsharpFiles(csAppFiles, report);
  auditHeadlessTests(testFiles, report);

  const failed = errors.length > 0 || (STRICT && warnings.length > 0);
  const stats = {
    axamlFiles: axamlFiles.length,
    appCsharpFiles: csAppFiles.length,
    headlessTestFiles: testFiles.length,
    themeLightKeys: lightCount,
    themeDarkKeys: darkCount,
    errors: errors.length,
    warnings: warnings.length,
    strict: STRICT,
  };

  if (JSON_OUTPUT) {
    console.log(JSON.stringify({ stats, errors, warnings }, null, 2));
    process.exit(failed ? 1 : 0);
  }

  console.log('🔍 فاحص قواعد Avalonia UI 11.3 (Ziwa avalonia-audit)');
  console.log(
    `  · ملفات مفحوصة: ${stats.axamlFiles} AXAML · ${stats.appCsharpFiles} C# (App) · ${stats.headlessTestFiles} C# (Headless Tests)`,
  );
  console.log(`  · مفاتيح الثيم (Tokens.axaml): Light=${lightCount}, Dark=${darkCount}`);

  if (errors.length > 0) {
    console.error(`\n❌ أخطاء (${errors.length}):`);
    for (const item of errors) {
      console.error(`  - ${item.file}:${item.line} [${item.ruleId}] ${item.message}`);
      console.error(`    ↳ الحل: ${item.fixHint}`);
    }
  }

  if (warnings.length > 0) {
    console.warn(`\n⚠️ تنبيهات (${warnings.length}):`);
    for (const item of warnings) {
      console.warn(`  - ${item.file}:${item.line} [${item.ruleId}] ${item.message}`);
      console.warn(`    ↳ الحل: ${item.fixHint}`);
    }
  }

  if (failed) {
    console.error(
      STRICT
        ? '\n❌ فشل الفاحص في الوضع الصارم (--strict) بسبب وجود أخطاء أو تنبيهات.'
        : '\n❌ فشل الفاحص بسبب وجود أخطاء في قواعد Avalonia.',
    );
    process.exit(1);
  }

  console.log(
    warnings.length === 0
      ? '\n  ✅ جميع قواعد Avalonia UI 11.3 سليمة بلا أخطاء أو تنبيهات.'
      : `\n  ✅ صفر أخطاء حرجة (مع ${warnings.length} تنبيه إرشادي؛ مرّر --strict لتشديدها).`,
  );
}

main();
