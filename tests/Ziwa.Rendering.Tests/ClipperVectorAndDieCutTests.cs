using SkiaSharp;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Geometry;
using Ziwa.Rendering.PrePress;

namespace Ziwa.Rendering.Tests;

public sealed class ClipperVectorAndDieCutTests
{
    [Theory]
    [InlineData(VectorBooleanOpKind.Union)]
    [InlineData(VectorBooleanOpKind.Difference)]
    [InlineData(VectorBooleanOpKind.Intersection)]
    [InlineData(VectorBooleanOpKind.Xor)]
    public void BooleanOperations_ComputeValidNormalizedCustomPath_AndRenderCrisply(VectorBooleanOpKind op)
    {
        using var store = new AssetStore();
        var engine = new ClipperVectorPathEngine(store);

        var rectA = new ShapeNode(
            NodeId.New(),
            "A",
            new RectMm(10, 10, 40, 40),
            ShapeKind.Rectangle,
            new SolidShapeFill(new ColorRgba(20, 90, 200, 255)));

        var rectB = new ShapeNode(
            NodeId.New(),
            "B",
            new RectMm(30, 10, 40, 40),
            ShapeKind.Rectangle,
            new SolidShapeFill(new ColorRgba(200, 50, 50, 255)));

        var result = engine.ComputeBooleanOperation([rectA, rectB], op);
        Assert.NotNull(result);
        Assert.StartsWith("M", result!.Value.NormalizedSvgPathData, StringComparison.Ordinal);

        double expectedWidth = op switch
        {
            VectorBooleanOpKind.Union => 60.0,
            VectorBooleanOpKind.Difference => 20.0,
            VectorBooleanOpKind.Intersection => 20.0,
            VectorBooleanOpKind.Xor => 60.0,
            _ => 0.0,
        };
        Assert.InRange(result.Value.BoundsMm.Width, expectedWidth - 0.5, expectedWidth + 0.5);
        Assert.InRange(result.Value.BoundsMm.Height, 39.5, 40.5);

        var combined = new ShapeNode(
            NodeId.New(),
            "Result",
            result.Value.BoundsMm,
            ShapeKind.CustomPath,
            new SolidShapeFill(ColorRgba.Black),
            CustomPathData: result.Value.NormalizedSvgPathData);

        using SKPath path = MaskPathBuilder.BuildShapePath(combined);
        Assert.False(path.IsEmpty);
        Assert.True(path.GetTightBounds(out SKRect tight));
        Assert.InRange(tight.Width, expectedWidth - 0.6, expectedWidth + 0.6);
    }

    [Fact]
    public void DieCutContour_TracesTransparentPngAlpha_AndInflatesOutwardByOffsetMm()
    {
        using var store = new AssetStore();
        byte[] cutoutPng = BuildTransparentCirclePng(180, 180, radiusPx: 52);
        AssetId assetId = store.RegisterAsset(cutoutPng);

        var imageNode = new ImageNode(
            NodeId.New(),
            "ملصق شفاف",
            new RectMm(20, 20, 60, 60),
            assetId,
            assetId,
            CropSpec.Identity);

        var engine = new ClipperVectorPathEngine(store);
        var zeroOffset = engine.ComputeDieCutContour(imageNode, offsetMm: 0.0);
        var inflated = engine.ComputeDieCutContour(imageNode, offsetMm: 3.0);

        Assert.NotNull(zeroOffset);
        Assert.NotNull(inflated);

        // Circle diameter is (104/180)*60 = ~34.7mm (strictly smaller than the 60x60mm full image bounds).
        Assert.InRange(zeroOffset!.Value.BoundsMm.Width, 32.0, 38.0);
        Assert.InRange(zeroOffset.Value.BoundsMm.Height, 32.0, 38.0);

        // Inflating by 3.0 mm on each side grows width and height by ~6.0 mm.
        Assert.InRange(inflated!.Value.BoundsMm.Width, zeroOffset.Value.BoundsMm.Width + 5.2, zeroOffset.Value.BoundsMm.Width + 6.8);
        Assert.InRange(inflated.Value.BoundsMm.Height, zeroOffset.Value.BoundsMm.Height + 5.2, zeroOffset.Value.BoundsMm.Height + 6.8);
    }

    [Fact]
    public void PrintMarksAndCutContour_OffsetExpandsSheetContourBounds()
    {
        var rect = new ShapeNode(
            NodeId.New(),
            "Square",
            new RectMm(20, 20, 30, 30),
            ShapeKind.Rectangle,
            new SolidShapeFill(ColorRgba.Black));
        var page = new PageModel(PageId.New(), "P1", 100, 100, 0, 3, new SolidBackground(ColorRgba.White), [rect]);

        using SKPath basePath = PrintMarksAndCutContourRenderer.BuildSheetCutContourPath(page);
        using SKPath offsetPath = PrintMarksAndCutContourRenderer.BuildSheetCutContourPath(page, offsetMm: 2.5);

        Assert.True(basePath.GetTightBounds(out SKRect baseBounds));
        Assert.True(offsetPath.GetTightBounds(out SKRect offsetBounds));
        Assert.InRange(baseBounds.Width, 29.8, 30.2);
        Assert.InRange(offsetBounds.Width, 34.6, 35.4);
        Assert.InRange(offsetBounds.Height, 34.6, 35.4);
    }

    private static byte[] BuildTransparentCirclePng(int w, int h, float radiusPx)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { Color = new SKColor(16, 120, 220, 255), IsAntialias = true };
        surface.Canvas.DrawCircle(w * 0.5f, h * 0.5f, radiusPx, paint);
        using SKImage img = surface.Snapshot();
        using SKData data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
