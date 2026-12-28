using ImageMagick;
using SkiaSharp;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Ai;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Export;
using Ziwa.Rendering.Filters;
using Ziwa.Rendering.PrePress;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Tests;

public sealed class CriticalBugRegressionsTests
{
    [Fact]
    public void DisplayProxyCache_RefCountedEvictionKeepsActiveLeaseAlive()
    {
        using var bmp1 = new SKBitmap(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);
        bmp1.Erase(SKColors.Blue);
        using SKData data1 = bmp1.Encode(SKEncodedImageFormat.Png, 100);

        using var bmp2 = new SKBitmap(100, 100, SKColorType.Rgba8888, SKAlphaType.Premul);
        bmp2.Erase(SKColors.Red);
        using SKData data2 = bmp2.Encode(SKEncodedImageFormat.Png, 100);

        using var store = new AssetStore(previewCacheMaxBytes: 100 * 100 * 4);
        AssetId id1 = store.RegisterAsset(data1.ToArray());
        AssetId id2 = store.RegisterAsset(data2.ToArray());

        using AssetImageLease lease1 = store.AcquireImage(id1, RenderQualityMode.InteractivePreview);
        // Acquiring id2 evicts id1 from the LRU cache, but lease1 must keep its native SKImage alive.
        using AssetImageLease lease2 = store.AcquireImage(id2, RenderQualityMode.InteractivePreview);

        Assert.NotNull(lease1.Image);
        Assert.NotNull(lease2.Image);
        Assert.Equal(100, lease1.Image!.Width);
        Assert.NotEqual(IntPtr.Zero, lease1.Image.Handle);
        Assert.Equal(100, lease2.Image!.Width);
    }

