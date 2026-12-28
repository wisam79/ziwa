---
type: refactor
scope: infra
related_files:
  - scripts/code-size-gate.mjs:1
  - scripts/avalonia-audit.mjs:1
  - .github/workflows/ci.yml:32
  - src/Ziwa.App/Controls/SkiaViewportHost.cs:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.cs:1
  - src/Ziwa.App/Views/Inspector/InspectorPropertiesView.axaml:1
  - src/Ziwa.App/Views/Inspector/InspectorPageView.axaml:1
  - src/Ziwa.App/Views/MainWindow.axaml:1
---
إعادة هيكلة معمارية شاملة وتنظيف للكود عبر جميع مشاريع الحل والاختبارات والسكربتات بحيث لا يتجاوز أي ملف (`.cs`، `.axaml`، `.mjs`) حد `500` سطر، مع الإبقاء على واجهات الملفات الأصلية وتنظيم الأجزاء المستخرجة داخل مجلدات فرعية متخصصة (`Layout/`, `Presets/`, `Catalog/`, `Validators/`, `Scene/`, `Scan/`, `Masking/`, `Encoder/`, `Operations/`, `Server/`, `Internal/`, `Pipeline/`, `Cloud/`, `Sqlite/`, `Interop/`, `Viewport/`, `Options/`, `MainWindow/`, `Sections/`, `audit/`). أُضيفت بوابة `scripts/code-size-gate.mjs` ورُبطت بمسار CI لمنع تضخم الملفات مستقبلاً.
