using System.Collections.Immutable;
using SkiaSharp;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Export;
using Ziwa.Rendering.PrePress;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Tests;

public sealed class PrintSheetPreviewRendererTests
{
    [Theory]
    [InlineData(0.0, true)]
    [InlineData(2.5, true)]
    [InlineData(2.5, false)]
    public void CutContourOffsetMm_MatchesSingleSurfaceTilesAndScaledPreview(double offsetMm, bool enabled)
    {
        using var assets = new AssetStore();
        using var fonts = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fonts);
        using var renderer = new SceneRenderer(assets, shaper, new TextOnCurveRenderer(fonts, shaper));
        var shape = new ShapeNode(NodeId.New(), "Square", new RectMm(10, 5, 10, 10),
            ShapeKind.Rectangle, new SolidShapeFill(ColorRgba.White));
        var page = new PageModel(PageId.New(), "Sheet", 30, 20, 0, 0, new SolidBackground(ColorRgba.White), [shape]);

        // At 10 px/mm, sample the left edge of the square on a non-origin tile.
        foreach (int limit in new[] { 6000, 64 })
        {
            byte[] rgba = TiledRasterRenderer.RenderPageToRgbaBytes(
                renderer, page, dpi: 254, includeBleed: false, includeCropMarks: false,
                includeRegistrationMarks: false, includeCutContour: enabled, clearColor: SKColors.White,
                out int width, out int height, maxSingleSurfaceEdgePx: limit, tileSizePx: 64, cutContourOffsetMm: offsetMm);
            Assert.Equal(300, width);
            Assert.Equal(200, height);
            bool HasContour(int x) => Enumerable.Range(x - 2, 5).Any(column => rgba[((100 * width + column) * 4) + 1] < 205);
            Assert.Equal(enabled && offsetMm == 0.0, HasContour(100));
            Assert.Equal(enabled && offsetMm == 2.5, HasContour(75));
        }

