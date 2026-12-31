---
type: feat
scope: ui
related_files:
  - src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.ContextualUx.cs:1
  - src/Ziwa.App/Views/Workspace/EmptyCanvasQuickStartView.axaml:1
  - src/Ziwa.App/Views/Workspace/InlineTextStyleBarView.axaml:1
  - src/Ziwa.App/Views/Workspace/FreeformQuickBarPopoversView.axaml:38
  - src/Ziwa.App/Views/Workspace/WorkspaceStatusBarView.axaml:14
  - src/Ziwa.App/Views/MainWindow.axaml:150
---
صقل تجربة المستخدم بمبدأ الظهور الذكي عند الحاجة الفعلية (Just-In-Time UX):
- شريط بدء عائم على الصفحة الفارغة (`EmptyCanvasQuickStartView`: صورة، نص، ملصق، مسح، هوية) يختفي تلقائياً عند إضافة أول عنصر.
- شريط تنسيق جزئي موضعي (`InlineTextStyleBarView`) يظهر داخل محرر النص فور تظليل أي عبارة، مع دعم `F2` / `Enter` للدخول السريع في تحرير النص أو الملصق أو قص الصورة.
- إظهار زر عمليات الأشكال (`Pathfinder`) في `QuickBar` وفي قائمة السياق مع تركيز تبويب التحديد تلقائياً، وقائمة «ذكاء اصطناعي وقص» للصور والملصقات، وفتح أدوات الذكاء المحلي تلقائياً.
- ترتيب سياقي ذكي في لوحة الأوامر (`Ctrl+K`) يرفع الأوامر المناسبة للتحديد الحالي لأعلى القائمة، وقراءة حية لأبعاد وزاوية العنصر المحدد في شريط الحالة.
