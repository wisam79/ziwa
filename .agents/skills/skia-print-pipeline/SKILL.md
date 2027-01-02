---
name: skia-print-pipeline
description: "استخدمها عند تعديل رسم SkiaSharp وتشكيل العربية بـ HarfBuzz، القص والأقنعة وSVG، فحص ما قبل الطباعة، هوامش GDI والطباعة الذكية أو تصدير PNG/JPEG وPDF وCMYK TIFF بالبلاطات."
---

# الرسم والطباعة في Ziwa

ابدأ من المسار الذي يختلف فيه الناتج عن المعاينة. راجع [مواصفات الرسم والطباعة](../../../docs/RENDERING_AND_PRINT_SPEC.md)، واستخدم [مهارة الموثوقية](../ziwa-workflow-reliability/SKILL.md) عند تغيّر المستند أو نطاق الصفحات أثناء عملية معلّقة.

## الرسم بالمليمتر

- أبقِ هندسة الصفحة بالمليمتر حتى حدود الإخراج. استخدم [DomainMath](../../../src/Ziwa.Domain/Math/DomainMath.cs) للتحويل بـ `25.4` مم للبوصة والتقريب، ولا تطبّق مقياس DPI مرتين على سطح مضبوط بالمليمتر. عند تصغير الكولاج احترم حدود الورقة و[الحد الأدنى للخلية](../../../src/Ziwa.Domain/Collage/PhysicalGridBuilder.cs) البالغ 1 مم.
- أعد استخدام [FontRegistry](../../../src/Ziwa.Rendering/Typography/FontRegistry.cs). شكّل السطر أولاً عبر [HarfBuzzArabicShaper](../../../src/Ziwa.Rendering/Typography/HarfBuzzArabicShaper.cs)؛ يجمّع [TextOnCurveRenderer](../../../src/Ziwa.Rendering/Typography/TextOnCurveRenderer.cs) الرسوم بحسب `Cluster` ويوزّعها على `SKPathMeasure`. لا تُدر الحروف العربية منفردة فتفقد الاتصال والتشكيل.
- لعقد الصور اتبع [SceneRenderer.Nodes](../../../src/Ziwa.Rendering/Scene/SceneRenderer.Nodes.cs): احسب مستطيل المصدر غير الهدّام بـ [ComputeCoverSourceRect](../../../src/Ziwa.Rendering/Geometry/CropViewportMath.cs)، جهّز المرشحات، ثم ارسم داخل `BuildMaskPath` مع `ClipPath` وتنعيم الحواف. استعد حالة اللوحة قبل رسم الحد والظل الخارجي الوحيد. مرّر SVG عبر [AssetStore](../../../src/Ziwa.Rendering/Assets/AssetStore.cs) و[SvgSanitizer](../../../src/Ziwa.Rendering/Svg/SvgSanitizer.cs) قبل التحليل.

## فحص ما قبل الطباعة وأبعاد الناتج

- قارن الدقة **الفعلية بعد القص والتكبير** بالحد `max(150, targetExportDpi)` في [PreflightChecker](../../../src/Ziwa.Application/PrePress/PreflightChecker.cs). راجع أيضاً دوران خلية الكولاج، الخلايا الفارغة والصور المعلّقة، تجاوز إطار النص واقترابه من خط التشذيب. لا تعتبر الخلفية الممتدة حتى الحافة نصاً معرّضاً للقص.
- احسب الأبعاد عبر [PrePressMediaMath.ComputeOutputDimensions](../../../src/Ziwa.Domain/PrePress/PrePressModels.cs): أضف النزف المختار لكل جانب، و8 مم لكل جانب مرة واحدة عند طلب علامات القص أو التسجيل أو كليهما. مسار القطع `CutContour` وحده لا يضيف هذا الهامش. وحّد إزاحته بالمليمتر بين [رسم العلامات والقطع](../../../src/Ziwa.Rendering/PrePress/PrintMarksAndCutContourRenderer.cs) و[معاينة الورقة](../../../src/Ziwa.Rendering/PrePress/PrintSheetPreviewRenderer.cs).

## هوامش الجهاز والطباعة الذكية

