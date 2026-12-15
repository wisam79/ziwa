---
type: refactor
scope: ui
related_files:
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml:1
  - src/Ziwa.App/Views/Inspector/InspectorPageView.axaml:1
  - src/Ziwa.App/Views/MainWindow.axaml:1
  - src/Ziwa.App/Views/WelcomeView.axaml:1
  - src/Ziwa.App/Views/Dialogs/PrintExportDialogView.axaml:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Polish.cs:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Ai.cs:1
  - src/Ziwa.Application/Printing/PrintCalibrationPlanner.cs:1
---
تنظيف الواجهة من النصوص المطولة بمجموعة وكلاء فرعيين متوازية بنطاقات ملفات منفصلة: إيجاز العناوين والأزرار والتلميحات ورسائل الحالة وتسميات التراجع وكتالوج الأوامر إلى كلمة-ثلاث كلمات، وحذف العناوين الفرعية والجمل الإرشادية الزائدة — مع إبقاء النصوص المثبتة في الاختبارات وأسماء الوصولية ومعرّفات القوالب دون تغيير.
