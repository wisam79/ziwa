---
type: feat
scope: print
related_files:
  - src/Ziwa.Domain/PrePress/PrePressModels.cs
  - src/Ziwa.Application/Printing/PrintModelsAndContracts.cs
  - src/Ziwa.Application/Printing/PrintCalibrationPlanner.cs
  - src/Ziwa.Application/Persistence/ProjectContracts.cs
  - src/Ziwa.Rendering/PrePress/PrintSheetPreviewRenderer.cs
  - src/Ziwa.Rendering/Export/TiledRasterRenderer.cs
  - src/Ziwa.Infrastructure/Printing/SkiaPrintPageRasterizerAndFallbackSpooler.cs
  - src/Ziwa.Platform.Windows/Printing/GdiPrintSpooler.cs
  - src/Ziwa.App/Controls/SkiaBitmapPreviewControl.cs
  - src/Ziwa.App/Services/AvaloniaProjectDialogs.cs
  - src/Ziwa.App/ViewModels/MainWindowViewModel.PrintExport.cs
  - src/Ziwa.App/Views/Dialogs/PrintExportDialogView.axaml
---
ترقية استوديو الطباعة والتجهيز المطبعي والتصدير بتوحيد حساب أبعاد المخرج والهوامش (شاملاً علامات التسجيل)، وإضافة معايرة الإزاحة الفيزيائية (-10 إلى +10 مم) ومقياس الطباعة (1:1 مم أو الملاءمة) ومصيّر معاينة ورقة الطابعة الحية PrintSheetPreviewRenderer مع نافذة مقسمة متجاوبة ومنتقي ملفات ICC ومؤشر انتظار صادق قابل للإلغاء.