        // Half-size content, centered on the sheet: the 2.5 mm offset must scale with the artwork.
        var spec = new PrintSheetPreviewSpec(
            SheetWidthMm: 30, SheetHeightMm: 20, PrintableLeftMm: 0, PrintableTopMm: 0,
            PrintableWidthMm: 30, PrintableHeightMm: 20, ContentPhysicalLeftMm: 7.5, ContentPhysicalTopMm: 5,
            ContentWidthMm: 15, ContentHeightMm: 10, Borderless: true, IncludeBleed: false,
            IncludeCropMarks: false, IncludeRegistrationMarks: false, IncludeCutContour: enabled,
            ClipsAtHardwareMargins: false, CutContourOffsetMm: offsetMm);
        using SKBitmap preview = PrintSheetPreviewRenderer.RenderSheetPreviewBitmap(renderer, page, spec, maxEdgePx: 600);
        bool PreviewHasContour(int x) => Enumerable.Range(x - 2, 5).Any(column => preview.GetPixel(column, 200).Green < 205);
        Assert.Equal(enabled && offsetMm == 0.0, PreviewHasContour(250));
        Assert.Equal(enabled && offsetMm == 2.5, PreviewHasContour(225));
    }

    [Fact]
    public void RenderSheetPreviewBitmap_DrawsSheetContentMarksCutContourMarginsAndClipWarningCleanly()
    {
        using var assetStore = new AssetStore();
        using var fontRegistry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fontRegistry);
        var curveRenderer = new TextOnCurveRenderer(fontRegistry, shaper);
        var renderer = new SceneRenderer(assetStore, shaper, curveRenderer);

        var sticker = new StickerNode(
            Id: NodeId.New(),
            Name: "ختم",
            BoundsMm: new RectMm(20.0, 12.0, 28.0, 28.0),
            TemplateId: "commercial-seal",
            Fields: ImmutableDictionary<string, string>.Empty.Add("title", "زِيوا"),
            Palette: ParametricStickerCatalog.CommercialSeal.DefaultPalette);

        var page = new PageModel(
            Id: PageId.New(),
            Name: "بطاقة",
            WidthMm: 90.0,
            HeightMm: 50.0,
            BleedMm: 3.0,
            SafeMarginMm: 3.0,
            Background: new SolidBackground(ColorRgba.White),
            Nodes: [sticker]);

        var portraitSpec = new PrintSheetPreviewSpec(
            SheetWidthMm: 210.0,
            SheetHeightMm: 297.0,
            PrintableLeftMm: 5.0,
            PrintableTopMm: 5.0,
            PrintableWidthMm: 200.0,
            PrintableHeightMm: 287.0,
            ContentPhysicalLeftMm: 49.0,
            ContentPhysicalTopMm: 112.5,
            ContentWidthMm: 112.0,
            ContentHeightMm: 72.0,
            Borderless: false,
            IncludeBleed: true,
            IncludeCropMarks: true,
            IncludeRegistrationMarks: true,
            IncludeCutContour: true,
            ClipsAtHardwareMargins: false,
            PreviewDpi: 150.0);

        using SKBitmap portraitBmp = PrintSheetPreviewRenderer.RenderSheetPreviewBitmap(renderer, page, portraitSpec, maxEdgePx: 600);
        Assert.Equal(600, portraitBmp.Height);
        Assert.InRange(portraitBmp.Width, 420, 428);

        // Corner margin pixel (2, 2) lies inside unprintable border -> shaded darker than pure white
        SKColor cornerMarginPixel = portraitBmp.GetPixel(2, 2);
        Assert.True(cornerMarginPixel.Red < 245 && cornerMarginPixel.Green < 245 && cornerMarginPixel.Blue < 245);

        // CutContour magenta (antialiased hairline over white: R & B noticeably above G) appears on sheet
        Assert.True(ContainsColorMatch(portraitBmp, c => c.Red > c.Green + 15 && c.Blue > c.Green + 8));

        // Borderless sheet leaves corner pixel pure white
        using SKBitmap borderlessBmp = PrintSheetPreviewRenderer.RenderSheetPreviewBitmap(
            renderer,
            page,
            portraitSpec with { Borderless = true, PrintableLeftMm = 0, PrintableTopMm = 0, PrintableWidthMm = 210, PrintableHeightMm = 297 },
            maxEdgePx: 600);
        SKColor borderlessCorner = borderlessBmp.GetPixel(2, 2);
        Assert.Equal(255, borderlessCorner.Red);
        Assert.Equal(255, borderlessCorner.Green);
        Assert.Equal(255, borderlessCorner.Blue);

        // Landscape orientation flips dimensions
        var landscapeSpec = portraitSpec with
        {
            SheetWidthMm = 297.0,
            SheetHeightMm = 210.0,
            PrintableWidthMm = 287.0,
            PrintableHeightMm = 200.0,
        };
        using SKBitmap landscapeBmp = PrintSheetPreviewRenderer.RenderSheetPreviewBitmap(renderer, page, landscapeSpec, maxEdgePx: 600);
        Assert.Equal(600, landscapeBmp.Width);
        Assert.InRange(landscapeBmp.Height, 420, 428);

        // Hardware margin clip renders visible warning pixels (high R, lower G/B)
        using SKBitmap clippedBmp = PrintSheetPreviewRenderer.RenderSheetPreviewBitmap(
            renderer,
            page,
            portraitSpec with { ClipsAtHardwareMargins = true },
            maxEdgePx: 600);
        Assert.True(ContainsColorMatch(clippedBmp, c => c.Red > 190 && c.Green < 110 && c.Blue < 110));
    }

    private static bool ContainsColorMatch(SKBitmap bmp, Func<SKColor, bool> predicate)
    {
        for (int y = 0; y < bmp.Height; y++)
        {
            for (int x = 0; x < bmp.Width; x++)
            {
                if (predicate(bmp.GetPixel(x, y)))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
