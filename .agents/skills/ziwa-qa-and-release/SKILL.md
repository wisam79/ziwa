---
name: ziwa-qa-and-release
description: استخدمها لاختيار اختبارات Ziwa Studio المحلية وتشخيص إخفاقات .NET وAvalonia.Headless وVerify.Xunit، أو مراجعة بوابات CI وإصدار Windows والمثبّت والتحديثات.
---

# اختبارات Ziwa Studio والإصدار

## افحص التغييرات محلياً

نفّذ من جذر الحل. اختر أحد الأمرين حسب الحاجة؛ كلاهما يعرض خطة ولا يشغّل اختبارات ‎.NET‎:

- `node scripts/dev-check.mjs` يشغّل [فحوص السياسات](../../../scripts/dev-check.mjs) ويعرض أوامر محلية مقترحة. لا ينفّذ أي أمر `dotnet`، ونجاحه لا يثبت نجاح البناء أو الاختبارات.
- `node scripts/smart-test-select.mjs --working-tree` يعرض [خطة الاختبارات](../../../scripts/smart-test-select.mjs) لتغييرات شجرة العمل فقط. الاقتراحات المركّزة مستمدة من ملفات الاختبار المعدّلة مباشرةً؛ أما تغيير المصدر فقد يستدعي تغطية مشاريع كاملة بحسب التبعيات. لا تعتبر المرشّح المحلي بديلاً عن هذه التغطية، ولا غياب اقتراح مركّز دليلاً على عدم الحاجة للاختبار.

للتغيير البرمجي، أضف [ملف سجل واحداً](../../../changelog/README.md) بمراجع صحيحة. شغّل التحقق المناسب بنفسك، مثلاً لتعديل سجل التراجع:

```powershell
dotnet restore Ziwa.sln
dotnet format Ziwa.sln --verify-no-changes --no-restore
dotnet build Ziwa.sln -c Release --no-restore
dotnet test tests/Ziwa.Application.Tests/Ziwa.Application.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~DocumentSessionAndCommandRegistryTests"
```

استخدم `--no-build` فقط بعد بناء `Release` مطابق للتغييرات، وإلا احذفه. تأكّد أن المرشّح شغّل الاختبارات المقصودة، وسجّل ما نُفّذ فعلاً وما بقي لـCI.

## اختر اختباراً يثبت السلوك

| التغيير | نقطة البدء |
| --- | --- |
| `Domain` | [هندسة القص](../../../tests/Ziwa.Domain.Tests/CropGeometryMathTests.cs): ثبات الصورة مع الدوران والقلب وتتبع المؤشر. |
| `Application` | [الجلسة والأوامر](../../../tests/Ziwa.Application.Tests/DocumentSessionAndCommandRegistryTests.cs): خطوة تراجع واحدة بعد معاينات متتالية، صفر عند الإلغاء، ورفض النتيجة القديمة. |
| `Rendering` | [تطابق العرض والتصدير](../../../tests/Ziwa.Rendering.Tests/VerticalSliceParityAndDpiTests.cs): مقارنة البكسلات مباشرة عند `300 DPI` وفحص ترويسات PNG وJPEG. يراجع `Verify.Xunit` [مرجعاً نصياً](../../../tests/Ziwa.Rendering.Tests/VerticalSliceParityAndDpiTests.VerticalSlice_ExportMetadataAndColorPresence_MatchesVerifiedBaseline.verified.txt) للبيانات والألوان؛ افحص الفرق قبل تحديثه. |
| `Infrastructure` | [الكتابة الذرية](../../../tests/Ziwa.Infrastructure.Tests/AtomicFileWriterTests.cs): بقاء الأصل وتنظيف الملفات المؤقتة عند الإلغاء. [المحدّث](../../../tests/Ziwa.Infrastructure.Tests/Phase5UpdaterAndDiagnosticsTests.cs): رفض الرابط غير الآمن أو البصمة المفقودة أو غير المطابقة. |
| `App` | استخدم [TestAppBuilder](../../../tests/Ziwa.App.Tests/TestAppBuilder.cs) و[دليل Avalonia.Headless](../avalonia-headless-testing/SKILL.md) لاختبار [المفتش والاختصارات](../../../tests/Ziwa.App.Tests/ContextualUiAndShortcutsHeadlessTests.cs). للعمليات المؤجلة اتبع [موثوقية سير العمل](../ziwa-workflow-reliability/SKILL.md) وحاكِ تبدّل الهدف أو إعادة فتح المستند أثناء الانتظار كما في [اختبارات الاستيراد](../../../tests/Ziwa.App.Tests/ImageImportOwnershipHeadlessTests.cs). |

## ما الذي تتحقق منه الأتمتة؟

- **[CI](../../../.github/workflows/ci.yml)** عند الدفع إلى `main` أو طلب دمج إليه أو التشغيل اليدوي: [مراجع التوثيق](../../../scripts/docs-gate.mjs) `--strict-refs`، [حدّ 500 سطر](../../../scripts/code-size-gate.mjs)، [اتساق الإصدار](../../../scripts/release.mjs) `--check`، [حفظ بيانات المستخدم](../../../scripts/installer-policy-check.mjs)، و[تدقيق Avalonia](../../../scripts/avalonia-audit.mjs) `--strict`. يحدّد المخطّط هل تُشغّل مهام ‎.NET‎ وأي مجموعات تتأثر؛ `run_all_tests` يفرض اختيار الكل يدوياً.
- **عند تشغيل مهام ‎.NET‎** يبني Linux وWindows بتكوين `Release`، ويتحقق Linux أيضاً من التنسيق. يستثني Linux اختبارات `OpenCvScanner` و`BundledYuNetModel` و`DocumentScannerHeadless`، وقد يتخطّى اختبارات الواجهة لتغيير خاص بويندوز. لا تطبّق مهمة Windows هذه الاستثناءات.
- **[الإصدار](../../../.github/workflows/release.yml)** عند وسم `v*` أو التشغيل اليدوي على Windows: افحص التوثيق وAvalonia وسياسة المثبّت، وطابق الوسم مع [Version](../../../Directory.Build.props) و[MyAppVersion](../../../installer/ZiwaStudio.iss) عبر `node scripts/release.mjs --check --tag vX.Y.Z` بعد استبدال رقم المثال. يلي ذلك الاستعادة والتنسيق والبناء واختبارات التغييرات منذ الوسم السابق، أو الكل عند غيابه أو طلب `run_all_tests`.
- **التوزيع:** ينشر المسار `win-x64` مستقلاً، ويُنتج ZIP ومثبّت Inno Setup وحزم Velopack. يولّد `ziwa-checksums.txt` لملفات `artifacts/release` ويجمع `CHANGELOG.md` من الشذرات؛ لا تعدّله يدوياً. تُرفع المخرجات، لكن إنشاء GitHub Release مشروط بمرجع `refs/tags/v*`، وليس بمجرد تمرير اسم الوسم يدوياً.
