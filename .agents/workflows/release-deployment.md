# مسار التحقق من الإصدار

المرجع التنفيذي: [سير الإصدار](../../.github/workflows/release.yml) و[مهارة الجودة](../skills/ziwa-qa-and-release/SKILL.md).

1. افحص `git status --short` و[مدخلات سجل التغيير](../../changelog/README.md). لا تنظّف شجرة العمل بحذف تعديلات غير ملتزم بها.
2. نفّذ `node scripts/dev-check.mjs`، وتحقّق من تطابق الإصدار بين `Directory.Build.props` و[المثبّت](../../installer/ZiwaStudio.iss) والوسم المطلوب. راجع بناء `Release` والتنسيق ونتائج الاختبارات؛ نجاح فحوص Node وحدها ليس اعتمادًا للإصدار.
3. بعد الإذن فقط، راقب تشغيل GitHub Actions المعني. تحقّق من أرشيف ZIP المحمول، ومثبّت Inno Setup، وحزم Velopack وبياناتها، وملف `ziwa-checksums.txt` لأصول `artifacts/release`. لا تفترض شمول بصماته مجلد Velopack المنفصل. يُجمع `CHANGELOG.md` آليًا.
4. رفع نواتج البناء كـ artifacts لا يعني نشر GitHub Release؛ خطوة النشر مشروطة بمرجع `refs/tags/v…`. تحقق من الإصدار المنشور وأصوله بعد النشر المأذون، ولا تعتبر التشغيل المتخطى نجاحًا للاختبارات.
