using SkiaSharp;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Export;
using Ziwa.Rendering.Geometry;
using Ziwa.Rendering.Typography;
using Ziwa.Rendering.Viewport;

namespace Ziwa.Rendering.Tests;

public sealed class CanvasViewportAndImageFlipTests
{
    private static readonly SKColor TopLeftCoral = new(230, 57, 70, 255);
    private static readonly SKColor BottomRightTeal = new(20, 184, 166, 255);

    [Fact]
    public void ImageNode_And_ImageShapeFill_FlipAndFilters_RenderAccuratelyAt300Dpi()
    {
        using var store = new AssetStore();
        using var registry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(registry);
        var renderer = new SceneRenderer(store, shaper, new TextOnCurveRenderer(registry, shaper));
        var exporter = new PngJpegExporter(renderer);

        AssetId photoId = store.RegisterAsset(CreateQuadrantPng(120, 120));

        var flippedNode = new ImageNode(
            Id: NodeId.New(),
            Name: "صورة مقلوبة",
            BoundsMm: new RectMm(10, 10, 40, 40),
            CurrentAssetId: photoId,
            OriginalAssetId: photoId,
            Crop: CropSpec.Identity,
            FlipHorizontal: true,
            FlipVertical: true);

        var flippedShape = new ShapeNode(
            Id: NodeId.New(),
            Name: "مستطيل مقلوب بفلتر",
            BoundsMm: new RectMm(60, 10, 40, 40),
            Kind: ShapeKind.Rectangle,
            Fill: new ImageShapeFill(
                photoId,
                photoId,
                CropSpec.Identity,
                FlipHorizontal: true,
                FlipVertical: false,
                Filters: new ImageFilterSpec(Preset: PhotoFilterPreset.ClassicBw)));

        var page = new PageModel(
            PageId.New(),
            "اختبار القلب",
            110,
            60,
            0,
            2,
            new SolidBackground(ColorRgba.White),
            [flippedNode, flippedShape]);

        byte[] png300 = exporter.ExportPageToBytes(page, 300.0, RasterExportFormat.Png);
        using SKBitmap bmp = SKBitmap.Decode(png300);

        // Flipped both H & V: original top-left (Coral) moves to bottom-right (40, 40); original bottom-right (Teal) moves to top-left (20, 20)
        SKColor nodeTopLeft = bmp.GetPixel(DomainMath.MmToPixelsRounded(20, 300.0), DomainMath.MmToPixelsRounded(20, 300.0));
        SKColor nodeBottomRight = bmp.GetPixel(DomainMath.MmToPixelsRounded(40, 300.0), DomainMath.MmToPixelsRounded(40, 300.0));
        Assert.True(nodeTopLeft.Green > 140 && nodeTopLeft.Red < 80, $"Expected Teal after H+V flip, got {nodeTopLeft}");
        Assert.True(nodeBottomRight.Red > 180 && nodeBottomRight.Green < 90, $"Expected Coral after H+V flip, got {nodeBottomRight}");

        // Shape flipped H only + ClassicBw filter -> top-right (90, 20) corresponds to original top-left, rendered grayscale (R==G==B)
        SKColor shapeTopRight = bmp.GetPixel(DomainMath.MmToPixelsRounded(90, 300.0), DomainMath.MmToPixelsRounded(20, 300.0));
        Assert.True(Math.Abs(shapeTopRight.Red - shapeTopRight.Green) <= 2 && Math.Abs(shapeTopRight.Green - shapeTopRight.Blue) <= 2,
            $"Expected ClassicBw grayscale pixel on ImageShapeFill, got {shapeTopRight}");
    }

    [Fact]
    public void CropViewportMath_ComputeFullImageGhostRect_MatchesFrameAtIdentityAndZoom()
    {
        var frame = new RectMm(50, 40, 80, 60);
        RectMm identityGhost = CropViewportMath.ComputeFullImageGhostRect(1600, 1200, frame, CropSpec.Identity);
        Assert.Equal(50.0, identityGhost.X, precision: 3);
        Assert.Equal(40.0, identityGhost.Y, precision: 3);
        Assert.Equal(80.0, identityGhost.Width, precision: 3);
        Assert.Equal(60.0, identityGhost.Height, precision: 3);

        RectMm zoomedGhost = CropViewportMath.ComputeFullImageGhostRect(1600, 1200, frame, new CropSpec(2.0, 0.0, 0.0));
        Assert.Equal(160.0, zoomedGhost.Width, precision: 3);
        Assert.Equal(120.0, zoomedGhost.Height, precision: 3);
        Assert.Equal(10.0, zoomedGhost.X, precision: 3);
        Assert.Equal(10.0, zoomedGhost.Y, precision: 3);
    }

    [Fact]
    public void ViewportTransform_ZoomAroundCenter_ActualSize_And_FitRectMm_AreExact()
    {
        var initial = new ViewportTransform(1.0, 10.0, 20.0, 1.0);
        ViewportTransform zoomed = initial.ZoomAroundCenter(800.0, 600.0, 2.0);
        (double cxBefore, double cyBefore) = initial.DipToPageMm(400.0, 300.0);
        (double cxAfter, double cyAfter) = zoomed.DipToPageMm(400.0, 300.0);
        Assert.Equal(cxBefore, cxAfter, precision: 6);
        Assert.Equal(cyBefore, cyAfter, precision: 6);

        ViewportTransform actual = ViewportTransform.CenterAtActualSize(1000.0, 800.0, 210.0, 297.0);
        Assert.Equal(1.0, actual.Zoom, precision: 6);
        (double centerX, double centerY) = actual.PageMmToDip(105.0, 148.5);
        Assert.Equal(500.0, centerX, precision: 4);
        Assert.Equal(400.0, centerY, precision: 4);

        var target = new RectMm(40.0, 50.0, 60.0, 40.0);
        ViewportTransform fitted = ViewportTransform.FitRectMm(800.0, 600.0, target, paddingDip: 40.0);
        (double fitCx, double fitCy) = fitted.PageMmToDip(target.CenterX, target.CenterY);
        Assert.Equal(400.0, fitCx, precision: 4);
        Assert.Equal(300.0, fitCy, precision: 4);
    }

    private static byte[] CreateQuadrantPng(int w, int h)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        surface.Canvas.Clear(new SKColor(226, 232, 240, 255));
        using var p1 = new SKPaint { Color = TopLeftCoral };
        surface.Canvas.DrawRect(0, 0, w * 0.5f, h * 0.5f, p1);
        using var p2 = new SKPaint { Color = BottomRightTeal };
        surface.Canvas.DrawRect(w * 0.5f, h * 0.5f, w * 0.5f, h * 0.5f, p2);
        using SKImage img = surface.Snapshot();
        using SKData data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
