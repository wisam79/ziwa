---
name: dotnet-platform-ai
description: "استخدمها عند تعديل حفظ مشاريع .ziwa وفهرس SQLite والتعافي، موارد Windows GDI، جسر الهاتف Kestrel، الذكاء المحلي ONNX وOpenCV، الترميم عبر Modal أو جلسات Supabase وRLS."
---

# خدمات المنصة والتخزين والذكاء الاصطناعي في Ziwa

ابدأ من [تسجيل خدمات البنية التحتية](../../../src/Ziwa.Infrastructure/DependencyInjection/InfrastructureServiceCollectionExtensions.cs). ما لم تُحقن خيارات أخرى، يحدد `ZIWA_DATA_DIRECTORY` جذر البيانات، وإلا يُستخدم `LocalApplicationData/ZiwaStudio`. مجلد النماذج الافتراضي `Models` تحت هذا الجذر. راجع [مهارة الموثوقية](../ziwa-workflow-reliability/SKILL.md) عند التعامل مع الإلغاء أو تبديل المشروع أو وصول نتيجة متأخرة.

## المشروع والفهرس والحفظ الذري

- ملف `.ziwa` هو أرشيف ZIP، وليس صفاً في SQLite. يجمع [ZiwaProjectStore](../../../src/Ziwa.Infrastructure/Persistence/ZiwaProjectStore.cs) المستند وأوصاف الأصول في `manifest.json` والبيانات في `assets/{id}.bin`. تحقّق من الأسماء والتفرّد والأحجام وSHA-256 وترابط الأصول قبل الاستعادة. الحدود: 4096 أصلاً، 128 MiB للأصل، 512 MiB لمجموع بيانات الأصول، و10 MiB للبيان.
- مرّر المستند عبر [ProjectDocumentSerializer](../../../src/Ziwa.Application/Persistence/ProjectDocumentSerializer.cs) لرفض خصائص JSON المكررة، وترحيل الإصدارات بالتسلسل والتحقق عبر [SchemaValidator](../../../src/Ziwa.Domain/Validation/SchemaValidator.cs). لا تتجاوز فحص القيم المنتهية والأبعاد والمراجع عند الاستيراد.
- استخدم [AtomicFileWriter](../../../src/Ziwa.Infrastructure/IO/AtomicFileWriter.cs): ملف مؤقت فريد في المجلد نفسه، `FlushAsync` ثم `Flush(flushToDisk: true)`، فحص الإلغاء قبل `File.Move(..., overwrite: true)`، وتنظيف المؤقت في `finally`. يجب ألّا يستبدل الفشل أو الإلغاء الأصل بملف ناقص.
- [SqliteProjectRepo](../../../src/Ziwa.Infrastructure/Persistence/SqliteProjectRepo.cs) يفهرس المشاريع في `projects.db` مع WAL والمفاتيح الخارجية ومعاملات SQL المربوطة. افصل نجاح حفظ الملف عن فشل تحديث الفهرس. عند [استعادة نسخة المكتبة](../../../src/Ziwa.Infrastructure/Persistence/Sqlite/SqliteProjectRepo.Backup.cs) ارفض تجاوز المسارات ولا تستبدل مشروعاً موجوداً.

## التعافي ليس حفظاً فوق المشروع

1. يعتمد [ProjectWorkspace](../../../src/Ziwa.Application/Persistence/ProjectWorkspace.cs) على بصمة المحتوى القابل للتحرير في `CommittedDocument`، لا على التحديد أو المعاينة المؤقتة. لا تعلّم تعديلات أحدث من اللقطة المحفوظة بأنها محفوظة. فشل تحميل المكتبة لا يعطّل التعافي.
2. يحدّد [مجدول التعافي](../../../src/Ziwa.Application/Persistence/ProjectWorkspace.RecoveryAndAutosave.cs) موعد الالتقاط بعد 5 ثوانٍ من الهدوء افتراضياً، أو 60 ثانية من أول تعديل مستمر، أيهما أقرب. يمر الالتقاط عبر بوابة العمليات، ويعيد المحاولة عند الفشل. الرجوع إلى الحالة المحفوظة يمسح تعافي الجلسة الحالية.
3. يحجز [CrashGuard](../../../src/Ziwa.Infrastructure/Persistence/CrashGuard.cs) ملف `session.lock` في مجلد جلسة تحت `recovery`. يكتب `snapshot-*.ziwa` ثم ينشر `manifest.json` ذرياً قبل حذف اللقطة السابقة. تجاهل الجلسات الحية، وقارن البصمات لا أوقات الملفات؛ تعذّر قراءة الأصل لا يخفي لقطة سليمة. `CompleteAsync` للإغلاق النظيف؛ `Dispose` وحده يترك بيانات التعافي.
4. بعد تحميل اللقطة افحص `Generation` و`Revision` قبل استبدال المستند. استعد الأصول وافتح النسخة بلا مسار وبحالة غير محفوظة، وأبقِ لقطة المصدر حتى نجاح الحفظ باسم جديد.

