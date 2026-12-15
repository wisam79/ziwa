---
type: fix
scope: ui
related_files:
  - src/Ziwa.App/Controls/MaskBrushCanvasControl.cs
  - src/Ziwa.App/Controls/ScannerQuadCanvasControl.cs
  - tests/Ziwa.App.Tests/Joint8AiMaskAndScannerHeadlessTests.cs
---
صقل متانة التفاعل والرسم في لوحتي الفرشاة والقناع وماسح المستندات: إغلاق ضربة الفرشاة وحفظها في سجل التراجع عند فقدان التقاط المؤشر (`OnPointerCaptureLost`) بدل تعليق السحب، وإنهاء سحب زوايا الماسح وإخفاء العدسة المكبّرة وإطلاق حدث اكتمال السحب عند فقدان الالتقاط، ومنع بدء الرسم أو التصاق الضربة بحافة الصورة عند النقر أو الخروج خارج حدود الصورة، وتغليف عمليات رسم Skia بحفظ واستعادة حالة اللوحة (`Save`/`RestoreToCount`). أُضيفت اختبارات Headless تغطي هذه الحالات لتصبح بوابة `avalonia-audit --strict` خالية من التنبيهات.