    [Fact]
    public void AlphaMaskCompositor_CreatePremulCopy_ConvertsAlphaType()
    {
        using var unpremul = new SKBitmap(new SKImageInfo(2, 2, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        unpremul.SetPixel(0, 0, new SKColor(200, 100, 50, 128));

        using SKBitmap premul = AlphaMaskCompositor.CreatePremulCopy(unpremul);
        Assert.Equal(SKAlphaType.Premul, premul.AlphaType);
        // Inspect raw premultiplied bytes directly because SKBitmap.GetPixel() unpremultiplies.
        ReadOnlySpan<byte> raw = premul.GetPixelSpan();
        Assert.InRange(raw[0], 95, 105);
        Assert.InRange(raw[1], 45, 55);
        Assert.InRange(raw[2], 20, 30);
        Assert.Equal(128, raw[3]);

        byte[] rgba = new byte[2 * 2 * 4];
        AlphaMaskCompositor.ReadRgbaPixels(premul, rgba);
        Assert.InRange(rgba[0], 190, 210);
        Assert.InRange(rgba[1], 92, 108);
        Assert.InRange(rgba[2], 42, 58);
    }

    [Fact]
    public void CmykTiffExporter_OutputsFourChannelCmykAndRejectsRgbCustomProfile()
    {
        using var assetStore = new AssetStore();
        using var registry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(registry);
        var renderer = new SceneRenderer(assetStore, shaper, new TextOnCurveRenderer(registry, shaper));
        var exporter = new CmykTiffExporter(renderer);

        var page = new PageModel(
            PageId.New(),
            "CMYK",
            40.0,
            30.0,
            0.0,
            2.0,
            new SolidBackground(ColorRgba.White),
            [
                new ShapeNode(
                    NodeId.New(),
                    "مربع",
                    new RectMm(5, 5, 30, 20),
                    ShapeKind.Rectangle,
                    new SolidShapeFill(new ColorRgba(20, 100, 200, 255))),
            ]);

        byte[] tiff = exporter.ExportPageToCmykTiffBytes(page, dpi: 150.0, profileKind: CmykProfileKind.CoatedFogra39);
        using (var img = new MagickImage(tiff))
        {
            Assert.Equal(ColorSpace.CMYK, img.ColorSpace);
            Assert.False(img.HasAlpha);
            Assert.Equal(4u, img.ChannelCount);
        }

        byte[] srgbIcc = ColorProfiles.SRGB.ToByteArray()!;
        Assert.Throws<InvalidDataException>(() =>
            exporter.ExportPageToCmykTiffBytes(page, dpi: 150.0, profileKind: CmykProfileKind.CustomIcc, customIccProfileBytes: srgbIcc));
    }

    [Fact]
    public void ImageFilterPipeline_BlurMatchesBetweenPreviewAnd300DpiAndPixelPass()
    {
        using var bmp = new SKBitmap(new SKImageInfo(200, 200, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.Black);
            using var p = new SKPaint { Color = SKColors.White };
            c.DrawRect(100, 0, 100, 200, p);
        }

        using SKImage src = SKImage.FromBitmap(bmp);
        byte SampleAtX(double dpi, double sharpen)
        {
            int px = Math.Max(1, (int)Math.Round(50.0 * dpi / 25.4));
            using var surface = SKSurface.Create(new SKImageInfo(px, px, SKColorType.Rgba8888, SKAlphaType.Premul));
            SKCanvas canvas = surface.Canvas;
            canvas.Scale((float)(dpi / 25.4));
            var spec = new ImageFilterSpec(BlurPx: 8.0, Sharpen: sharpen);
            using ImageFilterPipeline pipe = ImageFilterPipeline.Prepare(
                src,
                SKRect.Create(0, 0, 200, 200),
                50.0,
                50.0,
                dpi,
                spec,
                RenderQualityMode.PrintFullResolution);
            using var paint = new SKPaint { ColorFilter = pipe.ColorFilter, ImageFilter = pipe.ImageFilter };
            canvas.DrawImage(pipe.Image, pipe.SourceRect, SKRect.Create(0, 0, 50, 50), paint);
            using SKImage snap = surface.Snapshot();
            using SKBitmap read = SKBitmap.FromImage(snap);
            return read.GetPixel((int)Math.Round(px * 0.44), px / 2).Red;
        }

        byte r96 = SampleAtX(96.0, 0.0);
        byte r300 = SampleAtX(300.0, 0.0);
        Assert.InRange(Math.Abs(r96 - r300), 0, 15);
    }

    [Fact]
    public void PrintMarksAndCutContourRenderer_WithoutBleed_KeepsMarksInsideCanvas()
    {
        var page = new PageModel(
            PageId.New(),
            "قص",
            40.0,
            30.0,
            BleedMm: 6.0,
            SafeMarginMm: 2.0,
            new SolidBackground(ColorRgba.White),
            []);

        double marksMm = PrintMarksAndCutContourRenderer.DefaultMarksMarginMm;
        const float pxPerMm = 20.0f;
        int wPx = (int)Math.Ceiling((40.0 + (2 * marksMm)) * pxPerMm);
        int hPx = (int)Math.Ceiling((30.0 + (2 * marksMm)) * pxPerMm);
        using var surface = SKSurface.Create(new SKImageInfo(wPx, hPx, SKColorType.Rgba8888, SKAlphaType.Premul));
        SKCanvas canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        canvas.Scale(pxPerMm);
        canvas.Translate((float)marksMm, (float)marksMm);
        PrintMarksAndCutContourRenderer.RenderCropAndRegistrationMarks(canvas, page, includeCropMarks: true, includeRegistrationMarks: true, includeBleed: false);

        using SKImage snap = surface.Snapshot();
        using SKBitmap bmp = SKBitmap.FromImage(snap);
        bool foundDarkMark = false;
        int marksPx = (int)(marksMm * pxPerMm);
        for (int x = 0; x < marksPx; x++)
        {
            if (bmp.GetPixel(x, marksPx).Red < 100 || bmp.GetPixel(x, marksPx - 1).Red < 100)
            {
                foundDarkMark = true;
                break;
            }
        }

        // Registration target sits at (marksMm - (1.5 + 2.5)) = 4.0mm, well inside canvas bounds.
        int regCenterPx = (int)Math.Round((marksMm - 4.0) * pxPerMm);
        bool foundRegMark = bmp.GetPixel(regCenterPx, regCenterPx).Red < 100;

        Assert.True(foundDarkMark);
        Assert.True(foundRegMark);
    }
}
