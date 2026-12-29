using SkiaSharp;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Export;
using Ziwa.Rendering.Geometry;
using Ziwa.Rendering.PrePress;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Tests;

public sealed class CollageShapesAndPositionRenderingTests
{
    [Fact]
    public void All14SlotShapes_BuildNonEmptyPaths_AndRenderWithRotationAndZOrder()
    {
        var rect = SKRect.Create(10f, 10f, 60f, 60f);
        foreach (CollageSlotShapeKind shape in Enum.GetValues<CollageSlotShapeKind>())
        {
            using SKPath path = MaskPathBuilder.BuildShapeKindPath(shape, MaskShapeKind.None, rect);
            Assert.False(path.IsEmpty, $"Shape {shape} returned an empty path.");
        }

        using var store = new AssetStore();
        using var fonts = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fonts);
        using var renderer = new SceneRenderer(store, shaper);
        var exporter = new PngJpegExporter(renderer);

        using var surface = SKSurface.Create(new SKImageInfo(240, 240));
        surface.Canvas.Clear(SKColors.MediumSeaGreen);
        using SKImage snap = surface.Snapshot();
        using SKData png = snap.Encode(SKEncodedImageFormat.Png, 100);
        AssetId asset = store.RegisterAsset(png.ToArray());

        CollageLayoutModel layout = PhysicalGridBuilder.BuildOrReflowLayout(120.0, 120.0, CollagePresets.Custom2x2Fit);
        layout = layout with
        {
            Slots = layout.Slots
                .SetItem(0, layout.Slots[0] with
                {
                    AssignedAssetId = asset,
                    OriginalAssetId = asset,
                    Shape = CollageSlotShapeKind.BlobOrganic,
                    FrameScale = 1.25,
                    FrameRotationDeg = -8.0,
                    OffsetXMm = 6.0,
                    OffsetYMm = 6.0,
                    ZOrder = 5,
                    Border = new StrokeSpec(ColorRgba.Black, 0.5),
                })
                .SetItem(1, layout.Slots[1] with
                {
                    AssignedAssetId = asset,
                    OriginalAssetId = asset,
                    Shape = CollageSlotShapeKind.WaveTopBottom,
                    ZOrder = 1,
                })
                .SetItem(2, layout.Slots[2] with
                {
                    AssignedAssetId = asset,
                    OriginalAssetId = asset,
                    CustomCornerRadii = new CornerRadiiMm(12, 0, 12, 0),
                }),
        };

        var page = new PageModel(PageId.New(), "أشكال", 120.0, 120.0, 0.0, 4.0, new SolidBackground(ColorRgba.White), [], layout);
        byte[] output = exporter.ExportPageToBytes(page, 150.0, RasterExportFormat.Png);
        Assert.NotEmpty(output);

        using SKPath cutContour = PrintMarksAndCutContourRenderer.BuildSheetCutContourPath(page);
        Assert.False(cutContour.IsEmpty);
    }
}
