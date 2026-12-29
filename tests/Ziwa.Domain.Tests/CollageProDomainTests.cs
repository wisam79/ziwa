using System.Collections.Immutable;
using Xunit;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Domain.Tests;

public sealed class CollageProDomainTests
{
    [Fact]
    public void All30CollagePresets_StayInsideSheetBoundsAndPassValidation()
    {
        Assert.Equal(30, CollagePresets.All.Length);
        (double W, double H)[] papers = [(101.6, 152.4), (148.0, 210.0), (210.0, 297.0), (297.0, 210.0)];

        foreach (CollageGridSpec preset in CollagePresets.All)
        {
            foreach ((double w, double h) in papers)
            {
                CollageLayoutModel layout = PhysicalGridBuilder.BuildOrReflowLayout(w, h, preset);
                Assert.NotEmpty(layout.Slots);
                foreach (CollageSlot slot in layout.Slots)
                {
                    Assert.True(slot.BoundsMm.X >= -1e-4);
                    Assert.True(slot.BoundsMm.Y >= -1e-4);
                    Assert.True(slot.BoundsMm.Right <= w + 1e-4);
                    Assert.True(slot.BoundsMm.Bottom <= h + 1e-4);
                    Assert.True(slot.BoundsMm.Width >= PhysicalGridBuilder.MinCellSizeMm - 1e-6);
                    Assert.True(slot.BoundsMm.Height >= PhysicalGridBuilder.MinCellSizeMm - 1e-6);
                }

                var page = new PageModel(PageId.New(), "اختبار", w, h, 0.0, 3.0, new SolidBackground(ColorRgba.White), [], layout);
                var doc = new ZiwaDocument(DocumentId.New(), 1, "اختبار", EditorWorkflow.Collage, [page], 0, new PrintTicketSpec(300.0), DateTimeOffset.UtcNow);
                Assert.True(SchemaValidator.ValidateDocument(doc).IsValid, $"Preset {preset.PresetId} failed validation on {w}x{h}");
            }
        }
    }

    [Fact]
    public void CollageSlotMath_RotationExpandMatRectAndEffectiveDpi_AreConsistent()
    {
        double zero = CollageSlotMath.ComputeRotationCoverExpand(40.0, 60.0, 0.0);
        double tilted = CollageSlotMath.ComputeRotationCoverExpand(40.0, 60.0, 15.0);
        Assert.Equal(1.0, zero, 4);
        Assert.True(tilted > 1.3);

        var slot = new CollageSlot(
            SlotId.New(),
            0,
            new RectMm(10, 10, 50, 70),
            InnerPaddingMm: 4.0,
            BottomMatExtraMm: 10.0,
            MatColor: ColorRgba.White,
            Caption: "ذكريات بغداد");

        Assert.True(slot.HasMatFrame);
        Assert.True(slot.HasCaption);
        RectMm inner = CollageSlotMath.ComputeInnerContentRectMm(slot);
        Assert.Equal(14.0, inner.X, 2);
        Assert.Equal(14.0, inner.Y, 2);
        Assert.Equal(42.0, inner.Width, 2);
        Assert.Equal(52.0, inner.Height, 2);

        var dims = new AssetPixelDimensions(1000, 1000);
        double dpiCover = CollageSlotMath.ComputeEffectiveDpi(dims, slot with { FitMode = CollageFitMode.Cover });
        double dpiContain = CollageSlotMath.ComputeEffectiveDpi(dims, slot with { FitMode = CollageFitMode.Contain });
        Assert.True(dpiCover > 0);
        Assert.True(dpiContain > dpiCover);
    }

