using System.Collections.Immutable;
using Xunit;
using Ziwa.Application.Collage;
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
}
