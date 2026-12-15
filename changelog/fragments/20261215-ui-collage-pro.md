---
type: feat
scope: ui
related_files:
  - src/Ziwa.Domain/Collage/CollageModels.cs:1
  - src/Ziwa.Domain/Collage/PhysicalGridBuilder.cs:1
  - src/Ziwa.Application/Collage/CollageOperations.cs:1
  - src/Ziwa.Rendering/SceneRenderer.cs:198
  - src/Ziwa.Application/PrePress/PreflightChecker.cs:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Polish.cs:1
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml:354
  - src/Ziwa.App/Views/Inspector/InspectorPageView.axaml:116
  - docs/RENDERING_AND_PRINT_SPEC.md:12
---
تطوير احترافي لوضع الكولاج: تدوير دقيق وشفافية لصورة الخانة داخل القص بنفس مسار المعاينة/التصدير/الطباعة مع انتقالهما للوضع الحر، نطاقات مختلطة عمودية (`VerticalColumns`) وقوالب Hero جانبي وقصتين عموديتين وشريط أفلام، تطبيق الشبكة على كل الصفحات وإعادة ضبط جماعية للخانات، توزيع الفائض على خانات الصفحات القائمة قبل إنشاء صفحات جديدة، حفظ النطاقات المختلطة عند عكس الشبكة، وتنبيهات ما قبل طباعة للصور المنتظرة والخانات الفارغة مع إدخال معامل التدوير في حساب DPI الفعّال.