    [Fact]
    public void AsymmetricMargins_AreAppliedAndClampedSafely()
    {
        CollageGridSpec spec = CollagePresets.Custom2x2Fit with
        {
            CustomMargins = new MarginEdgesMm(Top: 15.0, Right: 20.0, Bottom: 5.0, Left: 8.0),
        };
        ImmutableArray<RectMm> rects = PhysicalGridBuilder.BuildSlotRects(100.0, 120.0, spec);
        Assert.Equal(4, rects.Length);
        Assert.Equal(8.0, rects[0].X, 2);
        Assert.Equal(15.0, rects[0].Y, 2);
        Assert.Equal(80.0, rects[1].Right, 2);
        Assert.Equal(115.0, rects[2].Bottom, 2);
    }

    [Fact]
    public void AdvancedCellEngine_SplitInto3_Rotate90_AppendRowCol_AndAdjacentLookup_Work()
    {
        ImmutableArray<NormalizedCellSpec> cells = [new(0.0, 0.0, 1.0, 1.0)];
        Assert.True(CollageCellLayoutEngine.TrySplitCellInto(cells, 0, CollageSplitAxis.Vertical, 3, out var split3, out var inserted));
        Assert.Equal(3, split3.Length);
        Assert.Equal(2, inserted.Length);
        Assert.Equal(1.0 / 3.0, split3[0].Width, 4);

        ImmutableArray<NormalizedCellSpec> rotated = CollageCellLayoutEngine.RotateCells90Cw(split3);
        Assert.Equal(3, rotated.Length);
        Assert.Equal(1.0 / 3.0, rotated[0].Height, 4);

        Assert.True(CollageCellLayoutEngine.TryAppendRow(rotated, 0.25, out var withRow, out int rowIdx));
        Assert.Equal(4, withRow.Length);
        Assert.Equal(3, rowIdx);

        Assert.True(CollageCellLayoutEngine.TryAppendColumn(withRow, 0.25, out var withCol, out int colIdx));
        Assert.Equal(5, withCol.Length);
        Assert.Equal(4, colIdx);

        ImmutableArray<RectMm> rects = [new(0, 0, 50, 50), new(55, 0, 50, 50), new(0, 55, 50, 50), new(55, 55, 50, 50)];
        Assert.Equal(1, CollageCellLayoutEngine.FindAdjacentCellIndex(rects, 0, CollageMergeDirection.Right));
        Assert.Equal(2, CollageCellLayoutEngine.FindAdjacentCellIndex(rects, 0, CollageMergeDirection.Down));
        Assert.Equal(-1, CollageCellLayoutEngine.FindAdjacentCellIndex(rects, 0, CollageMergeDirection.Left));
    }

    [Fact]
    public void BuildOrReflowLayout_AutoRepeatInheritsTransformsAndFilters()
    {
        var asset = new AssetId("repeat-face");
        CollageLayoutModel initial = PhysicalGridBuilder.BuildOrReflowLayout(148, 210, CollagePresets.Custom2x2Fit);
        CollageSlot seed = initial.Slots[0] with
        {
            AssignedAssetId = asset,
            OriginalAssetId = asset,
            Crop = new CropSpec(1.5, 0.1, -0.2),
            QuarterTurns = 1,
            Filters = new ImageFilterSpec(Brightness: 0.2),
            InnerPaddingMm = 2.0,
        };
        initial = initial with { AutoRepeatMode = true, Slots = initial.Slots.SetItem(0, seed) };

        CollageLayoutModel expanded = PhysicalGridBuilder.BuildOrReflowLayout(148, 210, CollagePresets.Custom3x3Fit, initial);
        Assert.Equal(9, expanded.Slots.Length);
        CollageSlot newSlot = expanded.Slots[8];
        Assert.Equal(asset, newSlot.AssignedAssetId);
        Assert.Equal(1.5, newSlot.EffectiveCrop.Zoom, 2);
        Assert.Equal(1, newSlot.QuarterTurns);
        Assert.Equal(0.2, newSlot.EffectiveFilters.Brightness, 2);
        Assert.Equal(2.0, newSlot.InnerPaddingMm, 2);
    }
}
