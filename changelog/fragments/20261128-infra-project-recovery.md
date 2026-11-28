---
type: fix
scope: infra
related_files:
  - src/Ziwa.Application/Persistence/ProjectWorkspace.cs:15
  - src/Ziwa.Infrastructure/Persistence/CrashGuard.cs:168
  - docs/SECURITY_AND_CLOUD.md:26
---
لم يعد التحرير المتواصل يؤجل لقطة التعافي إلى أجل غير محدد، وتكتمل اللقطة الجارية حتى إذا وصل تعديل جديد.
عند إعادة التشغيل يُقارن محتوى المشروع بالأصل، فلا يحجب تاريخ ملف أحدث تعديلات قابلة للاستعادة.
