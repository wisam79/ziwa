---
type: feat
scope: image-editing
related_files:
  - src/Ziwa.Domain/Primitives/CropGeometryMath.cs:1
  - src/Ziwa.Domain/Primitives/GeometryAndStyle.cs:1
  - src/Ziwa.Domain/Validation/SchemaValidator.cs:1
  - src/Ziwa.Rendering/Geometry/CropViewportMath.cs:1
  - src/Ziwa.Rendering/Filters/DocumentScanFilterEngine.cs:1
  - src/Ziwa.Rendering/Filters/ImageFilterPipeline.cs:1
  - src/Ziwa.Rendering/Filters/ImageAutoEnhanceAnalyzer.cs:1
  - src/Ziwa.Application/Interaction/FreeformSceneOperations.cs:1
  - src/Ziwa.App/Controls/SkiaViewportHost.cs:1
  - src/Ziwa.App/Themes/Icons.axaml:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.cs:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Canvas.cs:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Inspector.cs:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Polish.cs:1
  - src/Ziwa.App/Views/MainWindow.axaml:1
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml:1
  - tests/Ziwa.Domain.Tests/CropGeometryMathTests.cs:1
  - tests/Ziwa.Rendering.Tests/FiltersAndStickersVisualTests.cs:1
  - tests/Ziwa.App.Tests/CanvasAndImageWorkflowsHeadlessTests.cs:1
---
صقل شامل لمنظومة قص الصور وتحريرها وتعديلها غير الهدّام: تفعيل مقابض القص الثمانية (`CropHandleResize`) لتقليص وتوسيع إطار الصورة مع بقاء الصورة الأصلية ثابتة تماماً (`CropGeometryMath`)، وإصلاح التحريك `1:1` المطابق للمؤشر عند كل مستويات التكبير والدوران والقلب في الصور الحرة وخانات الكولاج، وإضافة نسب قص سريعة (`حر`، `1:1`، `4:3`، `3:4`، `16:9`، `هوية 35×45`) وقناع تعتيم خارج الإطار ومقابض حواف مضاءة عند التحويم. كما أُضيف منزلقا `دفء` (`Temperature` ضمن `SKColorFilter`) و`حدة` (`Sharpen` بمشاركة `Unsharp Mask` الغاوسي مع محرك المسح)، و`3` مرشحات استوديو جديدة (`طباعة حيوية`، `بورتريه ناعم`، `فيلم مطفي`)، ومحلل «تحسين تلقائي» غير هدّام، مع تصفير المرشحات تلقائياً عند «استعادة الأصل»، وإبراز أزرار الاستبدال والتدوير `90°` والقلب الأفقي مباشرة في الشريط السريع `QuickBar`.