## جسر الهاتف

- الوضع الأولي في [واجهة الجسر](../../../src/Ziwa.App/ViewModels/MainWindowViewModel.PhoneBridge.cs) هو `Cloud`، و[خدمة Kestrel](../../../src/Ziwa.Infrastructure/Bridge/KestrelPhoneBridgeService.cs) تستمع افتراضياً على `127.0.0.1`. اختيار `LocalLan` صراحةً يسمح بالاستماع على الشبكة المحلية؛ لا توسّع الربط تلقائياً عند تعذّر السحابة. استخدم المنفذ المرتبط فعلاً في QR، لا المنفذ المفضّل `8741` بالضرورة. إخفاء النافذة ليس إيقافاً للجلسة.
- ميّز رمز رابط الاقتران عن مصادقة [الرفع](../../../src/Ziwa.Infrastructure/Bridge/Server/KestrelPhoneBridgeService.Server.cs): يتطلب `POST /upload` و`POST /api/upload` ترويسة `X-Bridge-Token` ومقارنة ثابتة الزمن، ولا يكفي معامل الرابط. أبقِ `no-store` و`nosniff` وسياسة محتوى صفحة الكاميرا. افحص الجيل قبل قبول النتيجة.
- طبّق [حد الرفع الافتراضي](../../../src/Ziwa.Domain/Bridge/PhoneBridgeModels.cs) البالغ 50 MiB على الطلب والقراءة الفعلية، بما فيها `multipart` وغياب `Content-Length`. اختبر `401` للرمز المرفوض و`413` للحجم و`415` للتوقيع غير المدعوم و`400` للصورة غير المقروءة. في الاستيراد من القرص استخدم [FileImageAssetImporter](../../../src/Ziwa.Infrastructure/Assets/FileImageAssetImporter.cs) بدل الثقة بالامتداد.
- مع جلسة سحابية صالحة تستخدم [المزامنة](../../../src/Ziwa.Infrastructure/Bridge/Server/KestrelPhoneBridgeService.CloudSync.cs) Realtime واستطلاعاً احتياطياً. احصر [ملفات التخزين](../../../src/Ziwa.Infrastructure/Bridge/Server/KestrelPhoneBridgeService.CloudStorage.cs) ببادئة المستخدم والجلسة، وتحقّق من المسار والحجم والتوقيع والأبعاد، ثم حاول حذف الصورة بعد استيرادها. لا تسجّل رابط الاقتران أو الرموز أو الصور الخام.

## الذكاء المحلي والسحابي

- **العزل والتأطير:** يعيد [OnnxSessionHost](../../../src/Ziwa.Infrastructure/Ai/OnnxSessionHost.cs) استخدام الجلسات تحت قفل. يستخدم [عزل الخلفية](../../../src/Ziwa.Infrastructure/Ai/OnnxBackgroundRemover.cs) `background-remover.onnx` عند وجوده ونموذجاً مضمّناً عند غيابه، ثم ينقّح الشفافية. احتفظ بالأصل والمنزوع كأصلين منفصلين. يجرّب [تأطير الوجه](../../../src/Ziwa.Infrastructure/Ai/OnnxFaceFramingService.cs) YuNet عند توافره ما لم يوجد نموذج مخصّص غير YuNet، ثم مسار ONNX المخصّص أو المضمّن. لا تساوِ غياب النموذج بتلفه.
- **المسح:** يجمع [OpenCvDocumentScanner](../../../src/Ziwa.Infrastructure/Scanner/OpenCvDocumentScanner.cs) مرشحي OpenCV مع الكشف العصبي الاختياري ثم يصحّح المنظور. يعطي [كاشف الزوايا](../../../src/Ziwa.Infrastructure/Scanner/OnnxDocumentCornerDetector.cs) الأولوية لـ `document-scanner.onnx` ثم DocAligner المرفق مع فحص SHA-256 افتراضياً. أبقِ المعالجة الثقيلة خارج خيط الواجهة ومرّر `CancellationToken` وافحصه بين المراحل.
- **الترميم السحابي:** يستخدم [ModalAiUpscaler](../../../src/Ziwa.Infrastructure/Ai/ModalAiUpscaler.cs) ميزانية إلغاء مرتبطة بطلب المستخدم، [افتراضها 180 ثانية](../../../src/Ziwa.Infrastructure/Ai/CloudAiOptions.cs) وليست `HttpClient.Timeout`. حافظ على فحص الحصة عند توافره، وJWT المستخدم في `Bearer` ومعرّف UUID واحد لـ `Idempotency-Key` و`X-Request-Id`. لا تُعد محاولة الطلب المدفوع تلقائياً، حتى عند انتهاء المهلة أو `409`.
- **الجلسات والصلاحيات:** ميّز [رفض تجديد الجلسة](../../../src/Ziwa.Infrastructure/Auth/Internal/SupabaseAuthClient.SessionAndLicense.cs) عن انقطاع الشبكة أو تدوير متزامن للرمز. لا تضمّن أسرار الخادم في العميل. راجع [سياسة الأمان والسحابة](../../../docs/SECURITY_AND_CLOUD.md) قبل تعديل RLS؛ قيّد `search_path` لدوال `SECURITY DEFINER` وصرّح بمعنى `NULL` في شروط التعليق (`IS NOT TRUE` يقبل `NULL`).

