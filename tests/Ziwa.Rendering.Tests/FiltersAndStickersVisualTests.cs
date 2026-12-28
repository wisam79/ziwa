using System.Collections.Immutable;
using SkiaSharp;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Export;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Tests;

public sealed class FiltersAndStickersVisualTests
{
    [Fact]
    public void ImageFilterPipeline_ThresholdAndBwPreset_MatchNumericallyAcrossPreviewAnd300Dpi()
    {
        using var store = new AssetStore();
        using var registry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(registry);
        var renderer = new SceneRenderer(store, shaper, new TextOnCurveRenderer(registry, shaper));
        var exporter = new PngJpegExporter(renderer);

        AssetId gradientId = store.RegisterAsset(CreateGradientPhotoPng(200, 120));

        // 1) LuminanceThreshold must output strictly binary pure black/white RGB pixels at both 96 DPI & 300 DPI
        var thresholdPage = new PageModel(
            PageId.New(),
            "عتبة ثنائية",
            60.0,
            40.0,
            0.0,
            2.0,
            new SolidBackground(ColorRgba.White),
            [
                new ImageNode(
                    NodeId.New(),
                    "صورة عتبة",
                    new RectMm(5, 5, 50, 30),
                    gradientId,
                    gradientId,
                    CropSpec.Identity,
                    Filters: new ImageFilterSpec(LuminanceThreshold: 0.5)),
            ]);

        byte[] export300 = exporter.ExportPageToBytes(thresholdPage, 300.0, RasterExportFormat.Png);
        using SKBitmap exportBmp = SKBitmap.Decode(export300);

        byte[] preview96 = exporter.ExportPageToBytes(thresholdPage, 96.0, RasterExportFormat.Png);
        using SKBitmap previewBmp = SKBitmap.Decode(preview96);

        AssertStrictlyBlackAndWhiteInsideRect(previewBmp, 8, 8, 44, 24, 96.0);
        AssertStrictlyBlackAndWhiteInsideRect(exportBmp, 8, 8, 44, 24, 300.0);

        // 2) ClassicBw preset + PixelateBlockSize produces neutral grayscale mosaic
        var bwPixelPage = thresholdPage with
        {
            Nodes =
            [
                new ImageNode(
                    NodeId.New(),
                    "أبيض وأسود منقّط",
                    new RectMm(5, 5, 50, 30),
                    gradientId,
                    gradientId,
                    CropSpec.Identity,
                    Filters: new ImageFilterSpec(Contrast: 0.15, PixelateBlockSize: 8, Preset: PhotoFilterPreset.ClassicBw)),
            ],
        };

        byte[] bwBytes = exporter.ExportPageToBytes(bwPixelPage, 300.0, RasterExportFormat.Png);
        using SKBitmap bwBmp = SKBitmap.Decode(bwBytes);
        SKColor sample = bwBmp.GetPixel(bwBmp.Width / 2, bwBmp.Height / 2);
        Assert.True(Math.Abs(sample.Red - sample.Green) <= 2 && Math.Abs(sample.Green - sample.Blue) <= 2,
            $"ClassicBw should yield neutral grayscale, got {sample}.");
    }

