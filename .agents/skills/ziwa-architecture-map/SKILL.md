---
name: ziwa-architecture-map
description: استخدمها عند تتبّع ميزة أو تحديد طبقتها في Ziwa Studio، أو تعديل نموذج المستند والإحداثيات وأوضاع التحرير والأوامر والاختصارات والتراجع والإعادة (Undo/Redo).
---

# خريطة معمارية Ziwa Studio

ابدأ من [الحل](../../../Ziwa.sln) و[جذر تركيب الخدمات](../../../src/Ziwa.App/Bootstrapper.cs). عند اختلاف [المخطط المعماري](../../../docs/ARCHITECTURE.md) عن التنفيذ، تحقّق من مراجع المشاريع والتسجيل الفعلي للخدمات.

## أين تضع التغيير؟

| المشروع | المسؤولية والحدود |
| --- | --- |
| [Domain](../../../src/Ziwa.Domain/Models/ZiwaDocument.cs) | نماذج `ZiwaDocument` و`PageModel` و[عقد المشهد](../../../src/Ziwa.Domain/Models/SceneNodes.cs) وقواعد [SchemaValidator](../../../src/Ziwa.Domain/Validation/SchemaValidator.cs). لا تخزّن حالة الواجهة في المستند. |
| [Application](../../../src/Ziwa.Application/Session/DocumentSession.cs) | `DocumentSession` للتحرير والتحديد والسجل، و[ProjectWorkspace](../../../src/Ziwa.Application/Persistence/ProjectWorkspace.cs) للفتح والحفظ والتعافي. يعرّف عقود الخدمات ويعتمد من مشاريع الحل على `Domain` فقط. |
| [Rendering](../../../src/Ziwa.Rendering/SceneRenderer.cs) | يرسم `SceneRenderer` الصفحة عبر SkiaSharp. يعتمد من مشاريع الحل على `Domain` فقط؛ أبقِ منطق الرسم المشترك خارج الواجهة. |
| [Infrastructure](../../../src/Ziwa.Infrastructure/DependencyInjection/InfrastructureServiceCollectionExtensions.cs) | يربط خدمات التخزين والمعالجة والرسم بعقود التطبيق، مثل [ZiwaProjectStore](../../../src/Ziwa.Infrastructure/Persistence/ZiwaProjectStore.cs) لتنفيذ [IProjectStore](../../../src/Ziwa.Application/Persistence/ProjectContracts.cs). |
| [Platform.Windows](../../../src/Ziwa.Platform.Windows/Printing/GdiPrintSpooler.cs) | يعزل تكامل Windows، مثل `GdiPrintSpooler` خلف [IPrintSpooler](../../../src/Ziwa.Application/Printing/PrintModelsAndContracts.cs). |
| [App](../../../src/Ziwa.App/Ziwa.App.csproj) | واجهة Avalonia وربط الخدمات؛ مرجع Windows مشروط بالمنصة. لا تنفّذ عمليات الملفات أو الشبكة مباشرة في Views أو ViewModels، ولا تستورد Avalonia في الطبقات الثلاث الأولى. |

## من المؤشر إلى الصفحة

- ميّز بين `Freeform` و`Collage` في [EditorWorkflow](../../../src/Ziwa.Domain/Primitives/GeometryAndStyle.cs). استهدف العقدة بـ`NodeId` أو خانة الكولاج بـ`SlotId`، ولا تستنتج الهدف من اللوحة المفتوحة. راجع [اختبار فصل الوضعين](../../../tests/Ziwa.App.Tests/WorkspaceModeSeparationHeadlessTests.cs).
- خزّن أبعاد الصفحة وحدود العناصر بالمليمتر. استخدم [ViewportTransform](../../../src/Ziwa.Rendering/Viewport/ViewportTransform.cs) للتحويل بين `DIP` والمليمتر (`DipToPageMm` و`PageMmToDip`)، و[DomainMath](../../../src/Ziwa.Domain/Math/DomainMath.cs) للتحويل بحسب دقة الإخراج (`MmPerInch = 25.4`).
- [SkiaViewportHost](../../../src/Ziwa.App/Controls/Viewport/SkiaViewportHost.DrawOperation.cs) جزء من `App`؛ يضبط المقياس ثم يستدعي `RenderPage` مع `IsPreScaledToMillimeters: true`. لا تطبّق المقياس مرتين ولا تُصدّر مقابض التحديد. راجع [رسم عناصر Avalonia](../avalonia-controls-and-rendering/SKILL.md) و[مسار الطباعة](../skia-print-pipeline/SKILL.md).

## من الأمر إلى سجل التراجع

1. سجّل `CommandDefinition` في [CommandRegistry](../../../src/Ziwa.Application/Commands/CommandRegistry.cs) بمعرّف `CommandId` وعنوان واختصار وفئة و`CanExecute` و`ExecuteAsync`. اتبع [أوامر التحرير](../../../src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.CoreCommands.cs) مثل `edit.undo` و`image.maskWithShape`، أو [أوامر العرض](../../../src/Ziwa.App/ViewModels/MainWindow/MainWindowViewModel.AppCommands.cs) مثل `app.commandPalette` (`Ctrl+K`). مرّر التنفيذ عبر `TryExecuteAsync` أو `TryExecuteShortcutAsync` بدل تكرار المنطق في الواجهة.
2. للتغيير المنفرد استخدم [ApplyCommand](../../../src/Ziwa.Application/Session/DocumentSession.PreviewAndHistory.cs)؛ فهو يلغي المعاينة القائمة أولاً. يحفظ [UndoRedoStack](../../../src/Ziwa.Application/Session/UndoRedoStack.cs) لقطتي `Before` و`After` في `UndoSnapshotEntry`، بحدّ 100 خطوة. يدمج التعديلات المتتالية ذات `coalesceKey` غير الفارغ نفسه خلال 400 مللي ثانية افتراضياً، ويمسح الإعادة عند تسجيل تغيير جديد.
3. للسحب ابدأ بـ`BeginInteraction` ثم كرّر `UpdateTransientPreview`. اعرض `EffectiveDocument` واستجب لـ`TransientPreviewChanged` دون إعادة بناء الواجهة كلها. يسجّل `CommitInteraction` خطوة واحدة عند التغيّر؛ يتخلّى `CancelInteraction` عن المعاينة بلا خطوة. للقص استخدم `CommitCropMode` أو `ExitCropMode`؛ لا تفترض أن رفع المؤشر ينهي وضع القص.
4. يزيد `ReplaceDocument` قيمة `Generation` ويمسح السجل، بينما تزيد `Revision` أيضاً مع التعديلات والتراجع والإعادة الناجحة. للنتيجة المؤجلة التقط [OperationTicket](../../../src/Ziwa.Application/Session/OperationTicket.cs) قبل الانتظار وتحقّق من الهدف عند العودة؛ مطابقة المراجعة حرفياً اختيارية. اتبع [موثوقية سير العمل](../ziwa-workflow-reliability/SKILL.md) و[اختبارات الجلسة والأوامر](../../../tests/Ziwa.Application.Tests/DocumentSessionAndCommandRegistryTests.cs).

للواجهة راجع [الإدخال والاختصارات](../avalonia-input-desktop-and-a11y/SKILL.md) و[الربط والتنسيق](../avalonia-fluent-ui/SKILL.md)، ثم [اختيار الاختبارات](../ziwa-qa-and-release/SKILL.md).
