---
type: fix
scope: ui
related_files:
  - src/Ziwa.Application/Persistence/ProjectWorkspace.cs:1
  - src/Ziwa.Application/Printing/PrintCalibrationPlanner.cs:1
  - src/Ziwa.Rendering/Export/TiledRasterRenderer.cs:1
  - src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.InspectorCommands.cs:1
  - src/Ziwa.Application/Interaction/Operations/FreeformSceneOperations.Organization.cs:1
  - src/Ziwa.Rendering/Ai/Masking/EditableAlphaMask.cs:1
  - src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.ScannerOperations.cs:1
---
حماية مسودات النص عند الحفظ ومغادرة المشروع، واعتماد القص قبل تعديل الطبقات دون مسح سجل الإعادة عند عدم تغيّر الترتيب.
توحيد هامش مسار القطع بين المعاينة والطباعة والتصدير، ومراعاة إزاحة المعايرة عند ملاءمة الورقة.
حماية سجل القناع أثناء استخدام الفرشاة، والاحتفاظ بآخر فلتر اختاره المستخدم عند فتح صورة جديدة في الماسح.
