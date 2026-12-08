---
type: refactor
scope: ui
related_files:
  - src/Ziwa.App/Views/MainWindow.axaml:112
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml:73
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Canvas.cs:27
  - src/Ziwa.App/Controls/SkiaViewportHost.cs:242
---
الزر الأيمن صار الموطن الوحيد لأفعال العنصر: قائمة اللوحة جُمعت في «تحويل | الترتيب | العرض» بدل ٣٠ عنصراً مسطّحاً، وبقيت الأفعال المباشرة (تحرير النص، الملصق، صورة الخانة، الحذف) في الأعلى.
حُذفت من المفتش بطاقة «أدوات الصورة» كاملة (استبدال، قص، تدوير، قلب، ملاءمة، ملء الورقة) وأزرار أفعال خانة الكولاج؛ لم يبقَ في المفتش إلا القيم وأوضاع ملء الخانة. زر «⋯» بجانب ملخص التحديد يفتح نفس قائمة الزر الأيمن عبر `OpenSelectionMenuCommand`، فلا تُفقد قابلية الاكتشاف ولا تتكرر الأوامر.
