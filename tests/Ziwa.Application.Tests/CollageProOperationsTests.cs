using Xunit;
using Ziwa.Application.Collage;
using Ziwa.Application.Interaction;
using Ziwa.Application.Pages;
using Ziwa.Application.PrePress;
using Ziwa.Application.Workspace;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Tests;

public sealed class CollageProOperationsTests
{
    private static ZiwaDocument CreateFilled2x2Doc()
    {
        ZiwaDocument doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.CreativeCollageA4);
        doc = CollageOperations.EnableOrUpdateCollageSpec(doc, CollagePresets.Custom2x2Fit);
        CollageLayoutModel layout = doc.ActivePage.CollageLayout!;
        doc = CollageOperations.AssignAssetToSlot(doc, layout.Slots[0].Id, new AssetId("img-1"));
        doc = CollageOperations.AssignAssetToSlot(doc, layout.Slots[1].Id, new AssetId("img-2"));
        doc = CollageOperations.AssignAssetToSlot(doc, layout.Slots[2].Id, new AssetId("img-3"));
        doc = CollageOperations.AssignAssetToSlot(doc, layout.Slots[3].Id, new AssetId("img-4"));
        return doc;
    }

    [Fact]
    public void LockedSlot_ResistsClearSwapReverseShuffleDeleteAndRepeat()
    {
        ZiwaDocument doc = CreateFilled2x2Doc();
        SlotId slot0 = doc.ActivePage.CollageLayout!.Slots[0].Id;
        SlotId slot1 = doc.ActivePage.CollageLayout!.Slots[1].Id;

        doc = CollageOperations.SetSlotLock(doc, slot0, true);
        Assert.True(doc.ActivePage.CollageLayout!.Slots[0].IsLocked);

        Assert.Equal(new AssetId("img-1"), CollageOperations.ClearSlot(doc, slot0).ActivePage.CollageLayout!.Slots[0].AssignedAssetId);
        Assert.Equal(new AssetId("img-1"), CollageOperations.ClearAllSlots(doc).ActivePage.CollageLayout!.Slots[0].AssignedAssetId);
        Assert.Equal(new AssetId("img-1"), CollageOperations.SwapSlots(doc, slot0, slot1).ActivePage.CollageLayout!.Slots[0].AssignedAssetId);
        Assert.Equal(new AssetId("img-1"), CollageOperations.ReverseFilledSlots(doc).ActivePage.CollageLayout!.Slots[0].AssignedAssetId);
        Assert.Equal(new AssetId("img-1"), CollageOperations.ShuffleFilledSlots(doc, 7).ActivePage.CollageLayout!.Slots[0].AssignedAssetId);
        Assert.Equal(4, CollageOperations.DeleteSlot(doc, slot0).ActivePage.CollageLayout!.Slots.Length);
        Assert.Equal(new AssetId("img-1"), CollageOperations.SetAutoRepeatMode(doc, true, new AssetId("other")).ActivePage.CollageLayout!.Slots[0].AssignedAssetId);
    }

    [Fact]
    public void StylePreset_PasteStyle_MatAndCaption_AndExtractToFreeform_Work()
    {
        ZiwaDocument doc = CreateFilled2x2Doc();
        doc = CollageOperations.ApplyStylePreset(doc, CollageStylePresetKind.Polaroid);
        Assert.All(doc.ActivePage.CollageLayout!.Slots, s =>
        {
            Assert.True(s.HasMatFrame);
            Assert.Equal(10.5, s.BottomMatExtraMm, 1);
            Assert.NotNull(s.Shadow);
        });

        SlotId slot0 = doc.ActivePage.CollageLayout!.Slots[0].Id;
        SlotId slot1 = doc.ActivePage.CollageLayout!.Slots[1].Id;
        doc = CollageOperations.SetSlotMatAndCaption(doc, slot0, caption: "بغداد 2026", updateCaption: true);
        Assert.Equal("بغداد 2026", doc.ActivePage.CollageLayout!.Slots[0].Caption);

        doc = CollageOperations.SetSlotStyle(doc, slot0, mask: MaskShapeKind.Arch, cornerRadiusMm: 4.0);
        doc = CollageOperations.PasteSlotStyle(doc, doc.ActivePage.CollageLayout!.Slots[0], slot1);
        Assert.Equal(MaskShapeKind.Arch, doc.ActivePage.CollageLayout!.Slots[1].Mask);

        doc = CollageOperations.ExtractSlotToFreeform(doc, slot0, out NodeId? extracted);
        Assert.NotNull(extracted);
        Assert.Single(doc.ActivePage.Nodes, n => n.Id == extracted);
        Assert.Null(doc.ActivePage.CollageLayout!.Slots[0].AssignedAssetId);
    }

    [Fact]
    public void SmartCycle_OptimizeByAspect_AutoOrient_AndPendingOps_Work()
    {
        ZiwaDocument doc = CreateFilled2x2Doc();
        string initialPreset = doc.ActivePage.CollageLayout!.Spec.PresetId;
        doc = CollageOperations.SmartCycleLayoutForPhotoCount(doc);
        Assert.NotEqual(initialPreset, doc.ActivePage.CollageLayout!.Spec.PresetId);

        // Aspect optimizer assigns wide image to widest slot
        ZiwaDocument asym = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.CreativeCollageA4);
        asym = CollageOperations.EnableOrUpdateCollageSpec(asym, CollagePresets.CreativeHeroTop1x2);
        var wideId = new AssetId("wide");
        var tallId = new AssetId("tall");
        var sqId = new AssetId("sq");
        asym = CollageOperations.AssignAssetToSlot(asym, asym.ActivePage.CollageLayout!.Slots[0].Id, tallId);
        asym = CollageOperations.AssignAssetToSlot(asym, asym.ActivePage.CollageLayout!.Slots[1].Id, wideId);
        asym = CollageOperations.AssignAssetToSlot(asym, asym.ActivePage.CollageLayout!.Slots[2].Id, sqId);
        AssetPixelDimensions? Resolve(AssetId id) => id == wideId
            ? new(1600, 900)
            : id == tallId ? new(900, 1600) : new(1000, 1000);

        asym = CollageOperations.OptimizeSlotPlacementByAspect(asym, Resolve);
        Assert.Equal(wideId, asym.ActivePage.CollageLayout!.Slots[0].AssignedAssetId);

        // Auto-orient turns landscape photo inside tall slot
        ZiwaDocument orientDoc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.CreativeCollageA4);
        orientDoc = CollageOperations.EnableOrUpdateCollageSpec(orientDoc, CollagePresets.CreativeTriptych3x1);
        orientDoc = CollageOperations.AssignAssetToSlot(orientDoc, orientDoc.ActivePage.CollageLayout!.Slots[0].Id, wideId);
        orientDoc = CollageOperations.AutoOrientAllSlots(orientDoc, Resolve);
        Assert.Equal(1, orientDoc.ActivePage.CollageLayout!.Slots[0].QuarterTurns);

        // Pending queue management
        var p1 = new AssetId("p1");
        var p2 = new AssetId("p2");
        orientDoc = CollageOperations.EnqueuePendingAssets(orientDoc, [p1, p2]);
        orientDoc = CollageOperations.PromotePendingAssetToFront(orientDoc, 1);
        Assert.Equal(p2, orientDoc.ActivePage.CollageLayout!.PendingAssets[0]);
        orientDoc = CollageOperations.RemovePendingAssetAt(orientDoc, 1);
        Assert.Single(orientDoc.ActivePage.CollageLayout!.PendingAssets);
    }

    [Fact]
    public void ReflowAllPages_SnapEngineCollageTargets_AndPreflightMatDpi_Work()
    {
        ZiwaDocument doc = CreateFilled2x2Doc();
        doc = MultiPageOperations.DuplicatePage(doc, 0);
        doc = MultiPageOperations.SyncPaperAndBleedAcrossAllPages(doc, 100.0, 150.0, 0.0, 3.0);
        doc = CollageOperations.ReflowAllPagesCollageAfterPaperChange(doc);

        foreach (PageModel page in doc.Pages)
        {
            Assert.All(page.CollageLayout!.Slots, s => Assert.True(s.BoundsMm.Right <= 100.001 && s.BoundsMm.Bottom <= 150.001));
        }

        RectMm slot0 = doc.ActivePage.CollageLayout!.Slots[0].BoundsMm;
        var candidate = new RectMm(slot0.Right + 0.8, 20.0, 20.0, 20.0);
        SnapResult snap = SnapEngine.ComputeMoveSnap(candidate, doc.ActivePage, new HashSet<NodeId>(), toleranceMm: 2.0);
        Assert.Equal(slot0.Right, snap.SnappedBoundsMm.X, 2);

        // Small image inside mat frame triggers Preflight LowEffectiveImageDpi
        SlotId s0Id = doc.ActivePage.CollageLayout!.Slots[0].Id;
        doc = CollageOperations.SetSlotMatAndCaption(doc, s0Id, innerPaddingMm: 4.0);
        var issues = PreflightChecker.CheckPage(doc.ActivePage, 0, 300.0, _ => new AssetPixelDimensions(100, 100));
        Assert.Contains(issues, i => i.Kind == PreflightIssueKind.LowEffectiveImageDpi && i.SlotId == s0Id);
    }
}
