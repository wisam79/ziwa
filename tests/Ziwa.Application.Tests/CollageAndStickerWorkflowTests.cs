using System.Collections.Immutable;
using Xunit;
using Ziwa.Application.Collage;
using Ziwa.Application.Pages;
using Ziwa.Application.Persistence;
using Ziwa.Application.Session;
using Ziwa.Application.Stickers;
using Ziwa.Application.Workspace;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;
using Ziwa.Domain.Validation;

namespace Ziwa.Application.Tests;

public sealed class CollageAndStickerWorkflowTests
{
    [Fact]
    public void CollageOperations_AutoRepeatSwapTransformAndBatchFilters_AreSingleUndoSteps()
    {
        ZiwaDocument doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.IdPhotoSheet4x6);
        var session = new DocumentSession(doc);

        var photoA = new AssetId("photo-a");
        var photoB = new AssetId("photo-b");
        CollageLayoutModel initialLayout = session.CommittedDocument.ActivePage.CollageLayout!;
        SlotId slot0 = initialLayout.Slots[0].Id;
        SlotId slot1 = initialLayout.Slots[1].Id;

        Assert.True(session.ApplyCommand("تعيين الخانة 0", d => CollageOperations.AssignAssetToSlot(d, slot0, photoA)));
        Assert.True(session.ApplyCommand("تعيين الخانة 1", d => CollageOperations.AssignAssetToSlot(d, slot1, photoB)));

        Assert.True(session.ApplyCommand("تبديل الخانتين", d => CollageOperations.SwapSlots(d, slot0, slot1)));
        CollageLayoutModel afterSwap = session.CommittedDocument.ActivePage.CollageLayout!;
        Assert.Equal(photoB, afterSwap.Slots[0].AssignedAssetId);
        Assert.Equal(photoA, afterSwap.Slots[1].AssignedAssetId);

        Assert.True(session.Undo());
        Assert.Equal(photoA, session.CommittedDocument.ActivePage.CollageLayout!.Slots[0].AssignedAssetId);

        // AutoRepeat fills all 4 slots
        Assert.True(session.ApplyCommand("تكرار تلقائي", d => CollageOperations.SetAutoRepeatMode(d, true, photoA)));
        Assert.All(session.CommittedDocument.ActivePage.CollageLayout!.Slots, s => Assert.Equal(photoA, s.AssignedAssetId));

        // Transform slot content (rotate 90 + flip + crop)
        Assert.True(session.ApplyCommand("تدوير وقلب", d => CollageOperations.TransformSlotContent(
            d,
            slot0,
            crop: new CropSpec(1.5, 0.2, -0.1),
            quarterTurnDelta: 1,
            toggleFlipH: true)));
        CollageSlot transformed = session.CommittedDocument.ActivePage.CollageLayout!.Slots[0];
        Assert.Equal(1, transformed.QuarterTurns);
        Assert.True(transformed.FlipHorizontal);
        Assert.Equal(1.5, transformed.EffectiveCrop.Zoom);

        // Apply filter to all slots + reset single slot
        var bw = new ImageFilterSpec(Contrast: 0.2, Preset: PhotoFilterPreset.ClassicBw);
        Assert.True(session.ApplyCommand("فلتر للكل", d => CollageOperations.ApplyFiltersToAllSlots(d, bw)));
        Assert.All(session.CommittedDocument.ActivePage.CollageLayout!.Slots, s => Assert.Equal(PhotoFilterPreset.ClassicBw, s.EffectiveFilters.Preset));

