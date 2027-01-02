---
type: fix
scope: infra
related_files:
  - src/Ziwa.Application/Persistence/ProjectWorkspace.cs:69
  - src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.AiOperations.cs:19
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Diagnostics.cs:254
  - src/Ziwa.Application/Session/OperationTicket.cs:5
  - src/Ziwa.Infrastructure/Export/RasterExportBatch.cs:4
  - src/Ziwa.Application/Printing/PrintCalibrationPlanner.cs:55
  - src/Ziwa.App/Services/AppCrashBoundary.cs:45
  - AGENTS.md:1
  - .agents/skills/ziwa-workflow-reliability/SKILL.md:1
  - scripts/dev-check.mjs:1
  - scripts/smart-test-select.mjs:1
  - scripts/audit/audit-skills.mjs:1
---
تجمع أداة التطوير المحلية فحوص السياسات والمهارات وتقترح اختبارات للتعديلات غير الملتزم بها.
يستمر التعافي التلقائي عند تعذّر تحميل المكتبة، ويصل تنبيه الخطأ حتى عند فشل التسجيل. يتجاهل المحرر نتائج استيراد الصور ومعالجتها إذا تغيّر الهدف، حفاظًا على التعديلات وسجل الإعادة.
يحمي تصدير PNG وJPEG المرقّم الملفات الموجودة وينظف الدفعات غير المكتملة، وتحترم الطباعة الهوامش الفعلية للجهاز حتى عند طلب الطباعة بلا حدود.
