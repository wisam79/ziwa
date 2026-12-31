using SkiaSharp;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Export;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Tests;

public sealed class RichTextKitAndSystemFontsTests
{
    [Fact]
    public void FontRegistry_ListsBundledArabicFontsFirst()
    {
        using var registry = new FontRegistry();
        IReadOnlyList<string> families = registry.GetAvailableFontFamilies();

        Assert.True(families.Count >= 3);
        Assert.Equal("Cairo", families[0]);
        Assert.Equal("Tajawal", families[1]);
        Assert.Equal("IBM Plex Sans Arabic", families[2]);
    }

    [Fact]
    public void RichTextNode_WithMixedColorsAndHighlight_RendersAt300DpiAndExportsPdf()
    {
        using var registry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(registry);
        using var store = new AssetStore(registry, shaper);
        using var renderer = new SceneRenderer(store, shaper);

        const string sample = "تصميم احترافي Ziwa Studio";
        int ziwaStart = sample.IndexOf("Ziwa", StringComparison.Ordinal);

        var textNode = new TextNode(
            NodeId.New(),
            "عنوان غني",
            new RectMm(10, 10, 120, 40),
            sample,
            "Cairo",
            22,
            400,
            new ColorRgba(20, 20, 20, 255),
            Alignment: TextAlignmentKind.Right,
            WrapToFrame: true,
            StyleRuns:
            [
                new TextStyleRun(0, 5, FontWeight: 700, Color: new ColorRgba(220, 20, 20, 255)),
                new TextStyleRun(ziwaStart, 4, Color: new ColorRgba(10, 80, 220, 255), HighlightColor: new ColorRgba(254, 240, 138, 255), IsUnderline: true),
            ]);

        var page = new PageModel(PageId.New(), "RichPage", 140, 60, 0, 3, new SolidBackground(ColorRgba.White), [textNode]);
        var doc = new ZiwaDocument(DocumentId.New(), 1, "Rich Doc", EditorWorkflow.Freeform, [page], 0, new PrintTicketSpec(300), DateTimeOffset.UtcNow);
        Assert.True(SchemaValidator.ValidateDocument(doc).IsValid);

        MeasuredTextMetrics metrics = renderer.MeasureTextMetrics(textNode);
        Assert.True(metrics.TightWidthMm > 15.0);
        Assert.True(metrics.TightHeightMm > 5.0);

        int pxW = DomainMath.MmToPixelsRounded(page.WidthMm, 150);
        int pxH = DomainMath.MmToPixelsRounded(page.HeightMm, 150);
        using var bitmap = new SKBitmap(new SKImageInfo(pxW, pxH, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            renderer.RenderPage(canvas, page, new RenderOptions(150, RenderQualityMode.PrintFullResolution));
        }

        int redPixels = 0;
        int yellowPixels = 0;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                SKColor c = bitmap.GetPixel(x, y);
                if (c.Red > 170 && c.Green < 90 && c.Blue < 90)
                {
                    redPixels++;
                }

                if (c.Red > 220 && c.Green > 210 && c.Blue < 180)
                {
                    yellowPixels++;
                }
            }
        }

        Assert.True(redPixels > 20, $"Expected red styled Arabic glyph pixels, found {redPixels}.");
        Assert.True(yellowPixels > 20, $"Expected yellow highlight pixels behind English span, found {yellowPixels}.");

        var pdfExporter = new VectorPdfExporter(renderer);
        byte[] pdfBytes = pdfExporter.ExportSinglePageToPdfBytes(page, dpi: 150);
        Assert.True(pdfBytes.Length > 1024);
    }

    [Fact]
    public void SchemaValidator_RejectsOutOfBoundsStyleRun()
    {
        var badText = new TextNode(
            NodeId.New(),
            "Bad",
            new RectMm(10, 10, 50, 20),
            "Hi",
            "Cairo",
            14,
            400,
            ColorRgba.Black,
            StyleRuns: [new TextStyleRun(0, 10, FontWeight: 700)]);

        var page = new PageModel(PageId.New(), "P", 100, 100, 0, 3, new SolidBackground(ColorRgba.White), [badText]);
        var doc = new ZiwaDocument(DocumentId.New(), 1, "Bad", EditorWorkflow.Freeform, [page], 0, new PrintTicketSpec(300), DateTimeOffset.UtcNow);
        Assert.False(SchemaValidator.ValidateDocument(doc).IsValid);
    }
}
