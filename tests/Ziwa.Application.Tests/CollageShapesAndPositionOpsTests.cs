using Xunit;
using Ziwa.Application.Collage;
using Ziwa.Application.Workspace;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Tests;

public sealed class CollageShapesAndPositionOpsTests
{
    [Fact]
    public void ShapesCornersGeometryZOrderFloatingAndArrangements_WorkAndRespectLocks()
    {
        ZiwaDocument doc = QuickStartAndBrandService.CreateQuickStartDocument(QuickStartPresetKind.CreativeCollageA4);
        doc = CollageOperations.EnableOrUpdateCollageSpec(doc, CollagePresets.Custom2x2Fit);
        SlotId slot0 = doc.ActivePage.CollageLayout!.Slots[0].Id;
        SlotId slot1 = doc.ActivePage.CollageLayout!.Slots[1].Id;

        // Shape and custom corners
        doc = CollageOperations.SetSlotShape(doc, slot0, CollageSlotShapeKind.Teardrop);
        Assert.Equal(CollageSlotShapeKind.Teardrop, doc.ActivePage.CollageLayout!.Slots[0].Shape);

        doc = CollageOperations.SetSlotCustomCornerRadii(doc, slot0, new CornerRadiiMm(14, 0, 14, 0));
        Assert.Equal(CollageSlotShapeKind.InheritMask, doc.ActivePage.CollageLayout!.Slots[0].Shape);
        Assert.Equal(14.0, doc.ActivePage.CollageLayout!.Slots[0].CustomCornerRadii!.Value.TopLeft, 1);

        // Lock protects frame offset/scale/rotation
        doc = CollageOperations.SetSlotLock(doc, slot0, true);
        Assert.Equal(0.0, CollageOperations.NudgeSlotOffset(doc, slot0, 10, 10).ActivePage.CollageLayout!.Slots[0].OffsetXMm, 2);
        doc = CollageOperations.SetSlotLock(doc, slot0, false);

        doc = CollageOperations.NudgeSlotOffset(doc, slot0, 6.0, -3.5);
        Assert.Equal(6.0, doc.ActivePage.CollageLayout!.Slots[0].OffsetXMm, 2);
        Assert.Equal(-3.5, doc.ActivePage.CollageLayout!.Slots[0].OffsetYMm, 2);

        // Z-Order
        doc = CollageOperations.SetSlotZOrder(doc, slot1, toFront: true);
        Assert.True(doc.ActivePage.CollageLayout!.Slots[1].ZOrder > doc.ActivePage.CollageLayout!.Slots[0].ZOrder);

        // Floating add & duplicate
        doc = CollageOperations.AddFloatingSlot(doc, out SlotId? floatingId, CollageSlotShapeKind.BlobOrganic);
        Assert.NotNull(floatingId);
        Assert.Equal(5, doc.ActivePage.CollageLayout!.Slots.Length);

        doc = CollageOperations.DuplicateSlotAsFloating(doc, slot0, out SlotId? dupId);
        Assert.NotNull(dupId);
        Assert.Equal(6, doc.ActivePage.CollageLayout!.Slots.Length);

        // Spatial arrangements + reset
        doc = CollageOperations.ApplySpatialArrangement(doc, CollageSpatialArrangementKind.ScatterPolaroid);
        Assert.Contains(doc.ActivePage.CollageLayout!.Slots, s => Math.Abs(s.FrameRotationDeg) > 0.5);

        doc = CollageOperations.ApplySpatialArrangement(doc, CollageSpatialArrangementKind.SpotlightCenter);
        Assert.Contains(doc.ActivePage.CollageLayout!.Slots, s => s.EffectiveFrameScale > 1.1);

        doc = CollageOperations.ApplyAlternatingShapes(doc);
        Assert.Contains(doc.ActivePage.CollageLayout!.Slots, s => s.Shape != CollageSlotShapeKind.InheritMask);

        doc = CollageOperations.ApplySpatialArrangement(doc, CollageSpatialArrangementKind.GridReset);
        Assert.All(doc.ActivePage.CollageLayout!.Slots, s => Assert.False(s.HasCustomFramePlacement));
    }
}
