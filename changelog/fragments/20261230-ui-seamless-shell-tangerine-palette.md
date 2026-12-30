---
type: feat
scope: ui
related_files:
  - src/Ziwa.App/Themes/Tokens.axaml:1
  - src/Ziwa.App/Themes/WorkspaceStyles.axaml:1
  - src/Ziwa.App/Views/MainWindow.axaml:1
  - src/Ziwa.App/Views/Workspace/CommandBarView.axaml:1
  - src/Ziwa.App/Views/Workspace/WorkspaceRailView.axaml:1
  - src/Ziwa.App/Views/Workspace/PageStripView.axaml:1
  - src/Ziwa.App/Views/Workspace/WorkspaceStatusBarView.axaml:1
  - docs/DESIGN_SYSTEM.md:1
---
إزالة التأطير الزائد (`Over-Islanding`) وتحويل الألواح المثبّتة (`CommandBar`، `WorkspaceRail`، إطار اللوحة، `Inspector`، `PageStrip`، `StatusBar`) إلى هيكل **Fluent 2** موحّد متصل يُفصل بخطوط شعرية `1px` فقط وتدرج أسطح هادئ (مع تقليص `RailWidth` إلى `56px` وإزالة الصناديق المزدوجة حول مجموعات الأوامر وعنوان المستند)، والإبقاء على الطفو السياقي فقط للورقة و`ContextualQuickBar` والقوائم والنوافذ المنبثقة. وتطبيق لوحة **ColorHunt** الدافئة (`#454545`، `#FF6000`، `#FFA559`، `#FFE6C7`) في الوضعين الداكن والفاتح بتباين متوافق (`WCAG >= 4.5:1`) وتطابق كامل `Light=95, Dark=95`.