1. اقرأ قدرات الطابعة **للاتجاه المطلوب** من [GdiPrintSpooler](../../../src/Ziwa.Platform.Windows/Printing/GdiPrintSpooler.cs). استخدم DPI كل محور، مقاس الورقة الفيزيائي، `PHYSICALOFFSETX/Y` و`HORZRES/VERTRES`؛ لا تفترض تناظر الهوامش. `Borderless` طلب لا يصفّر القياسات. اعرض حدود الطباعة حسب `plan.CoversEntireSheet` وتحذير `ClipsAtHardwareMargins` كما في [تنفيذ الطباعة](../../../src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.PrintExportExecution.cs).
2. ميّز في [PrintCalibrationPlanner](../../../src/Ziwa.Application/Printing/PrintCalibrationPlanner.cs) بين `ActualSize1To1` و`FitToPrintableArea`. تُطرح إزاحة الجهاز عند تحويل الموضع الفيزيائي إلى إحداثيات DC، فلا تطرحها مرة ثانية. لا تعرض اتجاهاً فشلت [معايرته](../../../src/Ziwa.App/ViewModels/MainWindowViewModel.SmartPrint.cs) بهوامش جهاز آخر.
3. للطباعة الذكية حوّل المساحة المقاسة إلى إحداثيات الصفحة بطرح أصل المحتوى المعايَر وقصّها بحدود الصفحة عبر [SmartPrintSheets.PrintableArea](../../../src/Ziwa.Application/Printing/SmartPrintSheets.cs). يقاطع [المخطط](../../../src/Ziwa.Application/Printing/SmartPrintPlanner.cs) هذه المساحة مع هامش المستخدم؛ الفاصل بين الصور لا حول الورقة. حافظ على عدد النسخ عند [مقارنة التوزيعات](../../../src/Ziwa.Application/Printing/SmartPrintComparison.cs).
4. احصر [دفعة الإنتاج](../../../src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.SmartPrintRange.cs) بالأوراق المدرجة واحفظ اتجاهها ومساحتها في التذكرة (`PlannedPrintableAreaMm`). اطبعها 1:1 دون نزف أو علامات صفحة أو `CutContour`، ثم استعد الإعدادات السابقة. لا تعتبر الهوامش الفارغة قصاً للمحتوى. إذا تغيّرت المساحة أو خولفت الشروط يرفض `ComputeJobPlan` الدفعة؛ أعد التوزيع بدلاً من تصغيرها تلقائياً.

## التصدير

- [PNG/JPEG](../../../src/Ziwa.Rendering/Export/PngJpegExporter.cs): ثبّت الكثافة في `pHYs` أو `JFIF` في كلا مساري الرسم. في [TiledRasterRenderer](../../../src/Ziwa.Rendering/Export/TiledRasterRenderer.cs) الشرط الافتراضي `widthPx > 6000 || heightPx > 6000` بعد حساب أبعاد الناتج؛ `6000×6000` لا يفعّله، و`6142×2362` يفعّله. حجم البلاطة الافتراضي `2048×2048` مع إزاحة سالبة لأصلها. ما زال مخزن RGBA النهائي كاملاً في الذاكرة؛ اختبر تطابق البايتات والإلغاء.
- [PDF المتجهي](../../../src/Ziwa.Rendering/Export/VectorPdfExporter.cs): حافظ على تعدد الصفحات والرسم عبر `RenderPageWithMarksOnMmCanvas`؛ لا تستبدل الصفحة بصورة معاينة. [CMYK TIFF](../../../src/Ziwa.Rendering/Export/CmykTiffExporter.cs): حوّل من sRGB إلى ملف ICC صالح لـ CMYK عبر Magick.NET، وضمّن الملف مع ضغط LZW وكثافة البكسلات بالبوصة.

## اختبارات الانحدار

اختر من جذر المستودع ما يطابق التغيير:

- [العربية المنحنية](../../../tests/Ziwa.Rendering.Tests/CurvedArabicTextTests.cs)، [الأقنعة والقص](../../../tests/Ziwa.Rendering.Tests/MasksCropAndSvgTests.cs)، [أمان SVG](../../../tests/Ziwa.Rendering.Tests/Phase4SvgSecurityTests.cs).
- [البلاطات وPDF وTIFF](../../../tests/Ziwa.Rendering.Tests/Phase3PrePressPdfTiledCmykTests.cs)، [اتساق الإزاحة والمعاينة](../../../tests/Ziwa.Rendering.Tests/PrintSheetPreviewRendererTests.cs)، [فحص الصفحات](../../../tests/Ziwa.Application.Tests/Phase3MultiPageAndPreflightTests.cs).
- [المعايرة](../../../tests/Ziwa.Application.Tests/PrintCalibrationAndOutputTests.cs)، [الهوامش وتغيّر الجهاز](../../../tests/Ziwa.Application.Tests/SmartPrintSheetsTests.cs)، [التوزيع](../../../tests/Ziwa.Application.Tests/SmartPrintPlannerTests.cs)، [المقارنة](../../../tests/Ziwa.Application.Tests/SmartPrintComparisonTests.cs)، [نطاق الدفعة واستعادة الخيارات](../../../tests/Ziwa.App.Tests/SmartPrintRangeHeadlessTests.cs).

```bash
dotnet test tests/Ziwa.Rendering.Tests -c Release --filter "FullyQualifiedName~CurvedArabicTextTests|FullyQualifiedName~MasksCropAndSvgTests|FullyQualifiedName~Phase4SvgSecurityTests"
dotnet test tests/Ziwa.Rendering.Tests -c Release --filter "FullyQualifiedName~Phase3PrePressPdfTiledCmykTests|FullyQualifiedName~PrintSheetPreviewRendererTests"
dotnet test tests/Ziwa.Application.Tests -c Release --filter "FullyQualifiedName~Phase3MultiPageAndPreflightTests|FullyQualifiedName~PrintCalibrationAndOutputTests|FullyQualifiedName~SmartPrint"
dotnet test tests/Ziwa.App.Tests -c Release --filter "FullyQualifiedName~SmartPrintRangeHeadlessTests"
```
