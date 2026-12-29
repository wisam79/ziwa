using Xunit;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Domain.Tests;

public sealed class CollageShapesAndPositionDomainTests
{
    [Fact]
    public void EffectiveBoundsAndInnerContent_ApplyScaleAndOffset()
    {
        var slot = new CollageSlot(
            SlotId.New(),
            0,
            new RectMm(20.0, 30.0, 40.0, 60.0),
            InnerPaddingMm: 2.0,
            FrameScale: 1.5,
            OffsetXMm: 5.0,
            OffsetYMm: -4.0,
            FrameRotationDeg: 12.0,
            ZOrder: 3);

        Assert.True(slot.HasCustomFramePlacement);
        RectMm eff = CollageSlotMath.ComputeEffectiveBoundsMm(slot);
        Assert.Equal(60.0, eff.Width, 2);
        Assert.Equal(90.0, eff.Height, 2);
        Assert.Equal(45.0, eff.CenterX, 2);
        Assert.Equal(56.0, eff.CenterY, 2);

        RectMm inner = CollageSlotMath.ComputeInnerContentRectMm(slot);
        Assert.Equal(56.0, inner.Width, 2);
        Assert.Equal(86.0, inner.Height, 2);
    }

    [Fact]
    public void SchemaValidator_AcceptsValidShapesAndRejectsInvalidScaleOrRotation()
    {
        CollageLayoutModel layout = PhysicalGridBuilder.BuildOrReflowLayout(148.0, 210.0, CollagePresets.Custom2x2Fit);
        CollageSlot validSlot = layout.Slots[0] with
        {
            Shape = CollageSlotShapeKind.WaveTopBottom,
            CustomCornerRadii = new CornerRadiiMm(8, 0, 8, 0),
            FrameScale = 1.2,
            FrameRotationDeg = -10.0,
            OffsetXMm = 3.5,
            OffsetYMm = -2.0,
            ZOrder = 4,
        };
        var page = new PageModel(PageId.New(), "أشكال", 148.0, 210.0, 0.0, 3.0, new SolidBackground(ColorRgba.White), [], layout with { Slots = layout.Slots.SetItem(0, validSlot) });
        var doc = new ZiwaDocument(DocumentId.New(), 1, "اختبار", EditorWorkflow.Collage, [page], 0, new PrintTicketSpec(300.0), DateTimeOffset.UtcNow);
        Assert.True(SchemaValidator.ValidateDocument(doc).IsValid);

        CollageSlot badScale = validSlot with { FrameScale = 5.0 };
        var badDoc = doc with { Pages = [page with { CollageLayout = layout with { Slots = layout.Slots.SetItem(0, badScale) } }] };
        Assert.False(SchemaValidator.ValidateDocument(badDoc).IsValid);
    }
}
