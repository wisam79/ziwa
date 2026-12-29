---
type: feat
scope: ui
related_files:
  - src/Ziwa.Domain/Collage/CollageModels.cs:1
  - src/Ziwa.Domain/Collage/CollageSlotMath.cs:1
  - src/Ziwa.Rendering/Geometry/MaskPathBuilder.SlotShapes.cs:1
  - src/Ziwa.Rendering/Scene/SceneRenderer.Collage.cs:1
  - src/Ziwa.Application/Collage/Operations/CollageOperations.GeometryAndShapes.cs:1
  - src/Ziwa.App/Controls/CollageSlotShapeThumbControl.cs:1
  - src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.CollageGeometry.cs:1
  - src/Ziwa.App/Views/Inspector/Sections/InspectorSlotShapeAndPositionSectionView.axaml:1
---
إضافة منظومة متكاملة للتحكم بخانات الكولاج وأماكنها وأشكالها: 14 شكلاً هندسياً وعضوياً جديداً (22 شكلاً مرئياً عبر `Skia` مع معرض `CollageSlotShapeThumbControl`)، أركان مستقلة للزوايا الأربع مع أنماط جاهزة (قوس علوي/ورقة/عكسي)، إمالة الإطار `FrameRotationDeg` ومقياس الإطار `FrameScale`، الإزاحة الحرة `OffsetX/Y` بالسحب المباشر (`Shift+Drag`) أو `Ctrl+Shift+Arrow`، ترتيب الطبقات `ZOrder` (للمقدمة/للخلف)، الخانات العائمة وتكرار الخانة كعائمة، وتوزيعات مكانية جاهزة (`ScatterPolaroid`، `StaggeredCascade`، `SpotlightCenter`، `GridReset`) مع تطابق `Preview == Export == Print` و`CutContour`.
