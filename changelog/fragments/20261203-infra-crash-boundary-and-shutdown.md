---
type: fix
scope: infra
related_files:
  - src/Ziwa.App/Services/AppCrashBoundary.cs:1
  - src/Ziwa.Application/Commands/CommandRegistry.cs:1
  - src/Ziwa.Infrastructure/Persistence/CrashGuard.cs:1
  - src/Ziwa.Infrastructure/Bridge/KestrelPhoneBridgeService.cs:1
---
أُضيف حاجز أخطاء واحد للعملية يسجّل كل استثناء غير معالج ويعرضه ويحتوي أخطاء خيط الواجهة، فلم يبقَ `async void` في مسار الإفلات.
صار فشل أي أمر مُسجَّلاً ومرئياً في شريط الحالة بدل ضياعه في استدعاءات "أطلق وانسَ"، وصار إغلاق الخدمات غير حاصر بمهلة محددة.
حلقات جسر الهاتف الخلفية وكتل الفشل الصامتة فيها تُسجَّل الآن بدل الابتلاع، مع تغطية اختبارية لمسارات الفشل الجديدة.
