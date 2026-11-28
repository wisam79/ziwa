---
type: feat
scope: ui
related_files:
  - src/Ziwa.App/Controls/SkiaViewportHost.cs:1
  - src/Ziwa.Rendering/SceneRenderer.cs:1
  - src/Ziwa.Application/Interaction/FreeformSceneOperations.cs:1
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml:1
  - docs/RENDERING_AND_PRINT_SPEC.md:22
  - docs/DESIGN_SYSTEM.md:47
---
ترقية الكانفاس التفاعلي (`SkiaViewportHost`) ومنظومة الصور غير الهدّامة: شبح الصورة الكاملة أثناء القص الموضعي، التحجيم المتناظر من المركز (`Ctrl`) والالتقاط المغناطيسي للحواف، تنظيف الالتقاط عند `OnPointerCaptureLost`، الإفلات الموضعي واللصق المباشر للصور، وعمليات الاستبدال والقلب وتناسب النسبة وملء الورقة والضبابية وإطار الصورة في المفتش مع التطابق الكامل مع التصدير `300 DPI`.
