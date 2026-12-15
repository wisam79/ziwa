---
type: refactor
scope: ui
related_files:
  - src/Ziwa.Rendering/PrePress/PrintSheetPreviewRenderer.cs
  - src/Ziwa.Rendering/PrePress/PrintMarksAndCutContourRenderer.cs
  - src/Ziwa.Rendering/Export/TiledRasterRenderer.cs
  - src/Ziwa.Application/Printing/PrintCalibrationPlanner.cs
  - src/Ziwa.App/ViewModels/MainWindowViewModel.PrintExport.cs
  - src/Ziwa.Rendering/Filters/ImageFilterPipeline.cs
  - src/Ziwa.Rendering/Typography/HarfBuzzArabicShaper.cs
  - src/Ziwa.App/Controls/SkiaPreviewLayout.cs
  - src/Ziwa.App/Controls/SkiaBitmapPreviewControl.cs
  - src/Ziwa.App/Controls/MaskBrushCanvasControl.cs
  - src/Ziwa.App/Controls/ScannerQuadCanvasControl.cs
  - src/Ziwa.App/Controls/SkiaViewportHost.cs
  - src/Ziwa.App/Controls/CanvasRulerControl.cs
  - src/Ziwa.App/Themes/WorkspaceStyles.axaml
  - src/Ziwa.App/Views/MainWindow.axaml
---
جولة صقل جودة كود سلوكية محايدة على أربعة نطاقات: تفكيك الدوال الطويلة في معاينة ورقة الطباعة ومعايرة الطباعة وتجميع البلاطات وVM الطباعة مع توحيد حسابات التدوير والإزاحة وحل خيارات الطباعة، وإزالة إنشاء فلتر ألوان مكرر في مسار الفلاتر غير البني وتوحيد منطق التخزين المؤقت لتشكيل النصوص باسم نوع صريح ومساعدَي بحث وتخزين، وتوحيد تحويل الفرش إلى ألوان Skia وحساب مستطيل ملاءمة الصورة في مساعد داخلي واحد تستخدمه لوحات المعاينة والقناع والماسح والكانفاس مع استخراج رسم متتبّع المسطرة، ونقل فرش المساطر في النافذة الرئيسية إلى نمط `studioRuler` واحد في WorkspaceStyles. لم تتغير الواجهات العامة ولا النصوص ولا ترتيب الرسم ولا حسابات المليمتر، وتتحقق البوابات والاختبارات المستهدفة من سلامة كل نطاق.
