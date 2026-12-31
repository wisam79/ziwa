import { existsSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import {
  TOKENS_PATH,
  getAttr,
  lineNumberAt,
  stripXmlCommentsPreservingLines,
  toRel,
  tokenizeAxamlTags,
} from './audit-utils.mjs';

export function auditAxamlFiles(axamlFiles, themeKeys, report) {
  const hexRegex = /(?:^|[\s"'=,(])(#(?:[0-9A-Fa-f]{8}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{4}|[0-9A-Fa-f]{3}))(?=["'\s,;})]|$)/g;
  const staticResRegex = /\{StaticResource\s+([A-Za-z0-9_]+)\}/g;

  for (const filePath of axamlFiles) {
    const raw = readFileSync(filePath, 'utf8');
    const rawLines = raw.split(/\r?\n/);
    const stripped = stripXmlCommentsPreservingLines(raw);
    const rel = toRel(filePath);
    const isTokens = resolve(filePath) === resolve(TOKENS_PATH);
    const isView = rel.startsWith('src/Ziwa.App/Views/');

    if (!isTokens) {
      for (const m of stripped.matchAll(hexRegex)) {
        const line = lineNumberAt(stripped, m.index + m[0].indexOf('#'));
        report(
          'error',
          'no-raw-hex',
          rel,
          line,
          `لون Hex خام "${m[1]}" خارج Tokens.axaml.`,
          'استبدل اللون بتوكن {DynamicResource Ziwa...Brush} من Tokens.axaml.',
          rawLines,
        );
      }

      for (const m of stripped.matchAll(staticResRegex)) {
        const key = m[1];
        if (themeKeys.has(key)) {
          const line = lineNumberAt(stripped, m.index);
          report(
            'error',
            'no-static-theme-resource',
            rel,
            line,
            `استخدام StaticResource مع مفتاح ثيم "${key}" يجمّد اللون عند تبديل Light/Dark.`,
            `استبدلها بـ {DynamicResource ${key}}.`,
            rawLines,
          );
        }
      }
    }

    if (isView && !/\bx:DataType\s*=/.test(stripped)) {
      report(
        'error',
        'compiled-bindings-view-datatype',
        rel,
        1,
        'ملف View يفتقد التصريح الإلزامي x:DataType للربط المصرّف.',
        'أضف x:DataType="vm:..." على العنصر الجذري في الملف.',
        rawLines,
      );
    }

    for (const m of stripped.matchAll(/ReflectionBinding|x:CompileBindings\s*=\s*"False"/g)) {
      const line = lineNumberAt(stripped, m.index);
      report(
        'error',
        'no-reflection-binding',
        rel,
        line,
        `تم استخدام "${m[0]}" مما يعطّل الربط المصرّف (CompiledBindings).`,
        'استعمل {Binding ...} مع x:DataType أو استنتاج النوع في Avalonia 11.3.',
        rawLines,
      );
    }

    const tokens = tokenizeAxamlTags(stripped);
    const tagStack = [];
    const buttonStack = [];

    for (const tok of tokens) {
      if (!tok.isClosing) {
        const line = lineNumberAt(stripped, tok.start);

        if (tok.tagName === 'DataTemplate' && !/\bx:DataType\s*=/.test(tok.attrs)) {
          report(
            'error',
            'compiled-bindings-datatemplate-datatype',
            rel,
            line,
            '<DataTemplate> يفتقد سمة x:DataType للربط المصرّف.',
            'أضف x:DataType="..." على وسم <DataTemplate>.',
            rawLines,
          );
        }

        if (tok.tagName === 'ListBox') {
          const hasExplicitHeight =
            getAttr(tok.attrs, 'Height') !== null || getAttr(tok.attrs, 'MaxHeight') !== null;
          let constrainedAncestor = null;
          for (let idx = tagStack.length - 1; idx >= 0; idx -= 1) {
            const anc = tagStack[idx];
            if (anc.tagName === 'Grid' || anc.tagName === 'DockPanel') {
              constrainedAncestor = anc.tagName;
              break;
            }
            if (anc.hasExplicitHeight) {
              constrainedAncestor = anc.tagName;
              break;
            }
            if (anc.tagName === 'StackPanel') {
              if (!hasExplicitHeight) {
                report(
                  'warn',
                  'unconstrained-listbox-in-stackpanel',
                  rel,
                  line,
                  '<ListBox> داخل <StackPanel> بلا ارتفاع مقيد (Height/MaxHeight) يعطّل افتراضية VirtualizingStackPanel.',
                  'انقل ListBox إلى صف Grid بارتفاع "*" أو DockPanel، أو حدّد MaxHeight صريحاً.',
                  rawLines,
                );
              }
              break;
            }
          }
          void constrainedAncestor;
        }

        const parentFlow =
          tagStack.length > 0 ? tagStack[tagStack.length - 1].effectiveFlow : 'Unspecified';
        const ownFlow = getAttr(tok.attrs, 'FlowDirection');
        const effectiveFlow = ownFlow ?? parentFlow;

        if (isView && tok.tagName === 'ContextMenu' && parentFlow === 'LeftToRight' && ownFlow !== 'RightToLeft') {
          report(
            'warn',
            'contextmenu-in-ltr-island',
            rel,
            line,
            '<ContextMenu> داخل حاوية FlowDirection="LeftToRight" بدون إعادة ضبط FlowDirection="RightToLeft".',
            'أضف FlowDirection="RightToLeft" على <ContextMenu>.',
            rawLines,
          );
        }

        if (isView && tok.tagName === 'Button') {
          buttonStack.push({
            line,
            attrs: tok.attrs,
            hasContentAttr: getAttr(tok.attrs, 'Content') !== null,
            hasPathIcon: false,
            hasTextLabel: false,
          });
        } else if (buttonStack.length > 0) {
          const curBtn = buttonStack[buttonStack.length - 1];
          if (
            tok.tagName === 'PathIcon' ||
            tok.tagName === 'FluentIcon' ||
            tok.tagName === 'ic:FluentIcon' ||
            tok.tagName === 'SymbolIcon' ||
            tok.tagName === 'ic:SymbolIcon'
          ) {
            curBtn.hasPathIcon = true;
          }
          if (tok.tagName === 'TextBlock' || tok.tagName === 'TextBox' || tok.tagName === 'AccessText') {
            curBtn.hasTextLabel = true;
          }
        }

        if (!tok.isSelfClosing) {
          const hasExplicitHeight =
            getAttr(tok.attrs, 'Height') !== null || getAttr(tok.attrs, 'MaxHeight') !== null;
          tagStack.push({ tagName: tok.tagName, effectiveFlow, hasExplicitHeight });
        }
      } else {
        if (isView && tok.tagName === 'Button' && buttonStack.length > 0) {
          const btn = buttonStack.pop();
          if (btn.hasPathIcon && !btn.hasContentAttr && !btn.hasTextLabel) {
            const hasTip = getAttr(btn.attrs, 'ToolTip.Tip') !== null;
            const hasA11y = getAttr(btn.attrs, 'AutomationProperties.Name') !== null;
            if (!hasTip || !hasA11y) {
              const missing = [!hasTip ? 'ToolTip.Tip' : null, !hasA11y ? 'AutomationProperties.Name' : null]
                .filter(Boolean)
                .join(' و');
              report(
                'warn',
                'icon-button-a11y',
                rel,
                btn.line,
                `زر أيقوني يفتقد ${missing}.`,
                'أضف ToolTip.Tip="..." وAutomationProperties.Name="..." بالعربية.',
                rawLines,
              );
            }
          }
        }

        while (tagStack.length > 0) {
          const top = tagStack.pop();
          if (top.tagName === tok.tagName) break;
        }
      }
    }

    if (isView && /ExtendClientAreaToDecorationsHint\s*=\s*"True"/.test(stripped)) {
      const codeBehind = `${filePath}.cs`;
      if (!existsSync(codeBehind) || !/\bOffScreenMargin\b/.test(readFileSync(codeBehind, 'utf8'))) {
        report(
          'error',
          'extended-chrome-offscreen-margin',
          rel,
          1,
          'النافذة تفعّل ExtendClientAreaToDecorationsHint="True" دون تعويض OffScreenMargin في الكود الخلفي.',
          'أضف تعويض Padding = WindowState == WindowState.Maximized ? OffScreenMargin : default في OnPropertyChanged.',
          rawLines,
        );
      }
    }
  }
}
