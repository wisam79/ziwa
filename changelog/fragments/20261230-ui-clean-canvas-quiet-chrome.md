---
type: feat
scope: ui
related_files:
  - src/Ziwa.Application/Workspace/QuickStartAndBrandService.cs:1
  - src/Ziwa.Infrastructure/DependencyInjection/InfrastructureServiceCollectionExtensions.cs:1
  - src/Ziwa.App/Bootstrapper.cs:1
  - src/Ziwa.Application/PrePress/PreflightChecker.cs:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.cs:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Inspector.cs:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Startup.cs:1
  - src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.WorkspaceMode.cs:1
  - src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.AppCommands.cs:1
  - src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.PrintExportExecution.cs:1
  - src/Ziwa.App/Services/DesktopProjectLifetime.cs:1
  - src/Ziwa.App/Themes/AppleHigStyles.axaml:1
  - src/Ziwa.App/Themes/WorkspaceStyles.axaml:1
  - src/Ziwa.App/Themes/StudioControlThemes.axaml:1
  - src/Ziwa.App/Views/Inspector/InspectorPanelView.axaml:1
  - src/Ziwa.App/Views/Inspector/InspectorPageView.axaml:1
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml:1
  - src/Ziwa.App/Views/Inspector/Sections/InspectorTextContentSectionView.axaml:1
  - src/Ziwa.App/Views/Dialogs/PrintExportDialogView.axaml:1
  - src/Ziwa.App/Views/Workspace/WorkspaceStatusBarView.axaml:1
  - src/Ziwa.App/Views/SettingsView.axaml:1
  - src/Ziwa.App/Views/ProjectLibraryView.axaml:1
  - src/Ziwa.App/Views/PhoneBridgeView.axaml:1
  - src/Ziwa.App/Views/WelcomeView.axaml:1
  - docs/DESIGN_SYSTEM.md:1
  - tests/Ziwa.App.Tests/UiBugAuditRegressionsHeadlessTests.cs:1
---
إزالة جميع العناصر التجريبية من بدء التشغيل الافتراضي ليفتح زيوا على ورقة A4 فارغة ونظيفة (`مشروع جديد` / `صفحة 1` / صفر عناصر / صفر تحذيرات) مع إبقاء خيار `useShowcaseDocument: true` للاختبارات التراثية فقط، وتهدئة كافة التنبيهات واللافتات الصاخبة وشارات DPI وفحص الطباعة ورسائل الحالة والتلميحات الطويلة في المفتش والحوارات وشريط الحالة لتقديم واجهة استوديو مكتبية هادئة ونظيفة.