        Assert.True(session.ApplyCommand("إعادة تعيين", d => CollageOperations.ResetSlotFilters(d, slot0)));
        Assert.Equal(PhotoFilterPreset.None, session.CommittedDocument.ActivePage.CollageLayout!.Slots[0].EffectiveFilters.Preset);
        Assert.Equal(PhotoFilterPreset.ClassicBw, session.CommittedDocument.ActivePage.CollageLayout!.Slots[1].EffectiveFilters.Preset);
    }

    [Fact]
    public void CollageProWorkflows_SlotCropStyleSyncCopyOverflowPagesAndConvertToFreeform_SupportSingleUndo()
    {
        ZiwaDocument doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.IdPhotoSheet4x6);
        var session = new DocumentSession(doc);

        var photo1 = new AssetId("collage-1");
        var photo2 = new AssetId("collage-2");
        var photo3 = new AssetId("collage-3");
        var photo4 = new AssetId("collage-4");
        var photo5 = new AssetId("collage-5");
        var photo6 = new AssetId("collage-6");

        // Enqueue 6 assets into a 4-slot sheet -> DistributePendingAcrossPages creates 2nd sheet in 1 Undo
        Assert.True(session.ApplyCommand("إدراج دفعة", d => CollageOperations.EnqueuePendingAssets(d, [photo1, photo2, photo3, photo4, photo5, photo6])));
        Assert.True(session.ApplyCommand("توزيع الفائض", CollageOperations.DistributePendingAcrossPages));
        Assert.Equal(2, session.CommittedDocument.Pages.Length);
        Assert.Empty(session.CommittedDocument.Pages[0].CollageLayout!.PendingAssets);
        Assert.Empty(session.CommittedDocument.Pages[1].CollageLayout!.PendingAssets);
        Assert.Equal(photo5, session.CommittedDocument.Pages[1].CollageLayout!.Slots[0].AssignedAssetId);
        Assert.Equal(photo6, session.CommittedDocument.Pages[1].CollageLayout!.Slots[1].AssignedAssetId);

        Assert.True(session.Undo());
        Assert.Single(session.CommittedDocument.Pages);

        // Fill active sheet via pending + distribute
        Assert.True(session.ApplyCommand("ملء الشيت", CollageOperations.AutoDistributePendingToSlots));
        SlotId slot0Id = session.CommittedDocument.ActivePage.CollageLayout!.Slots[0].Id;
        SlotId slot1Id = session.CommittedDocument.ActivePage.CollageLayout!.Slots[1].Id;

        // In-place slot crop mode (preview -> commit / cancel)
        session.EnterSlotCropMode(slot0Id);
        Assert.Equal(slot0Id, session.ActiveCropSlotId);
        session.UpdateTransientPreview(d => CollageOperations.TransformSlotContent(d, slot0Id, crop: new CropSpec(1.8, 0.25, -0.2)));
        Assert.True(session.CommitCropMode());
        Assert.Null(session.ActiveCropSlotId);
        Assert.Equal(1.8, session.CommittedDocument.ActivePage.CollageLayout!.Slots[0].EffectiveCrop.Zoom, precision: 4);

        // Style (Contain, white/blue ID background, shadow, corner radius) + SyncSlotSettingsToAll + CopySlotToSlot
        var idBlue = new ColorRgba(24, 90, 189, 255);
        var slotShadow = new ShadowSpec(new ColorRgba(15, 23, 42, 72), 0.7, 1.3, 2.4);
        Assert.True(session.ApplyCommand("تخصيص الخانة", d => CollageOperations.SetSlotStyle(
            d,
            slot0Id,
            mask: MaskShapeKind.Circle,
            cornerRadiusMm: 2.0,
            backgroundColor: idBlue,
            updateBackground: true,
            shadow: slotShadow,
            updateShadow: true,
            fitMode: CollageFitMode.Contain)));

        Assert.True(session.ApplyCommand("تعميم التعديلات", d => CollageOperations.SyncSlotSettingsToAll(d, slot0Id)));
        Assert.All(session.CommittedDocument.ActivePage.CollageLayout!.Slots, s =>
        {
            Assert.Equal(MaskShapeKind.Circle, s.Mask);
            Assert.Equal(CollageFitMode.Contain, s.FitMode);
            Assert.Equal(idBlue, s.BackgroundColor);
            Assert.NotNull(s.Shadow);
        });

        CollageSlot srcSnap = session.CommittedDocument.ActivePage.CollageLayout!.Slots[0];
        Assert.True(session.ApplyCommand("لصق الخانة", d => CollageOperations.CopySlotToSlot(d, srcSnap, slot1Id)));
        Assert.Equal(photo1, session.CommittedDocument.ActivePage.CollageLayout!.Slots[1].AssignedAssetId);

        // Print cut guides & transpose
        Assert.True(session.ApplyCommand("علامات قص مطبوعة", d => CollageOperations.SetPrintCutGuides(d, true)));
        Assert.True(session.CommittedDocument.ActivePage.CollageLayout!.Spec.ShowPrintCutGuides);

        // Convert collage slots to Freeform nodes in 1 Undo step (background shape + ImageNode per filled slot)
        ImmutableArray<NodeId> created = [];
        Assert.True(session.ApplyCommand("تحويل لحر", d => CollageOperations.ConvertCollageToFreeformNodes(d, out created)));
        Assert.Equal(4, created.Length);
        Assert.Null(session.CommittedDocument.ActivePage.CollageLayout);
        Assert.Equal(EditorWorkflow.Freeform, session.CommittedDocument.Mode);
        Assert.Equal(4, session.CommittedDocument.ActivePage.Nodes.OfType<ImageNode>().Count());
        Assert.Equal(4, session.CommittedDocument.ActivePage.Nodes.OfType<ShapeNode>().Count());

        Assert.True(session.Undo());
        Assert.NotNull(session.CommittedDocument.ActivePage.CollageLayout);
        Assert.Equal(EditorWorkflow.Collage, session.CommittedDocument.Mode);
    }

    [Fact]
    public void CollageSlot_FineRotationOpacitySyncCopySwapConvertAndBatchReset_WorkWithSingleUndo()
    {
        ZiwaDocument doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.IdPhotoSheet4x6);
        var session = new DocumentSession(doc);
        var photoA = new AssetId("fine-a");
        var photoB = new AssetId("fine-b");
        CollageLayoutModel initial = session.CommittedDocument.ActivePage.CollageLayout!;
        SlotId slot0 = initial.Slots[0].Id;
        SlotId slot1 = initial.Slots[1].Id;

        Assert.True(session.ApplyCommand("تعيين أ", d => CollageOperations.AssignAssetToSlot(d, slot0, photoA)));
        Assert.True(session.ApplyCommand("تعيين ب", d => CollageOperations.AssignAssetToSlot(d, slot1, photoB)));

        Assert.True(session.ApplyCommand("تدوير دقيق وشفافية", d => CollageOperations.TransformSlotContent(d, slot0, rotationDeg: 370.0, opacity: 0.55)));
        CollageSlot fine = session.CommittedDocument.ActivePage.CollageLayout!.Slots[0];
        Assert.Equal(10.0, fine.RotationDeg, precision: 6);
        Assert.Equal(0.55, fine.EffectiveOpacity, precision: 6);

        // Swap carries fine rotation + opacity with the photo content
        Assert.True(session.ApplyCommand("تبديل", d => CollageOperations.SwapSlots(d, slot0, slot1)));
        CollageLayoutModel afterSwap = session.CommittedDocument.ActivePage.CollageLayout!;
        Assert.Equal(photoA, afterSwap.Slots[1].AssignedAssetId);
        Assert.Equal(10.0, afterSwap.Slots[1].RotationDeg, precision: 6);
        Assert.Equal(0.55, afterSwap.Slots[1].EffectiveOpacity, precision: 6);

        // Copy slot1 -> slot0 carries content adjustments too
        CollageSlot snapshot = afterSwap.Slots[1];
        Assert.True(session.ApplyCommand("نسخ المحتوى", d => CollageOperations.CopySlotToSlot(d, snapshot, slot0)));
        Assert.Equal(10.0, session.CommittedDocument.ActivePage.CollageLayout!.Slots[0].RotationDeg, precision: 6);

        // Sync to all + batch reset
        Assert.True(session.ApplyCommand("تعميم", d => CollageOperations.SyncSlotSettingsToAll(d, slot0)));
        Assert.All(session.CommittedDocument.ActivePage.CollageLayout!.Slots, s => Assert.Equal(10.0, s.RotationDeg, precision: 6));

        Assert.True(session.ApplyCommand("ضبط الكل", CollageOperations.ResetAllSlotsTransformAndCrop));
        Assert.All(session.CommittedDocument.ActivePage.CollageLayout!.Slots, s =>
        {
            Assert.Equal(0.0, s.RotationDeg);
            Assert.Equal(1.0, s.EffectiveOpacity);
        });

        // Convert carries total rotation (quarter turns + fine) and opacity into freeform nodes
        Assert.True(session.ApplyCommand("تدوير مركب", d => CollageOperations.TransformSlotContent(d, slot0, quarterTurnDelta: 1, rotationDeg: 5.0, opacity: 0.4)));
        ImmutableArray<NodeId> created = [];
        Assert.True(session.ApplyCommand("تحويل لحر", d => CollageOperations.ConvertCollageToFreeformNodes(d, out created)));
        ImageNode converted = session.CommittedDocument.ActivePage.Nodes.OfType<ImageNode>().First(n => n.CurrentAssetId == photoA);
        Assert.Equal(95.0, converted.RotationDeg, precision: 6);
        Assert.Equal(0.4, converted.Opacity, precision: 6);
    }

    [Fact]
    public void CollageSpecToAllPagesAndPendingAcrossExistingPages_WorkWithSingleUndo()
    {
        ZiwaDocument doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.IdPhotoSheet4x6);
        var session = new DocumentSession(doc);
        var photo1 = new AssetId("pages-1");
        var photo2 = new AssetId("pages-2");
        var photo3 = new AssetId("pages-3");
        var photo4 = new AssetId("pages-4");
        var photo5 = new AssetId("pages-5");

        // Add a second (freeform) page, then apply one grid spec to every page in a single Undo step
        Assert.True(session.ApplyCommand("صفحة ثانية", d => MultiPageOperations.AddBlankPage(d, "صفحة ثانية")));
        Assert.Equal(2, session.CommittedDocument.Pages.Length);
        Assert.True(session.ApplyCommand("شبكة للكل", d => CollageOperations.ApplyCollageSpecToAllPages(d, CollagePresets.Custom2x2Fit)));
        Assert.All(session.CommittedDocument.Pages, p => Assert.NotNull(p.CollageLayout));
        Assert.All(session.CommittedDocument.Pages[0].CollageLayout!.Slots, s => Assert.Null(s.AssignedAssetId));

        // Fill page 2 slot 0 so distribution must skip it; enqueue 5 photos on the active (first) sheet
        SlotId page2Slot0 = session.CommittedDocument.Pages[1].CollageLayout!.Slots[0].Id;
        ZiwaDocument page2Selected = MultiPageOperations.SelectPage(session.CommittedDocument, 1);
        ZiwaDocument page2Filled = CollageOperations.AssignAssetToSlot(page2Selected, page2Slot0, photo1);
        ZiwaDocument activeAgain = MultiPageOperations.SelectPage(page2Filled, 0);
        var session2 = new DocumentSession(activeAgain);
        Assert.True(session2.ApplyCommand("دفعة", d => CollageOperations.EnqueuePendingAssets(d, [photo2, photo3, photo4, photo5])));

        // 4 photos fill the 4 empty slots of page 1; page 2 keeps its single photo and no new page is created
        Assert.True(session2.ApplyCommand("توزيع", CollageOperations.DistributePendingAcrossPages));
        Assert.Equal(2, session2.CommittedDocument.Pages.Length);
        Assert.All(session2.CommittedDocument.Pages[0].CollageLayout!.Slots, s => Assert.NotNull(s.AssignedAssetId));
        Assert.Equal(photo1, session2.CommittedDocument.Pages[1].CollageLayout!.Slots[0].AssignedAssetId);
        Assert.Empty(session2.CommittedDocument.Pages[0].CollageLayout!.PendingAssets);

        Assert.True(session2.Undo());
        Assert.Equal(4, session2.CommittedDocument.ActivePage.CollageLayout!.PendingAssets.Length);
    }

    [Fact]
    public void CollageTranspose_PreservesMixedBandsAsVerticalColumns()
    {
        ZiwaDocument doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.IdPhotoSheet4x6);
        var session = new DocumentSession(doc);

        Assert.True(session.ApplyCommand("قالب مختلط", d => CollageOperations.EnableOrUpdateCollageSpec(d, CollagePresets.MixedIdentitySheet)));
        Assert.Equal(11, session.CommittedDocument.ActivePage.CollageLayout!.Slots.Length);

        Assert.True(session.ApplyCommand("عكس الشبكة", CollageOperations.TransposeGrid));
        CollageGridSpec spec = session.CommittedDocument.ActivePage.CollageLayout!.Spec;
        Assert.Equal(MixedBandsOrientation.VerticalColumns, spec.MixedOrientation);
        Assert.Equal(2, spec.MixedBands.Length);
        Assert.Equal(11, session.CommittedDocument.ActivePage.CollageLayout!.Slots.Length);
        Assert.All(session.CommittedDocument.ActivePage.CollageLayout!.Slots, s =>
        {
            Assert.True(s.BoundsMm.Right <= session.CommittedDocument.ActivePage.WidthMm + 1e-6);
            Assert.True(s.BoundsMm.Bottom <= session.CommittedDocument.ActivePage.HeightMm + 1e-6);
        });
    }

    [Fact]
    public void CollageCellStructureOperations_SplitMergeDeleteDividerResizeEqualizeMirrorCompactSmartFitAndSerialize_WorkWithSingleUndo()
    {
        ZiwaDocument doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.IdPhotoSheet4x6);
        var session = new DocumentSession(doc);
        Assert.True(session.ApplyCommand("شبكة 2x2", d => CollageOperations.EnableOrUpdateCollageSpec(d, CollagePresets.Custom2x2Fit)));

        var p1 = new AssetId("cell-p1");
        var p2 = new AssetId("cell-p2");
        var p3 = new AssetId("cell-p3");
        var p4 = new AssetId("cell-p4");
        var p5 = new AssetId("cell-p5");
        Assert.True(session.ApplyCommand("إدراج 5 صور", d =>
        {
            ZiwaDocument q = CollageOperations.EnqueuePendingAssets(d, [p1, p2, p3, p4, p5]);
            return CollageOperations.AutoDistributePendingToSlots(q);
        }));
        Assert.Single(session.CommittedDocument.ActivePage.CollageLayout!.PendingAssets);

        // Split slot 0 vertically: pulls p5 from PendingAssets into new slot in 1 Undo
        SlotId slot0 = session.CommittedDocument.ActivePage.CollageLayout!.Slots[0].Id;
        SlotId? createdSlot = null;
        Assert.True(session.ApplyCommand("تقسيم عمودي", d => CollageOperations.SplitSlot(d, slot0, CollageSplitAxis.Vertical, out createdSlot)));
        Assert.NotNull(createdSlot);
        Assert.Equal(5, session.CommittedDocument.ActivePage.CollageLayout!.Slots.Length);
        Assert.Empty(session.CommittedDocument.ActivePage.CollageLayout!.PendingAssets);
        Assert.Equal(p5, session.CommittedDocument.ActivePage.CollageLayout!.Slots[1].AssignedAssetId);

        // Update gap/margin live preserves CustomCells
        Assert.True(session.ApplyCommand("فجوة", d => CollageOperations.UpdateCollageLayoutStyle(d, gapXMm: 2.0, gapYMm: 2.0, marginMm: 4.0)));
        Assert.Equal(5, session.CommittedDocument.ActivePage.CollageLayout!.Spec.CustomCells.Length);

        // Resize slot 0 width ratio -> updates CustomCells and BoundsMm
        double beforeW = session.CommittedDocument.ActivePage.CollageLayout!.Slots[0].BoundsMm.Width;
        Assert.True(session.ApplyCommand("نسبة عرض", d => CollageOperations.ResizeSlotProportion(d, slot0, CollageSplitAxis.Vertical, 35.0)));
        double afterW = session.CommittedDocument.ActivePage.CollageLayout!.Slots[0].BoundsMm.Width;
        Assert.True(afterW > beforeW);

        // Merge slot 0 with right neighbor (slot 1): displaced p5 returns safely to PendingAssets
        Assert.True(session.ApplyCommand("دمج يمين", d => CollageOperations.MergeSlotWithNeighbor(d, slot0, CollageMergeDirection.Right)));
        Assert.Equal(4, session.CommittedDocument.ActivePage.CollageLayout!.Slots.Length);
        Assert.Contains(p5, session.CommittedDocument.ActivePage.CollageLayout!.PendingAssets);

        // Delete slot 1: its photo moves safely to PendingAssets, 3 slots remain
        SlotId slot1 = session.CommittedDocument.ActivePage.CollageLayout!.Slots[1].Id;
        AssetId? slot1Photo = session.CommittedDocument.ActivePage.CollageLayout!.Slots[1].AssignedAssetId;
        Assert.True(session.ApplyCommand("حذف خلية", d => CollageOperations.DeleteSlot(d, slot1)));
        Assert.Equal(3, session.CommittedDocument.ActivePage.CollageLayout!.Slots.Length);
        Assert.Contains(slot1Photo!.Value, session.CommittedDocument.ActivePage.CollageLayout!.PendingAssets);

        // Mirror & Equalize & Shift & Compact
        Assert.True(session.ApplyCommand("قلب أفقي", d => CollageOperations.MirrorCollageLayout(d, horizontal: true)));
        Assert.True(session.ApplyCommand("توزيع متساوٍ", CollageOperations.EqualizeCollageCells));

        // Round-trip serialization preserves CustomCells cleanly
        byte[] json = ProjectDocumentSerializer.Serialize(session.CommittedDocument);
        ZiwaDocument restored = ProjectDocumentSerializer.Deserialize(json);
        Assert.Equal(
            session.CommittedDocument.ActivePage.CollageLayout!.Spec.CustomCells.AsEnumerable(),
            restored.ActivePage.CollageLayout!.Spec.CustomCells.AsEnumerable());

        // Clear middle slot, then Compact moves filled photos forward without gaps
        SlotId midSlot = session.CommittedDocument.ActivePage.CollageLayout!.Slots[1].Id;
        Assert.True(session.ApplyCommand("تفريغ وسط", d => CollageOperations.ClearSlot(d, midSlot)));
        Assert.True(session.ApplyCommand("ضغط الفراغات", CollageOperations.CompactFilledSlots));
        Assert.NotNull(session.CommittedDocument.ActivePage.CollageLayout!.Slots[0].AssignedAssetId);
        Assert.NotNull(session.CommittedDocument.ActivePage.CollageLayout!.Slots[1].AssignedAssetId);
        Assert.Null(session.CommittedDocument.ActivePage.CollageLayout!.Slots[2].AssignedAssetId);

        // Shift moves filled photos forward cyclically
        AssetId firstBeforeShift = session.CommittedDocument.ActivePage.CollageLayout!.Slots[0].AssignedAssetId!.Value;
        Assert.True(session.ApplyCommand("إزاحة", d => CollageOperations.ShiftFilledSlots(d, 1)));
        Assert.Equal(firstBeforeShift, session.CommittedDocument.ActivePage.CollageLayout!.Slots[1].AssignedAssetId);

        // SmartFit picks balanced layout for total photos (filled + pending)
        Assert.True(session.ApplyCommand("توزيع ذكي", CollageOperations.SmartFitLayoutForPhotoCount));
        Assert.True(SchemaValidator.ValidateDocument(session.CommittedDocument).IsValid);

        // Undo reverts SmartFit in 1 step
        Assert.True(session.Undo());
        Assert.Equal(3, session.CommittedDocument.ActivePage.CollageLayout!.Slots.Length);
    }

    [Fact]
    public void StickerOperations_DoubleClickNonDestructiveReEdit_PreservesGeometryWithSingleUndo()
    {
        ZiwaDocument doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.StickerSheetA5);
        var session = new DocumentSession(doc);

        StickerNode original = Assert.IsType<StickerNode>(session.CommittedDocument.ActivePage.Nodes[0]);
        RectMm originalBounds = original.BoundsMm;

        ImmutableDictionary<string, string> editedFields = original.Fields.SetItem("company", "مختبر التصوير الحديث");
        StickerPalette nextPalette = OklchPaletteGenerator.GenerateSmartRandomPalette(99);

        Assert.True(session.ApplyCommand("تعديل الملصق", d =>
            StickerOperations.UpdateStickerInPlace(d, original.Id, original.TemplateId, editedFields, nextPalette)));

        StickerNode updated = Assert.IsType<StickerNode>(session.CommittedDocument.ActivePage.Nodes[0]);
        Assert.Equal(originalBounds, updated.BoundsMm);
        Assert.Equal("مختبر التصوير الحديث", updated.Fields["company"]);
        Assert.Equal(nextPalette, updated.Palette);

        Assert.True(session.Undo());
        StickerNode reverted = Assert.IsType<StickerNode>(session.CommittedDocument.ActivePage.Nodes[0]);
        Assert.Equal(original.Fields["company"], reverted.Fields["company"]);
    }

    [Fact]
    public void QuickStartAndBrandService_AllPresetsAndBrandActionsPassSchemaValidation()
    {
        StudioBrandKit kit = QuickStartAndBrandService.CreateDefaultBrandKit(new AssetId("svg-brand-logo"));

        foreach (QuickStartPresetKind kind in Enum.GetValues<QuickStartPresetKind>())
        {
            ZiwaDocument doc = QuickStartAndBrandService.CreateQuickStartDocument(kind, new AssetId("sample-img"));
            Assert.True(SchemaValidator.ValidateDocument(doc).IsValid);

            ZiwaDocument withLogo = QuickStartAndBrandService.InsertBrandLogo(doc, kit);
            ZiwaDocument withPhrase = QuickStartAndBrandService.InsertBrandPhrase(withLogo, kit, 1);
            Assert.True(SchemaValidator.ValidateDocument(withPhrase).IsValid);
        }
    }

    [Fact]
    public void StickerOperations_SheetFillBrandKitFontAndResize_SupportSingleUndoAndJsonRoundTrip()
    {
        ZiwaDocument doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.BlankFreeformA4);
        var session = new DocumentSession(doc);

        StickerNode seal = StickerOperations.CreateStickerFromTemplate("scalloped-notary-seal", 60.0, 60.0, fontFamily: "Tajawal");
        Assert.Equal("Tajawal", seal.FontFamily);

        Assert.True(session.ApplyCommand("إدراج ختم", d =>
            Ziwa.Application.Interaction.FreeformSceneOperations.AddNode(d, seal)));

        // Resize + switch font in place
        Assert.True(session.ApplyCommand("تحديث المقاس والخط", d =>
            StickerOperations.UpdateStickerInPlace(
                d,
                seal.Id,
                seal.TemplateId,
                seal.Fields,
                seal.Palette,
                fontFamily: "IBM Plex Sans Arabic",
                targetWidthMm: 70.0,
                targetHeightMm: 70.0)));

        StickerNode resized = Assert.IsType<StickerNode>(session.CommittedDocument.ActivePage.Nodes[0]);
        Assert.Equal("IBM Plex Sans Arabic", resized.FontFamily);
        Assert.Equal(70.0, resized.BoundsMm.Width, precision: 4);
        Assert.Equal(60.0, resized.BoundsMm.CenterX, precision: 4);
        Assert.Equal(60.0, resized.BoundsMm.CenterY, precision: 4);

        // Apply Brand Kit
        StudioBrandKit kit = QuickStartAndBrandService.CreateDefaultBrandKit(new AssetId("brand-logo"));
        (ImmutableDictionary<string, string> brandFields, StickerPalette brandPalette) =
            StickerOperations.ApplyBrandKit(ParametricStickerCatalog.ScallopedNotarySeal, resized.Fields, kit, StickerHarmonyMode.Analogous);
        Assert.Equal(kit.StudioNameAr, brandFields["company"]);
        Assert.Equal(kit.PrimaryColor, brandPalette.Primary);

        // Fill A4 page with centered grid in 1 Undo step
        int expectedTiles = StickerOperations.ComputeSheetTileCount(session.CommittedDocument.ActivePage, resized.BoundsMm.Width, resized.BoundsMm.Height);
        Assert.True(expectedTiles >= 6);

        ImmutableArray<NodeId> createdIds = [];
        Assert.True(session.ApplyCommand("تعبئة الورقة", d =>
            StickerOperations.FillPageWithStickerSheet(d, resized, out createdIds)));
        Assert.Equal(expectedTiles, createdIds.Length);
        Assert.Equal(1 + expectedTiles, session.CommittedDocument.ActivePage.Nodes.Length);
        Assert.True(SchemaValidator.ValidateDocument(session.CommittedDocument).IsValid);

        // Serialization preserves FontFamily
        byte[] jsonBytes = ProjectDocumentSerializer.Serialize(session.CommittedDocument);
        ZiwaDocument roundTripped = ProjectDocumentSerializer.Deserialize(jsonBytes);
        StickerNode deserialized = Assert.IsType<StickerNode>(roundTripped.ActivePage.Nodes[0]);
        Assert.Equal("IBM Plex Sans Arabic", deserialized.FontFamily);

        Assert.True(session.Undo());
        Assert.Single(session.CommittedDocument.ActivePage.Nodes);
    }

    [Fact]
    public void SerialNumbering_IncrementsEan13WithValidCheckDigitAndAlphanumericCodes()
    {
        const string validEan13 = "6281000123454";
        Assert.True(StickerCodeMath.IsValidEan13(validEan13));
        string nextEan13 = StickerOperations.IncrementSerialValue(validEan13, 1);
        Assert.True(StickerCodeMath.IsValidEan13(nextEan13));
        Assert.StartsWith("628100012346", nextEan13, StringComparison.Ordinal);

        Assert.Equal("628100012347", StickerOperations.IncrementSerialValue("٦٢٨١٠٠٠١٢٣٤٥", 2));
        Assert.Equal("ORD-2026-0010", StickerOperations.IncrementSerialValue("ORD-2026-0009", 1));
        Assert.Equal("ZIWA-02", StickerOperations.IncrementSerialValue("ZIWA", 1));

        ZiwaDocument doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.BlankFreeformA4);
        StickerNode tag = StickerOperations.CreateStickerFromTemplate("barcode-price-tag", 50.0, 50.0);
        ImmutableArray<NodeId> createdIds = [];
        ZiwaDocument filled = StickerOperations.FillPageWithStickerSheet(doc, tag, out createdIds, autoIncrementSerial: true);
        Assert.True(createdIds.Length >= 4);

        List<string> skus = filled.ActivePage.Nodes.OfType<StickerNode>().Select(n => n.Fields["sku"]).ToList();
        Assert.Equal(createdIds.Length, skus.Distinct(StringComparer.Ordinal).Count());
        Assert.All(skus, s => Assert.True(StickerCodeMath.IsValidEan13(s), $"Invalid EAN-13: {s}"));
    }
}
