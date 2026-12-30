---
type: fix
scope: ui
related_files:
  - src/Ziwa.App/Themes/StudioControlThemes.axaml:1
  - src/Ziwa.App/Themes/AppleHigStyles.axaml:1
  - src/Ziwa.App/Views/MainWindow.axaml.cs:1
  - src/Ziwa.App/Views/Workspace/WindowTitleBarView.axaml:1
  - src/Ziwa.App/Views/Workspace/CommandBarView.axaml:1
  - src/Ziwa.App/Views/Workspace/CropQuickBarView.axaml:1
  - src/Ziwa.App/Views/DocumentScannerView.axaml:1
  - src/Ziwa.App/Views/AiMaskEditorView.axaml:1
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml:1
  - src/Ziwa.App/Controls/SkiaViewportHost.cs:1
  - src/Ziwa.App/Controls/Viewport/SkiaViewportHost.Keyboard.cs:1
  - src/Ziwa.App/Controls/Viewport/SkiaViewportHost.PointerLifecycle.cs:1
  - src/Ziwa.App/Controls/Viewport/SkiaViewportHost.HitTesting.cs:1
  - src/Ziwa.App/Controls/CanvasRulerControl.cs:1
  - src/Ziwa.App/Services/WindowPlacementPersistence.cs:1
  - src/Ziwa.App/Services/AvaloniaProjectDialogs.cs:1
  - src/Ziwa.App/Services/DesktopProjectLifetime.cs:1
  - tests/Ziwa.App.Tests/UiBugAuditRegressionsHeadlessTests.cs:1
---
إصلاح 18 خللاً فعلياً في واجهة المستخدم تشمل: تجاوب الحوارات الكبيرة عند 960×640، تعطيل مبدّل الوضع في شريط العنوان أثناء فتح الحوارات أو انشغال المشروع، تصحيح هوامش التكبير وحفظ أبعاد النافذة المعدّلة، منع تعليق التحريك بالمسافة عند فقدان التركيز، تطابق تراكبات وإسقاط خانات الكولاج وأولوية الطبقات الحرة، إخفاء تبويب «الملء» للخانة الفارغة، لون تحذير DPI المنخفض، تدوير أرقام المسطرة الرأسية، حراسة النقر المزدوج وإقلاع النافذة وأزرار الحفظ غير المحفوظ، وإصلاحات الاتجاه والاختصارات وتنسيق الأزرار، مع إثبات سلامة اتجاه سحب `StudioNumberField` باختبار headless.
