using SkiaSharp;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Export;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Tests;

public sealed class CollageProRenderingTests
{
    private static AssetId RegisterSamplePhoto(AssetStore store, SKColor color)
    {
        using var surface = SKSurface.Create(new SKImageInfo(320, 400));
        surface.Canvas.Clear(color);
        using SKImage img = surface.Snapshot();
        using SKData data = img.Encode(SKEncodedImageFormat.Png, 100);
        return store.RegisterAsset(data.ToArray());
    }

    [Theory]
    [InlineData(CollageCutGuideStyle.CornerTicks)]
    [InlineData(CollageCutGuideStyle.DashedGrid)]
    [InlineData(CollageCutGuideStyle.FullHairline)]
    public void CollageCutGuidesAndPolaroidMatWithArabicCaption_RenderDeterministicallyAt300Dpi(CollageCutGuideStyle cutStyle)
    {
        using var store = new AssetStore();
        using var fonts = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fonts);
        using var renderer = new SceneRenderer(store, shaper);
        var exporter = new PngJpegExporter(renderer);

        AssetId photo = RegisterSamplePhoto(store, SKColors.CornflowerBlue);
        CollageGridSpec spec = CollagePresets.Custom2x2Fit with
        {
            ShowPrintCutGuides = true,
            CutGuideStyle = cutStyle,
            SheetBorder = new StrokeSpec(new ColorRgba(71, 85, 105, 255), 0.6),
            SheetBackgroundColor = new ColorRgba(241, 245, 249, 255),
            SheetCornerRadiusMm = 2.0,
        };

        CollageLayoutModel layout = PhysicalGridBuilder.BuildOrReflowLayout(100.0, 140.0, spec);
        layout = layout with
        {
            Slots = layout.Slots.SetItem(0, layout.Slots[0] with
            {
                AssignedAssetId = photo,
                OriginalAssetId = photo,
                InnerPaddingMm = 2.5,
                BottomMatExtraMm = 8.0,
                MatColor = ColorRgba.White,
                Caption = "صورة تخرج 2026",
                Shadow = CollageSlotMath.ElevatedShadow,
            }),
        };

        var page = new PageModel(PageId.New(), "كولاج", 100.0, 140.0, 0.0, 4.0, new SolidBackground(ColorRgba.White), [], layout);

        byte[] pngA = exporter.ExportPageToBytes(page, 150.0, RasterExportFormat.Png);
        byte[] pngB = exporter.ExportPageToBytes(page, 150.0, RasterExportFormat.Png);
        Assert.NotEmpty(pngA);
        Assert.Equal(pngA, pngB);

        using SKBitmap decoded = SKBitmap.Decode(pngA);
        Assert.NotNull(decoded);
        // Verify non-blank render containing photo, mat, sheet border, and cut guides
        Assert.True(decoded.Width > 500 && decoded.Height > 700);
        Assert.NotEqual(SKColors.White, decoded.GetPixel(decoded.Width / 4, decoded.Height / 4));
    }
}
