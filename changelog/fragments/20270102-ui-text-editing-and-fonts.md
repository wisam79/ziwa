---
type: feat
scope: ui
related_files:
  - src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.TextDraft.cs:1
  - src/Ziwa.App/Views/Workspace/InlineTextStyleBarView.axaml:1
  - src/Ziwa.App/Controls/FontFamilyPicker.axaml:1
  - src/Ziwa.App/Views/Inspector/Sections/InspectorTextEffectsSectionView.axaml:1
  - src/Ziwa.Application/Interaction/TextRunEditing.cs:1
  - src/Ziwa.Rendering/Typography/FontRegistry.cs:1
  - src/Ziwa.Rendering/Typography/RichTextKitRenderer.cs:1
  - tests/Ziwa.App.Tests/TypeToolHeadlessTests.cs:1
  - tests/Ziwa.Rendering.Tests/AreaTextRenderingTests.cs:1
---
معاينة حيّة على الورقة وتنسيق للتحديد في المسودات الجديدة والقائمة، مع تراجع وإعادة مستقلين واعتماد النص وتنسيقاته في خطوة واحدة.
بحث عربي في خطوط النص والملصقات مع عينات وآخر الخطوط المستخدمة وأوزان فعلية، وتحكم بحشوة الخلفية واستدارتها ولون الظل وإزاحته وتمويهه.
تحافظ المقاطع على مواضعها عند تعديل النص، وتراعي المعاينة والتصدير تباعد الفقرات والميل عند غياب وجه مائل.
