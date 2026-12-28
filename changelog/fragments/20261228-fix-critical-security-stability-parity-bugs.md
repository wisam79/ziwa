---
type: fix
scope: infra
related_files:
  - src/Ziwa.Domain/Bridge/PhoneBridgeModels.cs:87
  - src/Ziwa.Infrastructure/Bridge/Server/KestrelPhoneBridgeService.CloudStorage.cs:117
  - src/Ziwa.Infrastructure/Auth/SupabaseAuthClient.cs:53
  - src/Ziwa.Infrastructure/Auth/AtomicLocalAuthSessionStore.cs:165
  - src/Ziwa.Platform.Windows/SingleInstance/WindowsSingleInstanceCoordinator.cs:20
  - src/Ziwa.App/Controls/ScannerQuadCanvasControl.cs:15
  - src/Ziwa.Rendering/Filters/ImageFilterPipeline.cs:50
  - src/Ziwa.Rendering/Export/CmykTiffExporter.cs:65
  - src/Ziwa.Application/Session/DocumentSession.cs:50
  - src/Ziwa.Domain/Primitives/CropGeometryMath.cs:108
---
إصلاح حزمة من الأخطاء الحرجة والأمنية في المشروع: سد ثغرة اجتياز المسار المشفّر وسباق إرسال WebSocket وتحديث JWT في جسر الهاتف السحابي، ومنع إحياء الجلسة عند تسجيل الخروج وتعطّل تسجيل الدخول بسبب تلف `storage.key`، وتشديد أنبوب المثيل الواحد على ويندوز، وتصحيح إحداثيات الماسح الضوئي عالية الدقة ومضاعفة نسخ GDI ومطابقة ضبابية الصور وتصحيح ألوان CMYK رباعية القنوات، وإضافة عدّاد مراجع لمنع تحرير ذاكرة Skia/ONNX أثناء الرسم/الاستدلال، وإصلاح حالات القص وتدوير المجموعات والتحقق من أصول الحافظة وسباق الحفظ التلقائي وحظر الإفلات فوق الحوارات وتصدير `Ctrl+E` في خيط خلفي.
