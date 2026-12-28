import { readFileSync } from 'node:fs';
import {
  extractMethodBodyAfterIndex,
  lineNumberAt,
  toRel,
} from './audit-utils.mjs';

export function auditAppCsharpFiles(csFiles, report) {
  for (const filePath of csFiles) {
    const raw = readFileSync(filePath, 'utf8');
    const rawLines = raw.split(/\r?\n/);
    const rel = toRel(filePath);
    const isControl = rel.startsWith('src/Ziwa.App/Controls/');

    if (isControl && /:\s*TemplatedControl\b/.test(raw)) {
      for (const m of raw.matchAll(/\bDataContext\s*=\s*this\b/g)) {
        report(
          'error',
          'no-templated-datacontext-this',
          rel,
          lineNumberAt(raw, m.index),
          'تعيين DataContext = this داخل TemplatedControl يكسر وراثة سياق البيانات.',
          'احذفه واستخدم {TemplateBinding ...} داخل ControlTheme.',
          rawLines,
        );
      }
    }

    if (isControl) {
      for (const m of raw.matchAll(/\bWriteableBitmap\b/g)) {
        report(
          'error',
          'no-writeablebitmap-in-controls',
          rel,
          lineNumberAt(raw, m.index),
          'استخدام WriteableBitmap داخل عنصر تحكم في Controls/ يخالف مسار GPU السريع.',
          'استخدم ICustomDrawOperation + ISkiaSharpApiLeaseFeature بدل نسخ البكسل على CPU.',
          rawLines,
        );
      }
    }

    if (/\bISkiaSharpApiLeaseFeature\b/.test(raw)) {
      for (const m of raw.matchAll(/\.Lease\s*\(/g)) {
        const stmtStart = Math.max(
          raw.lastIndexOf(';', m.index),
          raw.lastIndexOf('{', m.index),
          raw.lastIndexOf('}', m.index),
        );
        const stmt = raw.slice(stmtStart + 1, m.index);
        if (!/\busing\b/.test(stmt)) {
          report(
            'error',
            'skia-lease-using',
            rel,
            lineNumberAt(raw, m.index),
            'استدعاء .Lease() على ISkiaSharpApiLeaseFeature بدون using.',
            'استخدم `using var lease = leaseFeature.Lease();` لضمان تحرير سطح الرسم فوراً.',
            rawLines,
          );
        }
      }

      if (isControl) {
        const hasSave = /\.Save\s*\(/.test(raw);
        const hasRestore = /\.Restore(?:ToCount)?\s*\(/.test(raw);
        if (!hasSave || !hasRestore) {
          report(
            'warn',
            'skia-canvas-save-restore',
            rel,
            1,
            'رسم Skia عبر ISkiaSharpApiLeaseFeature بدون حفظ/استعادة حالة اللوحة (Save / RestoreToCount).',
            'غلّف عمليات الرسم بـ `int save = canvas.Save(); try { ... } finally { canvas.RestoreToCount(save); }`.',
            rawLines,
          );
        }
      }
    }

    const attachMatch = raw.match(/\boverride\s+void\s+OnAttachedToVisualTree\b/);
    if (attachMatch && !/\boverride\s+void\s+OnDetachedFromVisualTree\b/.test(raw)) {
      report(
        'error',
        'visual-tree-attach-symmetry',
        rel,
        lineNumberAt(raw, attachMatch.index),
        'تجاوز OnAttachedToVisualTree بدون OnDetachedFromVisualTree متناظر قد يسبب تسرب ذاكرة.',
        'أضف override void OnDetachedFromVisualTree لفك الاشتراكات والمؤقتات.',
        rawLines,
      );
    }

    if (isControl) {
      const capMatch = raw.match(/\.Capture\s*\(/);
      if (capMatch && !/\bOnPointerCaptureLost\b|\bPointerCaptureLost\b/.test(raw)) {
        report(
          'warn',
          'pointer-capture-lost-handler',
          rel,
          lineNumberAt(raw, capMatch.index),
          'عنصر التحكم يلتقط المؤشر (.Capture) دون معالجة OnPointerCaptureLost.',
          'تجاوز OnPointerCaptureLost لإعادة ضبط حالة السحب/الفرشاة عند انقطاع الالتقاط.',
          rawLines,
        );
      }
    }
  }
}

export function auditHeadlessTests(testFiles, report) {
  for (const filePath of testFiles) {
    const raw = readFileSync(filePath, 'utf8');
    const rawLines = raw.split(/\r?\n/);
    const rel = toRel(filePath);

    for (const m of raw.matchAll(/\.CaptureRenderedFrame\s*\(/g)) {
      const stmtStart = Math.max(
        raw.lastIndexOf(';', m.index),
        raw.lastIndexOf('{', m.index),
        raw.lastIndexOf('}', m.index),
      );
      const stmt = raw.slice(stmtStart + 1, m.index);
      if (!/\busing\b/.test(stmt) && !/\.Dispose\s*\(/.test(raw)) {
        report(
          'error',
          'headless-frame-disposal',
          rel,
          lineNumberAt(raw, m.index),
          'استدعاء CaptureRenderedFrame() بدون using أو Dispose() يسرّب ذاكرة Skia الأصلية.',
          'استخدم `using var frame = window.CaptureRenderedFrame();`.',
          rawLines,
        );
      }
    }

    const themeAssign = raw.match(/RequestedThemeVariant\s*=/);
    if (themeAssign && !/\bfinally\b/.test(raw)) {
      report(
        'error',
        'headless-theme-isolation',
        rel,
        lineNumberAt(raw, themeAssign.index),
        'تعديل RequestedThemeVariant في اختبار Headless بدون كتلة finally لاستعادة الثيم السابق.',
        'احفظ previousTheme وأعد تعيينه داخل try { ... } finally { app.RequestedThemeVariant = previousTheme; }.',
        rawLines,
      );
    }

    for (const m of raw.matchAll(/\[(Fact|Theory)(?:\s*\([^)]*\))?\]/g)) {
      const body = extractMethodBodyAfterIndex(raw, m.index + m[0].length);
      if (body && (/\bnew\s+(?:MainWindow|Window)\b/.test(body) || /\.Show\s*\(/.test(body))) {
        report(
          'warn',
          'plain-fact-with-window',
          rel,
          lineNumberAt(raw, m.index),
          `اختبار [${m[1]}] ينشئ أو يعرض نافذة Avalonia بدون سمة [Avalonia${m[1]}].`,
          `استبدل [${m[1]}] بـ [Avalonia${m[1]}] لضمان التنفيذ داخل حلقة Dispatcher الخاصة بـ Headless.`,
          rawLines,
        );
      }
    }
  }
}
