---
type: feat
scope: ui
related_files:
  - src/Ziwa.Domain/Collage/CollageModels.cs:1
  - src/Ziwa.Domain/Collage/CollageCellLayoutEngine.cs:1
  - src/Ziwa.Domain/Collage/PhysicalGridBuilder.cs:1
  - src/Ziwa.Domain/Validation/SchemaValidator.cs:450
  - src/Ziwa.Application/Collage/CollageOperations.cs:629
  - src/Ziwa.App/Controls/SkiaViewportHost.cs:1
  - src/Ziwa.App/Controls/CollagePresetThumbControl.cs:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Polish.cs:1
  - src/Ziwa.App/Views/Inspector/InspectorPageView.axaml:115
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml:353
---
تطوير متقدم لوضع الكولاج والتحكم بالخلايا: بنية خلايا معيارية مخصصة (`CustomCells`) متوافقة رجعياً تدعم تقسيم الخلايا عمودياً وأفقياً ودمج الخلايا المتجاورة بالاتجاهات الأربع وحذف الخلية مع تمديد الجارة وسحب الفواصل مباشرة على لوحة الرسم بالالتقاط المغناطيسي وتوسيطها بالنقر المزدوج، مع توزيع متساوٍ وقلب التخطيط وضغط الفراغات وإزاحة الصور وتوزيع ذكي تلقائي حسب عدد الصور، وتحسين الواجهة بمعرض قوالب مرئي مصغّر ومصنّف وعدّادات ومنزلقات حية للفجوة والهامش ومصفوفة محاذاة بصرية `3×3` وبطاقة بنية وحجم الخلية في المفتش.
