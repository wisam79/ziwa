---
type: feat
scope: ui
related_files:
  - Directory.Packages.props:12
  - src/Ziwa.App/Ziwa.App.csproj:30
  - src/Ziwa.App/Themes/Icons.axaml:1
  - src/Ziwa.App/Themes/WorkspaceStyles.axaml:169
  - src/Ziwa.App/Views/Workspace/WindowTitleBarView.axaml.cs:55
  - scripts/audit/audit-axaml.mjs:159
---
اعتماد مكتبة `FluentIcons.Avalonia` (`v2.0.321` المتوافقة مع Avalonia 11.3 ورخصة MIT) وترحيل `201` استخدام لأيقونات الواجهة عبر `31` ملف عرض إلى `<ic:FluentIcon>` مع إبقاء شعار العلامة `IconZiwaMark` فقط في `Icons.axaml`.
تفعيل التبديل التلقائي بين `Regular` و`Filled` للأدوات والأزرار النشطة في أنماط `WorkspaceStyles` و`AppleHigStyles` و`QuickBarStyles`، وتحديث فاحص `avalonia-audit` واختبارات الواجهة لتغطية `FluentIcon`.