## موارد Windows

حرّر `HDC` وذاكرة `DEVMODE` ومقبض الطابعة حتمياً عبر [GdiSafeHandles](../../../src/Ziwa.Platform.Windows/Printing/GdiSafeHandles.cs) كما في [GdiPrintSpooler](../../../src/Ziwa.Platform.Windows/Printing/GdiPrintSpooler.cs). لحساب الهوامش الفعلية وتذاكر الطباعة الذكية راجع [مهارة الرسم والطباعة](../skia-print-pipeline/SKILL.md).

## اختبارات الانحدار

اختر من جذر المستودع المجموعة الموافقة للتغيير:

- [الكتابة الذرية](../../../tests/Ziwa.Infrastructure.Tests/AtomicFileWriterTests.cs)، [الأرشيف والفهرس والتعافي](../../../tests/Ziwa.Infrastructure.Tests/Phase4PersistenceTests.cs)، [توقيت الالتقاط وتزامن الحفظ](../../../tests/Ziwa.Application.Tests/Phase4ProjectWorkspaceTests.cs)، [فشل بدء التعافي](../../../tests/Ziwa.Application.Tests/Phase4ProjectWorkspaceTests.Recovery.cs).
- [العزل والتأطير](../../../tests/Ziwa.Infrastructure.Tests/Phase4OnnxOfflineAiTests.cs)، [اختيار نموذج المستند](../../../tests/Ziwa.Infrastructure.Tests/Phase4OnnxDocumentDetectorTests.cs)، [المسح والإلغاء](../../../tests/Ziwa.Infrastructure.Tests/Phase4OpenCvScannerTests.cs).
- [الرفع والمزامنة](../../../tests/Ziwa.Infrastructure.Tests/Phase5PhoneBridgeTests.cs)، [إخفاء الجسر والإدراج](../../../tests/Ziwa.App.Tests/Phase5PhoneBridgeHeadlessTests.cs)، [مهلة Modal ومنع التكرار](../../../tests/Ziwa.Infrastructure.Tests/Phase4ModalAiUpscalerTests.cs)، [تدوير الجلسات](../../../tests/Ziwa.Infrastructure.Tests/Phase5SupabaseAuthAndLicensingTests.cs).

```bash
dotnet test tests/Ziwa.Infrastructure.Tests -c Release --filter "FullyQualifiedName~AtomicFileWriterTests|FullyQualifiedName~Phase4PersistenceTests"
dotnet test tests/Ziwa.Application.Tests -c Release --filter "FullyQualifiedName~Phase4ProjectWorkspaceTests"
dotnet test tests/Ziwa.Infrastructure.Tests -c Release --filter "FullyQualifiedName~Phase4OnnxOfflineAiTests|FullyQualifiedName~Phase4OnnxDocumentDetectorTests|FullyQualifiedName~Phase4OpenCvScannerTests"
dotnet test tests/Ziwa.Infrastructure.Tests -c Release --filter "FullyQualifiedName~Phase5PhoneBridgeTests|FullyQualifiedName~Phase4ModalAiUpscalerTests|FullyQualifiedName~Phase5SupabaseAuthAndLicensingTests"
dotnet test tests/Ziwa.App.Tests -c Release --filter "FullyQualifiedName~Phase5PhoneBridgeHeadlessTests"
```
