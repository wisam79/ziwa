---
type: perf
scope: rendering
related_files:
  - src/Ziwa.Domain/Validation/SchemaValidator.cs
  - src/Ziwa.Application/Session/DocumentSession.cs
  - src/Ziwa.Application/Interaction/HitTestEngine.cs
  - src/Ziwa.Rendering/Typography/HarfBuzzArabicShaper.cs
  - src/Ziwa.Rendering/Filters/ImageFilterPipeline.cs
  - src/Ziwa.Rendering/SceneRenderer.cs
  - src/Ziwa.App/Controls/SkiaViewportHost.cs
  - src/Ziwa.App/Controls/CanvasRulerControl.cs
  - src/Ziwa.App/ViewModels/MainWindowViewModel.cs
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Canvas.cs
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Inspector.cs
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Projects.cs
  - tests/Ziwa.Application.Tests/DocumentSessionAndCommandRegistryTests.cs
---
تسريع شامل لأداء وسلاسة الكانفاس التفاعلي دون المساس بمبدأ `Preview == Export == Print`: فصل مسار التحديث اللحظي `TransientPreviewChanged` والتحقق السريع للصفحة النشطة (`ValidateActivePage`) أثناء السحب والتحجيم والتدوير والقص، وإزالة تخصيصات الذاكرة في `HitTestEngine` (`ComputeSelectionBounds` و`HitTestHandles`)، وإضافة قص خارج الإطار (`QuickReject` Viewport Culling) وكاش LRU لتشكيل HarfBuzz وتخطيط النصوص والملصقات والصور المفلترة، واستبدال ظل الورقة بـ `SKMaskFilter` GPU سريع وشبكة النقاط بـ `SKShader` متكرر وتخطي رسم الخلفية والظل عند ملء الورقة للنافذة، وتخزين مؤشرات الماوس وموارد المساطر مع تكبير متناسب سلس للوحات اللمس (`Touchpad`).
