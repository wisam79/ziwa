---
type: feat
scope: ui
related_files:
  - src/Ziwa.Application/Pages/MultiPageOperations.cs:40
  - src/Ziwa.App/ViewModels/CollageSlotListItemViewModel.cs:1
  - src/Ziwa.App/ViewModels/PageTabItemViewModel.cs:10
  - src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.WorkspaceMode.cs:1
  - src/Ziwa.App/Views/Workspace/WindowTitleBarView.axaml:30
  - src/Ziwa.App/Views/Workspace/WorkspaceRailView.axaml:24
  - src/Ziwa.App/Views/Workspace/CommandBarView.axaml:85
  - src/Ziwa.App/Views/Workspace/PageStripView.axaml:12
  - src/Ziwa.App/Views/Workspace/WorkspaceStatusBarView.axaml:11
  - src/Ziwa.App/Views/Inspector/InspectorPanelView.axaml:32
  - src/Ziwa.App/Views/Inspector/InspectorPageView.axaml:40
  - src/Ziwa.App/Views/Inspector/InspectorLayersView.axaml:49
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml:64
  - src/Ziwa.App/Views/WelcomeView.axaml:75
---
فصل الوضع الحر عن وضع الكولاج عبر كامل مساحة العمل: مبدّل وضع مقسّم في شريط العنوان (`وضع حر | كولاج`) مع ذاكرة غير هدامة لشبكة كل صفحة، فصل أدوات الشريط الجانبي بين الوضعين مع قائمة عناصر فوق الكولاج، تصنيف قائمة القوالب وشاشة الترحيب بين التصميم الحر والكولاج (مع إضافة ألبوم كولاج A4)، عملية `AddCollagePage` مستقلة وزر إضافة صفحة كولاج وأيقونة تمييز في شريط الصفحات، مؤشر وضع في شريط الحالة، عناوين تبويبات المفتش السياقية، قائمة خانات الكولاج مع التحديد والقفل في تبويب `خانات`، وتقديم بطاقة إعدادات الكولاج أعلى تبويب الصفحة في وضع الكولاج.
