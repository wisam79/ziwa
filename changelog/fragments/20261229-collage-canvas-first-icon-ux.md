---
type: feat
scope: ui
related_files:
  - src/Ziwa.App/Themes/Icons.axaml:70
  - src/Ziwa.App/Controls/Viewport/ViewportModels.cs:34
  - src/Ziwa.App/Controls/Viewport/SkiaViewportHost.CollageSlotHandles.cs:1
  - src/Ziwa.App/Views/Workspace/SlotQuickBarButtonsView.axaml:1
  - src/Ziwa.App/Views/MainWindow.axaml:302
  - src/Ziwa.App/Views/Inspector/Sections/InspectorCollageGridSectionView.axaml:85
  - src/Ziwa.App/Views/Inspector/Sections/InspectorSlotCellSectionView.axaml:1
  - src/Ziwa.App/Views/Inspector/Sections/InspectorSlotShapeAndPositionSectionView.axaml:1
  - src/Ziwa.App/Views/Inspector/Sections/InspectorSlotFillSectionView.axaml:1
---
إعادة تصميم واجهة التحكم بالكولاج لتكون أيقونية وخفيفة وتفاعلية مباشرة على الكانفاس:
- إضافة مقابض تفاعلية مباشرة على الخانة المحددة (`SkiaViewportHost.CollageSlotHandles.cs`): مقبض تحريك علوي داخلي، مقبض إمالة خارجي علوي، ومقبض تحجيم زاوي داخلي (بلا حاجة لضغط `Shift`) مع إعادة الضبط بالنقر المزدوج.
- استخراج `SlotQuickBarButtonsView` لشريط الكانفاس السياقي بأيقونات فورية ونوافذ منبثقة (`Flyout`) لاختيار الأشكال الـ22 والأركان والتقسيم/الدمج/الترتيب والقفل والقص.
- تبسيط وتنظيف أقسام مفتش الكولاج الأربعة باستبدال عشرات الأزرار النصية بأشرطة أيقونات موحّدة (`toolGroup`) وقوائم `المزيد` وطيّ الأشكال والموضع والإمالة الدقيقة داخل `Expander`.
