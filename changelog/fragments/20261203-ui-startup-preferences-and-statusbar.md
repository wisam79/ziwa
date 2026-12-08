---
type: feat
scope: ui
related_files:
  - src/Ziwa.App/Services/UserPreferences.cs:1
  - src/Ziwa.App/Services/WindowPlacementPersistence.cs:1
  - src/Ziwa.App/ViewModels/MainWindowViewModel.Startup.cs:1
  - src/Ziwa.App/Views/WelcomeView.axaml:1
  - src/Ziwa.App/Views/SettingsView.axaml:1
  - src/Ziwa.App/Views/Workspace/WorkspaceStatusBarView.axaml:1
  - tests/Ziwa.App.Tests/StartupExperienceAndPreferencesTests.cs:1
---
أُضيفت تجربة بدء حقيقية: شاشة ترحيب بقوالب جاهزة ومشاريع حديثة، واستعادة آخر مشروع، وحوار إعدادات للمظهر الثلاثي (حسب النظام/فاتح/داكن) وبدء التشغيل. تُحفظ التفضيلات في `settings.json` محلي مستقل عن ملفات المشاريع، مع استعادة موضع النافذة وحجمها.
أُصلح شريط الحالة بإضافة العمود الناقص حتى لا يتقاطع زر إلغاء الذكاء الاصطناعي مع زر إلغاء المشروع، وأُضيفت اختبارات للتفضيلات وشاشة الترحيب والثيم وعمود الشريط.
