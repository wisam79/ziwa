---
type: feat
scope: ui
related_files:
  - src/Ziwa.App/Themes/Icons.axaml:1
  - src/Ziwa.App/Themes/WorkspaceStyles.axaml:1
  - src/Ziwa.App/Views/Workspace/WindowTitleBarView.axaml:1
  - src/Ziwa.App/Views/Workspace/CommandBarView.axaml:1
  - src/Ziwa.App/Views/Workspace/PageStripView.axaml:1
  - src/Ziwa.App/Views/Workspace/CropQuickBarView.axaml:1
  - src/Ziwa.App/Views/Workspace/FreeformQuickBarPopoversView.axaml:1
  - src/Ziwa.App/Views/AiMaskEditorView.axaml:1
  - src/Ziwa.App/Views/Dialogs/StickerStudioView.axaml:1
  - src/Ziwa.App/Views/Dialogs/PrintExportDialogView.axaml:1
  - src/Ziwa.App/Views/Inspector/Sections/InspectorSlotFillSectionView.axaml:1
  - src/Ziwa.App/Views/Inspector/Sections/InspectorTextFontSectionView.axaml:1
  - src/Ziwa.App/Views/MainWindow.axaml:1
  - docs/DESIGN_SYSTEM.md:1
  - tests/Ziwa.App.Tests/UiBugAuditRegressionsHeadlessTests.cs:1
---
ترقية جميع أيقونات `Themes/Icons.axaml` (`78` مفتاح `Icon*` ثابتاً) إلى مجموعة **Ziwa Pro Studio** متماسكة على شبكة بصرية `24×24` بحدود مستديرة الأطراف ومتجانسة الوزن (`~1.85–2.0px`) دون إضافة أي حزمة أو خط خارجي، مع تحسين الدلالات البصرية (`IconScanner`، `IconSeal`، `IconSticker`، `IconBrand`، `IconExport`، `IconFitPage`، `IconFocus`، `IconCollage`، `IconTemplates`، `IconPhoneBridge`، `IconSparkles`، `IconText`، `IconUndo/Redo`، `IconReset`)، وإصلاح الانعكاس الأفقي غير المقصود للأيقونات غير الاتجاهية داخل الواجهة العربية (مع إبقاء `rtlMirror` لأيقونات التاريخ والتنقل فقط)، واستبدال `IconMoon` بـ `IconInvert` في زر عكس ألوان الملصق وموازنة أحجام `IconMinus` و`IconChevronDown` وعلامة الشعار.
