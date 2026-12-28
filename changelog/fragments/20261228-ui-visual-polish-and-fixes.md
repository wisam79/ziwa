---
type: feat
scope: ui
related_files:
  - src/Ziwa.App/Themes/Tokens.axaml:1
  - src/Ziwa.App/Themes/AppleHigStyles.axaml:1
  - src/Ziwa.App/Themes/WorkspaceStyles.axaml:1
  - src/Ziwa.App/Views/MainWindow.axaml:1
  - src/Ziwa.App/Views/Workspace/WindowTitleBarView.axaml:1
  - src/Ziwa.App/Views/Workspace/WorkspaceStatusBarView.axaml:1
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml:1
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml.cs:1
  - src/Ziwa.App/Views/Inspector/InspectorLayersView.axaml:1
  - src/Ziwa.App/Views/Inspector/InspectorPageView.axaml:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Polish.cs:1
  - src/Ziwa.App/Views/Dialogs/StickerStudioView.axaml:1
  - src/Ziwa.App/Views/Dialogs/PrintExportDialogView.axaml:1
  - src/Ziwa.App/Views/Dialogs/CommandPaletteView.axaml:1
  - src/Ziwa.App/Views/WelcomeView.axaml:1
  - src/Ziwa.App/Views/ProjectLibraryView.axaml:1
  - src/Ziwa.App/Views/SettingsView.axaml:1
  - src/Ziwa.App/Views/AccountLicenseView.axaml:1
  - src/Ziwa.App/Views/PhoneBridgeView.axaml:1
  - src/Ziwa.App/Views/AppUpdateView.axaml:1
  - src/Ziwa.App/Views/AiMaskEditorView.axaml:1
  - src/Ziwa.App/Views/DocumentScannerView.axaml:1
  - tests/Ziwa.App.Tests/InspectorNavigationHeadlessTests.cs:1
  - tests/Ziwa.App.Tests/MainWindowHeadlessTests.cs:1
---
توحيد ألوان نظام التصميم في الوضعين الفاتح والداكن بتدرج الاستوديو (Teal) في مربعات الاختيار والمنزلقات وحقول التركيز وضبط تباين أيقونات `PathIcon` الدلالية فوق الأزرار الأساسية والنشطة والتحذيرية. كما أُصلح تبويب خصائص المفتش ليختار تلقائياً أول تبويب مرئي حسب نوع العنصر المحدد (`الخلية` / `المرشحات` / `المحتوى`)، وضُبطت القيمة الافتراضية لقالب الكولاج غير النشط، ورُقّي استوديو الملصقات إلى تخطيط عمودين بمنصة معاينة حية ثابتة، ثم أُجريت جولة تنظيف شاملة لجميع الشاشات والحوارات لحذف العناوين المكررة والعبارات الطويلة والإضافات غير الضرورية وتكرار المعلومات بين شريط العنوان وشريط الحالة والمفتش مع الحفاظ على التلميحات وسمات الوصول.
