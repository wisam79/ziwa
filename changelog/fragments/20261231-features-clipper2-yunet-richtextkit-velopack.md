---
type: feat
scope: core
related_files:
  - Directory.Packages.props:25
  - src/Ziwa.Rendering/Geometry/ClipperVectorPathService.cs:1
  - src/Ziwa.Infrastructure/Ai/YuNetFaceDetector.cs:1
  - src/Ziwa.Rendering/Typography/RichTextKitRenderer.cs:1
  - src/Ziwa.Infrastructure/Updates/VelopackAppUpdaterService.cs:1
  - scripts/smart-test-select.mjs:1
  - .github/workflows/ci.yml:1
  - .github/workflows/release.yml:68
---
- **Clipper2 (القص التلقائي وعمليات الأشكال المتجهية):** إضافة `ShapeKind.CustomPath` مع التحقق في `SchemaValidator`، وعمليات البولين (`Union / Difference / Intersection / Xor`)، وتوليد حدود قص `Die-Cut` من شفافية الصور المعزولة (`AlphaContourTracer`) وهامش إزاحة `CutContourOffsetMm` في التجهيز الطباعي وPDF.
- **YuNet (كشف الوجه و5 معالم معيارية لصور الهوية):** تضمين نموذج `face_detection_yunet_2023mar.onnx` (ترخيص MIT، ~232 KB) فوق `OpenCvSharp.FaceDetectorYN` لحساب خط العينين وميلان الرأس وتقييم مطابقة `ICAO` والتسوية التلقائية مع إبقاء المسار الاحتياطي السابق وحماية آمنة على Linux.
- **Topten.RichTextKit + خطوط النظام (بتحميل كسول):** دعم `TextStyleRun` لتنسيق عبارات متعددة الأنماط (لون/وزن/إمالة/تسطير/تظليل) داخل مربع نص واحد فوق `SkiaSharp`، وقراءة خطوط النظام عبر `SKFontManager` بتخزين مؤقت ثابت وتحميل كسول عند تحرير النصوص أو فتح استوديو الملصقات لإبقاء الإقلاع سريعاً.
- **Velopack (تحديثات دلتا هجينة):** إضافة `VelopackAppUpdaterService` مع خطاف `VelopackApp.Build().Run()` وتوليد حزم الدلتا في `release.yml`، مع الحفاظ التلقائي على المحدّث الآمن `HTTPS + SHA-256` كبديل للحزم المحمولة وInnoSetup.
- **اختبارات ذكية في CI/Release:** إضافة `scripts/smart-test-select.mjs` لاختيار حزم وفلاتر الاختبار المتأثرة فعلياً بالتعديلات فقط (مع تخطي اختبارات .NET عند تعديل التوثيق فقط، وخيار `run_all_tests` اليدوي عند الحاجة).
