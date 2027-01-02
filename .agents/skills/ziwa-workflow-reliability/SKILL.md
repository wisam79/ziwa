---
name: ziwa-workflow-reliability
description: استخدمها عند فقد تعديل في Ziwa أو استبدال صورة بعد تبديل المشروع أو التحديد، أو وصول نتيجة بعد التراجع أو الإلغاء، أو تعطل الحفظ التلقائي أو تصدير دفعة جزئية. تتبّع ملكية العملية واكتب اختبارًا حتميًا قبل الإصلاح.
---

# موثوقية سير العمل في Ziwa

ابدأ بما يجب أن يبقى دون تغيير: المستند المفتوح، الصورة المعروضة، سجل الإعادة، الملف الأصلي أو وجهة التصدير. حدّد آخر لحظة يستطيع فيها المستخدم تغيير هذا الشيء وأول موضع يكتب فيه التطبيق النتيجة. لا تفترض أن الإلغاء سيوقف خدمة خارجية فورًا.

## اختر مسارًا واحدًا بحسب العَرَض

| العَرَض | موضع الفحص | اختبار مرجعي |
|---|---|---|
| صورة وصلت إلى مشروع أو خانة أخرى | [الاختيار والاستبدال](../../../src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.AiOperations.cs) و[السحب](../../../src/Ziwa.App/ViewModels/MainWindowViewModel.Diagnostics.cs) | [ImageImportOwnershipHeadlessTests](../../../tests/Ziwa.App.Tests/ImageImportOwnershipHeadlessTests.cs) |
| رجعت صورة قديمة بعد التراجع | [OperationTicket](../../../src/Ziwa.Application/Session/OperationTicket.cs) و[TryApplyAsyncResult](../../../src/Ziwa.Application/Session/DocumentSession.PreviewAndHistory.cs) | [Phase4CloudAiCoordinatorTests](../../../tests/Ziwa.Application.Tests/Phase4CloudAiCoordinatorTests.cs) |
| توقف التعافي أو ظهرت حالة حفظ غير صحيحة | [التهيئة والحفظ](../../../src/Ziwa.Application/Persistence/ProjectWorkspace.cs) و[الجدولة](../../../src/Ziwa.Application/Persistence/ProjectWorkspace.RecoveryAndAutosave.cs) | [Phase4ProjectWorkspaceTests](../../../tests/Ziwa.Application.Tests/Phase4ProjectWorkspaceTests.Recovery.cs) |
| تضررت دفعة PNG/JPEG أو بقيت ملفات بعد الإلغاء | [PageExportService](../../../src/Ziwa.Infrastructure/Export/PageExportService.cs) و[RasterExportBatch](../../../src/Ziwa.Infrastructure/Export/RasterExportBatch.cs) | [Phase3ExportServiceTests](../../../tests/Ziwa.Infrastructure.Tests/Phase3ExportServiceTests.cs) |

لمشكلة قصّ الحواف أو قياس الورقة انتقل إلى [مهارة الطباعة](../skia-print-pipeline/SKILL.md). لمشكلة عرض أو إدخال استخدم [اختبار الواجهة](../avalonia-headless-testing/SKILL.md).

## أعد إنتاج المشكلة قبل تغيير السلوك

1. شغّل المسار الفعلي باستخدام بديل محلي للخدمة البطيئة. اجعل `TaskCompletionSource` مع `RunContinuationsAsynchronously` يعلن بدء العمل، وأوقف النتيجة إلى أن تغيّر الحالة. استخدم `WaitAsync` بمهلة لكشف التعليق، لا `Task.Delay` لضبط الترتيب. للتعافي استخدم `ManualClock` من الاختبار المرجعي.
2. غيّر شرطًا واحدًا: أعد فتح مستند بالمعرّفات نفسها، بدّل التحديد، نفّذ Undo أو ألغِ العملية. حرّر النتيجة حتى إن تجاهل البديل الإلغاء. افحص الحالة وسجل Undo/Redo لا رسالة النجاح فقط.
3. للإدراج في الصفحة النشطة، التقط تذكرة قبل أول انتظار وافحص `Generation` والصفحة والهدف الأصلي قبل التطبيق. الخانة الفارغة هدف إدراج صالح، بينما معالجة صورة تحتاج خانة ممتلئة. لا تنقل نتيجة إلى التحديد الجديد.
4. للمعالجة، قارن الصورة الحالية بالمصدر المتوقع، وتحقق من الأصل أيضًا إذا استُخدم في المعالجة. تجنّب رفض تعديل غير مرتبط بلا داعٍ؛ اطلب تطابق `Revision` فقط إذا اعتمدت النتيجة على نسخة المستند كاملة.
5. للملفات استخدم مجلد اختبار مؤقتًا وملفًا سابقًا بمحتوى معروف. حاكِ فشل الكتابة الثانية وتعارض اسم متأخر، وافحص المحتوى والبقايا. ذرية ملف واحد لا تجعل الدفعة كلها معاملة ذرية عند انقطاع الكهرباء.
6. أعد الاختبار مع عدم تغيير الهدف: يجب أن تنجح العملية مرة واحدة، وتنتج خطوة تراجع واحدة للتعديل. افحص أيضًا استعادة الحالة بعد الفشل وإمكان إعادة المحاولة.

مثال «عند اختيار صورة ثانية أثناء الاستبدال تتغيّر الصورة الخطأ»:

```powershell
dotnet test tests/Ziwa.App.Tests -c Release --filter "FullyQualifiedName~ImageImportOwnershipHeadlessTests"
```

أبلغ عن التسلسل الذي كشف المشكلة، وما بقي محفوظًا بعد الإصلاح، ونتيجة الاختبار قبل وبعد، وما حُوكي بدل تشغيل خدمة حقيقية. راجع [بوابات الجودة](../ziwa-qa-and-release/SKILL.md) قبل التسليم.
