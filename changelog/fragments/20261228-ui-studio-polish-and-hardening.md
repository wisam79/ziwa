---
type: feat
scope: ui
related_files:
  - src/Ziwa.App/Themes/Tokens.axaml:1
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml:1
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml.cs:1
  - src/Ziwa.App/Controls/StudioDialogShell.cs:1
  - src/Ziwa.Application/PrePress/PreflightChecker.cs:1
  - src/Ziwa.Application/Collage/CollageOperations.cs:1
  - src/Ziwa.Application/Printing/PrintCalibrationPlanner.cs:1
  - src/Ziwa.Infrastructure/Auth/AtomicLocalAuthSessionStore.cs:1
  - src/Ziwa.Infrastructure/Updates/SecureAppUpdaterService.cs:1
  - src/Ziwa.Infrastructure/Assets/FileImageAssetImporter.cs:1
  - src/Ziwa.Rendering/SceneRenderer.cs:1
  - src/Ziwa.Rendering/Assets/AssetStore.cs:1
---
تحديث لوحة ألوان الاستوديو إلى نغمة دافئة مريحة وتحسين المفتش والحوارات باختيار أول تبويب مرئي تلقائياً ومنع إطار التركيز البرمجي عند فتح الحوارات. كما يشمل التحديث تقوية أمنية للبنية التحتية عبر مفتاح رئيسي عشوائي محمي بـ DPAPI (`ZKEY2`) لجلسات المصادقة المحلية، واستيراد الصور بالتدفق المحدود الحجم، وتحسين استقبال OAuth ودعم مثبّتات `.msi` في المحدّث الآمن. إضافةً إلى ضبط حدود أبعاد الصور، وإضافة شكلي `Arch` و`Heart`، وإصلاح إزاحة عناقيد النصوص المنحنية مع خلفية Pill، وتحسين فحص مسافة القص للعناصر المدارة والمجمّعة وتحويل إطارات الكولاج وتقييد حالة طابعة المعاينة الافتراضية.