    [Fact]
    public void TemperatureSharpenAndAutoEnhance_WorkAcrossPreviewAnd300Dpi()
    {
        using var store = new AssetStore();
        using var registry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(registry);
        var renderer = new SceneRenderer(store, shaper, new TextOnCurveRenderer(registry, shaper));
        var exporter = new PngJpegExporter(renderer);

        AssetId neutralId = store.RegisterAsset(CreateGradientPhotoPng(120, 80));
        var basePage = new PageModel(
            PageId.New(),
            "دفء وحدة",
            60.0,
            40.0,
            0.0,
            2.0,
            new SolidBackground(ColorRgba.White),
            [
                new ImageNode(
                    NodeId.New(),
                    "صورة",
                    new RectMm(5, 5, 50, 30),
                    neutralId,
                    neutralId,
                    CropSpec.Identity,
                    Filters: new ImageFilterSpec(Temperature: 0.6)),
            ]);

        byte[] warmBytes = exporter.ExportPageToBytes(basePage, 300.0, RasterExportFormat.Png);
        using SKBitmap warmBmp = SKBitmap.Decode(warmBytes);
        SKColor warmMid = warmBmp.GetPixel(warmBmp.Width / 2, warmBmp.Height / 2);
        Assert.True(warmMid.Red > warmMid.Blue + 15, $"Expected warm tint R > B, got {warmMid}.");

        // Cool tint shifts blue above red
        var coolPage = basePage with
        {
            Nodes = [((ImageNode)basePage.Nodes[0]) with { Filters = new ImageFilterSpec(Temperature: -0.6) }],
        };
        byte[] coolBytes = exporter.ExportPageToBytes(coolPage, 300.0, RasterExportFormat.Png);
        using SKBitmap coolBmp = SKBitmap.Decode(coolBytes);
        SKColor coolMid = coolBmp.GetPixel(coolBmp.Width / 2, coolBmp.Height / 2);
        Assert.True(coolMid.Blue > coolMid.Red + 15, $"Expected cool tint B > R, got {coolMid}.");

        // Auto-enhance on a dark, low-contrast warm image lifts brightness, contrast, and cools cast gently
        using var darkWarmBmp = new SKBitmap(new SKImageInfo(96, 64, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        using (var c = new SKCanvas(darkWarmBmp))
        {
            c.Clear(new SKColor(72, 58, 42, 255));
            using var p = new SKPaint { Color = new SKColor(96, 78, 58, 255) };
            c.DrawRect(24, 16, 48, 32, p);
        }

        using SKImage darkImg = SKImage.FromBitmap(darkWarmBmp);
        ImageFilterSpec enhanced = Ziwa.Rendering.Filters.ImageAutoEnhanceAnalyzer.AnalyzeImage(darkImg);
        Assert.True(enhanced.Brightness > 0.05);
        Assert.True(enhanced.Contrast > 0.05);
        Assert.True(enhanced.Temperature < 0.0);
        Assert.True(enhanced.Sharpen > 0.0);
    }

    [Fact]
    public async Task ParametricStickersAndCollageSheet_RenderCrisplyAt300Dpi()
    {
        using var store = new AssetStore();
        using var registry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(registry);
        var renderer = new SceneRenderer(store, shaper, new TextOnCurveRenderer(registry, shaper));
        var exporter = new PngJpegExporter(renderer);

        AssetId photoId = store.RegisterAsset(CreateGradientPhotoPng(180, 240));
        CollageLayoutModel collage = PhysicalGridBuilder.BuildOrReflowLayout(101.6, 152.4, CollagePresets.IdOfficial40x60);
        collage = collage with
        {
            AutoRepeatMode = true,
            Slots = collage.Slots.Select(s => s with
            {
                AssignedAssetId = photoId,
                OriginalAssetId = photoId,
                QuarterTurns = s.Index % 2,
                Filters = new ImageFilterSpec(Preset: PhotoFilterPreset.WarmStudio),
            }).ToImmutableArray(),
        };

        var stickerNodes = new List<SceneNode>();
        double[] ys = [6.0, 62.0];
        for (int i = 0; i < ParametricStickerCatalog.All.Length; i++)
        {
            StickerTemplateDefinition def = ParametricStickerCatalog.All[i];
            stickerNodes.Add(new StickerNode(
                new NodeId(Guid.Parse($"77777777-0000-0000-0000-00000000000{i}")),
                def.TitleAr,
                new RectMm(4.0 + ((i % 2) * 48.0), ys[i / 2], 42.0, 32.0),
                def.Id,
                def.Fields.ToImmutableDictionary(f => f.Key, f => f.DefaultValue),
                def.DefaultPalette));
        }

        var page = new PageModel(
            new PageId(Guid.Parse("77777777-1111-1111-1111-111111111111")),
            "كولاج وملصقات",
            101.6,
            152.4,
            0.0,
            3.0,
            new SolidBackground(ColorRgba.White),
            [.. stickerNodes],
            collage);

        byte[] png300 = exporter.ExportPageToBytes(page, 300.0, RasterExportFormat.Png);
        using SKBitmap bmp = SKBitmap.Decode(png300);

        await Verifier.Verify(new
        {
            StickerTemplateCount = ParametricStickerCatalog.All.Length,
            CollageSlotCount = collage.Slots.Length,
            ExportWidthPx = bmp.Width,
            ExportHeightPx = bmp.Height,
            SvgPicturesCached = store.SvgAssetCount,
        });
    }

    [Fact]
    public void CollageSlot_BackgroundColorContainModeShadowAndPrintCutGuides_RenderConsistentlyAcross96And300Dpi()
    {
        using var store = new AssetStore();
        using var registry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(registry);
        var renderer = new SceneRenderer(store, shaper, new TextOnCurveRenderer(registry, shaper));
        var exporter = new PngJpegExporter(renderer);

        // Create a wide transparent-border image (opaque crimson square in middle, transparent sides)
        using var bmpSrc = new SKBitmap(160, 80, SKColorType.Rgba8888, SKAlphaType.Premul);
        bmpSrc.Erase(SKColors.Transparent);
        using (var c = new SKCanvas(bmpSrc))
        using (var p = new SKPaint { Color = SKColors.Crimson, Style = SKPaintStyle.Fill })
        {
            c.DrawRect(40, 10, 80, 60, p);
        }

        using SKData encoded = bmpSrc.Encode(SKEncodedImageFormat.Png, 100);
        AssetId assetId = store.RegisterAsset(encoded.ToArray());

        var spec = new CollageGridSpec(
            "test-bg-contain",
            CollageSizingMode.FixedPhysicalCellMm,
            Rows: 1,
            Columns: 2,
            CellWidthMm: 40.0,
            CellHeightMm: 50.0,
            GapXMm: 6.0,
            GapYMm: 6.0,
            MarginMm: 5.0,
            ShowPrintCutGuides: true);

        CollageLayoutModel layout = PhysicalGridBuilder.BuildOrReflowLayout(100.0, 60.0, spec);
        var idBlue = new ColorRgba(24, 90, 189, 255);
        var slotShadow = new ShadowSpec(new ColorRgba(15, 23, 42, 90), 1.0, 1.5, 2.0);
        layout = layout with
        {
            Slots =
            [
                layout.Slots[0] with
                {
                    AssignedAssetId = assetId,
                    OriginalAssetId = assetId,
                    FitMode = CollageFitMode.Contain,
                    BackgroundColor = idBlue,
                    Shadow = slotShadow,
                },
                layout.Slots[1],
            ],
        };

        var page = new PageModel(
            PageId.New(),
            "كولاج متقدم",
            100.0,
            60.0,
            0.0,
            3.0,
            new SolidBackground(ColorRgba.White),
            [],
            layout);

        byte[] previewBytes = exporter.ExportPageToBytes(page, 96.0, RasterExportFormat.Png);
        byte[] printBytes = exporter.ExportPageToBytes(page, 300.0, RasterExportFormat.Png);
        using SKBitmap previewBmp = SKBitmap.Decode(previewBytes);
        using SKBitmap printBmp = SKBitmap.Decode(printBytes);

        // Top portion inside slot 0 (above Contain-letterboxed 160x80 image centered inside 40x50mm slot) must show idBlue background!
        RectMm s0 = layout.Slots[0].BoundsMm;
        SKColor prevBgSample = SampleAtMm(previewBmp, s0.X + 4.0, s0.Y + 4.0, 96.0);
        SKColor printBgSample = SampleAtMm(printBmp, s0.X + 4.0, s0.Y + 4.0, 300.0);
        Assert.InRange(prevBgSample.Blue - prevBgSample.Red, 120, 255);
        Assert.InRange(printBgSample.Blue - printBgSample.Red, 120, 255);

        // Center of slot 0 must show Crimson subject
        SKColor printSubject = SampleAtMm(printBmp, s0.CenterX, s0.CenterY, 300.0);
        Assert.InRange(printSubject.Red - printSubject.Blue, 150, 255);

        // Cut guide corner at slot 1 top-left should not be pure white
        RectMm s1 = layout.Slots[1].BoundsMm;
        SKColor guideSample = SampleAtMm(printBmp, s1.X, s1.Y, 300.0);
        Assert.True(guideSample.Red < 245, $"Expected printed cut guide tick at slot corner, got {guideSample}.");
    }

    [Fact]
    public void CollageSlot_FineRotationAndOpacity_RenderConsistentlyAt300Dpi()
    {
        using var store = new AssetStore();
        using var registry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(registry);
        var renderer = new SceneRenderer(store, shaper, new TextOnCurveRenderer(registry, shaper));
        var exporter = new PngJpegExporter(renderer);

        using var bmpSrc = new SKBitmap(200, 200, SKColorType.Rgba8888, SKAlphaType.Premul);
        bmpSrc.Erase(SKColors.Crimson);
        using SKData encoded = bmpSrc.Encode(SKEncodedImageFormat.Png, 100);
        AssetId assetId = store.RegisterAsset(encoded.ToArray());

        var spec = new CollageGridSpec(
            "test-fine-rotation",
            CollageSizingMode.FixedPhysicalCellMm,
            Rows: 1,
            Columns: 2,
            CellWidthMm: 40.0,
            CellHeightMm: 50.0,
            GapXMm: 6.0,
            GapYMm: 6.0,
            MarginMm: 5.0);

        CollageLayoutModel layout = PhysicalGridBuilder.BuildOrReflowLayout(100.0, 60.0, spec);
        layout = layout with
        {
            Slots =
            [
                layout.Slots[0] with
                {
                    AssignedAssetId = assetId,
                    OriginalAssetId = assetId,
                    RotationDeg = 20.0,
                    Opacity = 0.5,
                },
                layout.Slots[1],
            ],
        };

        var page = new PageModel(
            PageId.New(),
            "تدوير دقيق",
            100.0,
            60.0,
            0.0,
            3.0,
            new SolidBackground(ColorRgba.White),
            [],
            layout);

        byte[] printBytes = exporter.ExportPageToBytes(page, 300.0, RasterExportFormat.Png);
        using SKBitmap printBmp = SKBitmap.Decode(printBytes);
        RectMm s0 = layout.Slots[0].BoundsMm;

        // 50% opacity Crimson over white: center stays reddish but clearly washed toward white
        SKColor center = SampleAtMm(printBmp, s0.CenterX, s0.CenterY, 300.0);
        Assert.True(center.Red > 215, $"Expected blended crimson red channel, got {center}.");
        Assert.InRange((int)center.Green, 105, 175);

        // Expanded cover under 20-degree rotation still covers near-corner area (not page white)
        SKColor nearCorner = SampleAtMm(printBmp, s0.X + 2.0, s0.Y + 2.0, 300.0);
        Assert.True(nearCorner.Green < 200, $"Expected rotated cover to reach slot corner, got {nearCorner}.");
    }

    private static SKColor SampleAtMm(SKBitmap bmp, double xMm, double yMm, double dpi)
    {
        int x = Math.Clamp((int)Math.Round(xMm / 25.4 * dpi), 0, bmp.Width - 1);
        int y = Math.Clamp((int)Math.Round(yMm / 25.4 * dpi), 0, bmp.Height - 1);
        return bmp.GetPixel(x, y);
    }

    private static void AssertStrictlyBlackAndWhiteInsideRect(SKBitmap bmp, double xMm, double yMm, double wMm, double hMm, double dpi)
    {
        int x0 = (int)Math.Round(xMm / 25.4 * dpi);
        int y0 = (int)Math.Round(yMm / 25.4 * dpi);
        int x1 = Math.Min(bmp.Width - 1, (int)Math.Round((xMm + wMm) / 25.4 * dpi));
        int y1 = Math.Min(bmp.Height - 1, (int)Math.Round((yMm + hMm) / 25.4 * dpi));

        bool sawBlack = false;
        bool sawWhite = false;
        for (int y = y0; y <= y1; y += 2)
        {
            for (int x = x0; x <= x1; x += 2)
            {
                SKColor c = bmp.GetPixel(x, y);
                bool isBlack = c.Red == 0 && c.Green == 0 && c.Blue == 0;
                bool isWhite = c.Red == 255 && c.Green == 255 && c.Blue == 255;
                Assert.True(isBlack || isWhite, $"Threshold pixel must be 0 or 255, got {c}.");
                sawBlack |= isBlack;
                sawWhite |= isWhite;
            }
        }

        Assert.True(sawBlack && sawWhite, "Gradient image threshold must produce both black and white regions.");
    }

    private static byte[] CreateGradientPhotoPng(int w, int h)
    {
        using var surface = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul));
        using var shader = SKShader.CreateLinearGradient(
            new SKPoint(0, 0),
            new SKPoint(w, h),
            [new SKColor(20, 30, 60, 255), new SKColor(245, 225, 190, 255)],
            SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader };
        surface.Canvas.DrawRect(0, 0, w, h, paint);
        using SKImage img = surface.Snapshot();
        using SKData data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
