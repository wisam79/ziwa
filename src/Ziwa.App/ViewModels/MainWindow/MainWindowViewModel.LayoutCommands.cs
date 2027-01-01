using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Application.Workspace;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private void RegisterLayoutAndCollageCommands()
    {
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("text.toggleFramingMode"),
            "تحويل بين نص نقطي ونص فقرة",
            string.Empty,
            "نصوص",
            () => IsTextSelected && SelectedNodes is [TextNode { IsLocked: false }],
            _ =>
            {
                ToggleTextFramingMode();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("text.fitFrame"),
            "ملاءمة إطار النص للمحتوى",
            string.Empty,
            "نصوص",
            () => IsTextSelected && SelectedNodes is [TextNode { IsLocked: false }],
            _ =>
            {
                FitTextFrameToContent();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("text.increaseSize"),
            "تكبير حجم الخط",
            "Ctrl+Shift+.",
            "نصوص",
            () => IsTextSelected && SelectedNodes is [TextNode { IsLocked: false }],
            _ =>
            {
                IncreaseTextFontSize();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("text.decreaseSize"),
            "تصغير حجم الخط",
            "Ctrl+Shift+,",
            "نصوص",
            () => IsTextSelected && SelectedNodes is [TextNode { IsLocked: false }],
            _ =>
            {
                DecreaseTextFontSize();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("text.alignRight"),
            "محاذاة النص لليمين",
            "Ctrl+Shift+R",
            "نصوص",
            () => IsTextSelected && !HasSelectedTextCurve && SelectedNodes is [TextNode { IsLocked: false }],
            _ =>
            {
                AlignTextRight();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("text.alignCenter"),
            "توسيط النص",
            "Ctrl+Shift+C",
            "نصوص",
            () => IsTextSelected && !HasSelectedTextCurve && SelectedNodes is [TextNode { IsLocked: false }],
            _ =>
            {
                AlignTextCenter();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("text.alignLeft"),
            "محاذاة النص لليسار",
            "Ctrl+Shift+L",
            "نصوص",
            () => IsTextSelected && !HasSelectedTextCurve && SelectedNodes is [TextNode { IsLocked: false }],
            _ =>
            {
                AlignTextLeft();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("insert.starShape"),
            "إدراج نجمة",
            string.Empty,
            "إدراج",
            () => true,
            _ => InsertDefaultShape(
                ShapeKind.Star,
                "نجمة خماسية",
                new RectMm(54.0, 95.0, 40.0, 40.0),
                new SolidShapeFill(new ColorRgba(242, 204, 96, 255)),
                new StrokeSpec(new ColorRgba(138, 75, 0, 255), 0.6),
                polygonSides: 5,
                innerRatio: 0.44)));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("insert.rectangleShape"),
            "إدراج مستطيل",
            string.Empty,
            "إدراج",
            () => true,
            _ => InsertDefaultShape(
                ShapeKind.Rectangle,
                "مستطيل",
                new RectMm(48.0, 88.0, 56.0, 36.0),
                new SolidShapeFill(new ColorRgba(11, 92, 171, 255)),
                new StrokeSpec(new ColorRgba(8, 56, 108, 255), 0.4))));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("insert.ellipseShape"),
            "إدراج دائرة / بيضاوي",
            string.Empty,
            "إدراج",
            () => true,
            _ => InsertDefaultShape(
                ShapeKind.Ellipse,
                "دائرة",
                new RectMm(54.0, 88.0, 42.0, 42.0),
                new SolidShapeFill(new ColorRgba(16, 148, 120, 255)),
                new StrokeSpec(new ColorRgba(10, 96, 76, 255), 0.4))));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("insert.lineShape"),
            "إدراج خط مستقيم",
            string.Empty,
            "إدراج",
            () => true,
            _ => InsertDefaultShape(
                ShapeKind.Line,
                "خط فاصل",
                new RectMm(40.0, 110.0, 70.0, 4.0),
                new SolidShapeFill(ColorRgba.Transparent),
                new StrokeSpec(new ColorRgba(30, 41, 59, 255), 1.0))));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("sticker.openStudio"),
            "استوديو الملصقات البارامتري",
            string.Empty,
            "ملصقات",
            () => true,
            _ =>
            {
                OpenNewStickerStudio();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("svg.toggleTint"),
            "تلوين الشعار",
            string.Empty,
            "SVG",
            () => IsSvgSelected,
            _ =>
            {
                if (SelectedNodes.FirstOrDefault() is SvgNode svg)
                {
                    ColorRgba? nextTint = svg.TintColor is null ? new ColorRgba(180, 35, 24, 255) : null;
                    _session.ApplyCommand("تلوين شعار SVG", doc => FreeformSceneOperations.SetSvgTint(doc, svg.Id, nextTint));
                }

                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("quickstart.idPhotoSheet"),
            "بدء سريع: شيت صور هوية 4×6",
            "Alt+1",
            "بداية سريعة",
            () => true,
            async ct =>
            {
                AssetId? sampleAsset = Document.Pages.SelectMany(p => p.Nodes).OfType<ImageNode>().FirstOrDefault()?.OriginalAssetId;
                if (await _projects.ReplaceAsync(QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.IdPhotoSheet4x6, sampleAsset), ct))
                {
                    IsProjectLibraryOpen = false;
                    StatusMessage = "فُتح شيت الهوية 4×6";
                }
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("quickstart.businessCard"),
            "بدء سريع: بطاقة عمل",
            "Alt+2",
            "بداية سريعة",
            () => true,
            async ct =>
            {
                if (await _projects.ReplaceAsync(QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.BusinessCardFront), ct))
                {
                    IsProjectLibraryOpen = false;
                    StatusMessage = "فُتح قالب البطاقة";
                }
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("quickstart.stickerSheet"),
            "بدء سريع: شيت ملصقات",
            "Alt+3",
            "بداية سريعة",
            () => true,
            async ct =>
            {
                if (await _projects.ReplaceAsync(QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.StickerSheetA5), ct))
                {
                    IsProjectLibraryOpen = false;
                    StatusMessage = "فُتح شيت الملصقات";
                }
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("quickstart.blankA4"),
            "بدء سريع: ورقة حرة A4",
            "Alt+4",
            "بداية سريعة",
            () => true,
            async ct =>
            {
                if (await _projects.ReplaceAsync(QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.BlankFreeformA4), ct))
                {
                    IsProjectLibraryOpen = false;
                    StatusMessage = "تم فتح ورقة حرة A4";
                }
            }));

        RegisterCollageCommands();
    }

    private void RegisterCollageCommands()
    {
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.transferFreeform"),
            "نقل التصميم الحر إلى الكولاج",
            string.Empty,
            "كولاج",
            () => ActivePage.CollageLayout is null,
            async ct =>
            {
                if (await _projects.ReplaceAsync(source => _transferService.TransferFreeformPageToCollage(
                    source.ActivePage, QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.IdPhotoSheet4x6)), ct))
                {
                    StatusMessage = "نُقل للكولاج (300 DPI)";
                }
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.insertIntoSelectedSlot"),
            "إدراج صورة في الخانة المحددة",
            string.Empty,
            "كولاج",
            () => IsCollageSlotSelected,
            ImportImageCoreAsync));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.clearAllSlots"),
            "تفريغ كل خانات الكولاج",
            string.Empty,
            "كولاج",
            () => IsCollageMode,
            _ => { ClearAllCollageSlots(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.enableOnPage"),
            "تفعيل شبكة الكولاج على الصفحة",
            string.Empty,
            "كولاج",
            () => !IsCollageMode,
            _ => { EnableCollageOnPage(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.disableGrid"),
            "إلغاء شبكة الكولاج من الصفحة",
            string.Empty,
            "كولاج",
            () => IsCollageMode,
            _ => { DisableCollageGrid(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.convertToFreeform"),
            "تحويل خانات الكولاج إلى عناصر حرة",
            string.Empty,
            "كولاج",
            () => IsCollageMode && ActivePage.CollageLayout!.Slots.Any(s => s.AssignedAssetId is { IsEmpty: false }),
            _ => { ConvertCollageToFreeform(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.autoPackSheet"),
            "أقصى تعبئة تلقائية للورقة",
            string.Empty,
            "كولاج",
            () => IsCollageMode,
            _ => { AutoPackCollageSheet(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.transposeGrid"),
            "تبديل صفوف وأعمدة الكولاج",
            string.Empty,
            "كولاج",
            () => IsCollageMode,
            _ => { TransposeCollageGrid(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.shuffleSlots"),
            "خلط ترتيب صور الكولاج",
            string.Empty,
            "كولاج",
            () => IsCollageMode && ActivePage.CollageLayout!.Slots.Count(s => s.AssignedAssetId is { IsEmpty: false }) >= 2,
            _ => { ShuffleCollageSlots(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.syncSlotToAll"),
            "تعميم تعديلات الخانة على كل الشيت",
            string.Empty,
            "كولاج",
            () => IsCollageMode && IsCollageSlotSelected,
            _ => { SyncSelectedSlotToSheet(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.distributeOverflowPages"),
            "توزيع الصور المنتظرة في صفحات جديدة",
            string.Empty,
            "كولاج",
            () => HasPendingCollageAssets,
            _ => { DistributePendingAcrossPages(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.clearPending"),
            "مسح قائمة انتظار الكولاج",
            string.Empty,
            "كولاج",
            () => HasPendingCollageAssets,
            _ => { ClearPendingCollageAssets(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.splitVertical"),
            "تقسيم خلية الكولاج عمودياً",
            string.Empty,
            "كولاج",
            () => CanSplitSelectedSlot,
            _ => { SplitSelectedSlotVertical(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.splitHorizontal"),
            "تقسيم خلية الكولاج أفقياً",
            string.Empty,
            "كولاج",
            () => CanSplitSelectedSlot,
            _ => { SplitSelectedSlotHorizontal(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.mergeRight"),
            "دمج خلية الكولاج مع اليمين",
            string.Empty,
            "كولاج",
            () => CanMergeSlotRight,
            _ => { MergeSelectedSlotRight(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.mergeLeft"),
            "دمج خلية الكولاج مع اليسار",
            string.Empty,
            "كولاج",
            () => CanMergeSlotLeft,
            _ => { MergeSelectedSlotLeft(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.mergeDown"),
            "دمج خلية الكولاج مع الأسفل",
            string.Empty,
            "كولاج",
            () => CanMergeSlotDown,
            _ => { MergeSelectedSlotDown(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.mergeUp"),
            "دمج خلية الكولاج مع الأعلى",
            string.Empty,
            "كولاج",
            () => CanMergeSlotUp,
            _ => { MergeSelectedSlotUp(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.deleteSlot"),
            "حذف خلية الكولاج المحددة",
            string.Empty,
            "كولاج",
            () => CanDeleteSelectedSlot,
            _ => { DeleteSelectedSlot(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.equalizeCells"),
            "توزيع متساوٍ لخلايا الكولاج",
            string.Empty,
            "كولاج",
            () => CanEditCollageStructure,
            _ => { EqualizeCollageCells(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.mirrorHorizontal"),
            "قلب تخطيط الكولاج أفقياً",
            string.Empty,
            "كولاج",
            () => CanEditCollageStructure,
            _ => { MirrorCollageHorizontal(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.mirrorVertical"),
            "قلب تخطيط الكولاج رأسياً",
            string.Empty,
            "كولاج",
            () => CanEditCollageStructure,
            _ => { MirrorCollageVertical(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.compactSlots"),
            "ضغط الفراغات بين صور الكولاج",
            string.Empty,
            "كولاج",
            () => CanCompactCollageSlots,
            _ => { CompactCollageSlots(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("collage.smartFitLayout"),
            "توزيع ذكي للكولاج حسب عدد الصور",
            string.Empty,
            "كولاج",
            () => IsCollageMode,
            _ => { SmartFitCollageLayout(); return Task.CompletedTask; }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("page.swapOrientation"),
            "تبديل اتجاه الورقة (عمودي ↔ أفقي)",
            string.Empty,
            "صفحة",
            () => Math.Abs(PageWidthInputMm - PageHeightInputMm) >= 0.1,
            _ => { SwapPageOrientation(); return Task.CompletedTask; }));

        RegisterCollageProCommands();
        RegisterWorkspaceModeCommands();
    }
}
