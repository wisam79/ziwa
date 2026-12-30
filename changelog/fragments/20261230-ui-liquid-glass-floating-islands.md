---
type: feat
scope: ui
related_files:
  - src/Ziwa.App/Themes/Tokens.axaml:1
  - src/Ziwa.App/Themes/InspectorStyles.axaml:1
  - src/Ziwa.App/Themes/StudioControlThemes.axaml:1
  - src/Ziwa.App/Themes/WorkspaceStyles.axaml:1
  - src/Ziwa.App/Themes/AppleHigStyles.axaml:1
  - src/Ziwa.App/Views/MainWindow.axaml:1
  - src/Ziwa.App/Views/Workspace/WindowTitleBarView.axaml:1
  - src/Ziwa.App/Views/Workspace/CommandBarView.axaml:1
  - src/Ziwa.App/Views/Workspace/WorkspaceRailView.axaml:1
  - src/Ziwa.App/Views/Workspace/PageStripView.axaml:1
  - src/Ziwa.App/Views/Workspace/WorkspaceStatusBarView.axaml:1
  - src/Ziwa.App/Views/Inspector/InspectorPanelView.axaml:1
  - src/Ziwa.App/Controls/SkiaBitmapPreviewControl.cs:1
  - src/Ziwa.App/Views/Dialogs/PrintExportDialogView.axaml:1
  - src/Ziwa.App/Views/Dialogs/StickerStudioView.axaml:1
  - src/Ziwa.App/Views/PhoneBridgeView.axaml:1
  - tests/Ziwa.App.Tests/UiBugAuditRegressionsHeadlessTests.cs:1
  - tests/Ziwa.App.Tests/WorkspaceChromeHeadlessTests.cs:1
---
تطبيق لغة التصميم **Apple Liquid Glass** ونظام **الجزر العائمة** بلوحة **Pro Studio Neutral + Apple Cobalt** (جرافيت محايد داكن وأبيض فضي فاتح مع تمييز أزرق نقي) عبر شريط الأوامر وسكة الأدوات ومنطقة اللوحة والمفتش وشريط الصفحات وشريط الحالة والشريط السياقي العائم مع حواف زجاجية مضيئة وظلال متدرجة وتوكنز متطابقة `Light=92, Dark=92`. وكشفت المراجعة البصرية أيضاً عن انعكاس أفقي لمعاينات `SkiaBitmapPreviewControl` داخل النوافذ العربية (الطباعة والملصقات ورمز QR)، فأُصلِح بفرض `FlowDirection="LeftToRight"` مع اختبار تراجع دائم.
