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
    public void FontRegistry_CairoNamedInstancesHaveDistinctRealWeightsAndShaping()
    {
        using var registry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(registry);
        var advances = new HashSet<float>();
        for (int weight = 200; weight <= 900; weight += 100)
        {
            FontRegistry.FontEntry entry = registry.ResolveFont("Cairo", weight);
            Assert.Equal(weight, entry.Typeface.FontWeight);
            Assert.Equal(weight, entry.Weight);
            Assert.Same(entry, registry.ResolveFont(" cairo ", weight + 20));
            ShapedLineResult line = shaper.ShapeLine("الطباعة Ziwa 300", "Cairo", weight, 6, TextDirectionMode.Rtl);
            Assert.True(line.TotalAdvanceMm > 0);
            advances.Add(line.TotalAdvanceMm);
        }

        Assert.True(advances.Count > 2, "The shaper must not collapse Cairo to regular and bold.");
        Assert.Same(registry.ResolveFont("Cairo", 200), registry.ResolveFont("Cairo", 100));
        Assert.Same(registry.ResolveFont("Cairo", 900), registry.ResolveFont("Cairo", 1000));
        Assert.Same(registry.ResolveFont("Cairo", 600), registry.ResolveFont("Missing Ziwa Test Family", 590));
        Assert.Same(registry.ResolveFont("Cairo", 500), registry.ResolveFont(" ", 500));
    }

    [Theory]
    [InlineData("Tajawal")]
    [InlineData("IBM Plex Sans Arabic")]
    public void FontRegistry_StaticFamiliesShareNearestRealFaceAndBreakTiesDown(string family)
    {
        using var registry = new FontRegistry();
        FontRegistry.FontEntry regular = registry.ResolveFont(family, 400);
        FontRegistry.FontEntry bold = registry.ResolveFont(family, 700);
        Assert.Equal(400, regular.Typeface.FontWeight);
        Assert.Equal(700, bold.Typeface.FontWeight);
        Assert.Same(regular, registry.ResolveFont(family, 100));
        Assert.Same(regular, registry.ResolveFont(family, 550));
        Assert.Same(bold, registry.ResolveFont(family, 551));
        Assert.Same(bold, registry.ResolveFont(family, 1000));
    }

    [Fact]
    public void FontRegistry_SystemFamilyUsesNearestInstalledUprightWeightWhenAvailable()
    {
        using var registry = new FontRegistry();
        foreach (string family in new[] { "Segoe UI", "Calibri", "DejaVu Sans", "Lato" })
        {
            using SKFontStyleSet styles = SKFontManager.Default.GetFontStyles(family);
            var weights = new SortedSet<int>();
            for (int i = 0; i < styles.Count; i++)
            {
                using SKFontStyle style = styles[i];
                if (style.Slant == SKFontStyleSlant.Upright && style.Width == (int)SKFontStyleWidth.Normal)
                {
                    weights.Add(style.Weight);
                }
            }

            if (weights.Count < 3)
            {
                continue; // System fonts are optional on headless hosts.
            }

            foreach (int weight in weights)
            {
                FontRegistry.FontEntry entry = registry.ResolveFont(family, weight);
                Assert.Equal(family, entry.Family, ignoreCase: true);
                Assert.Equal(weight, entry.Typeface.FontWeight);
            }

            int nearest = weights.MinBy(w => Math.Abs(w - 570));
            Assert.Same(registry.ResolveFont(family, nearest), registry.ResolveFont(family, 570));
            break;
        }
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

        const double dpi = 300;
        int pxW = DomainMath.MmToPixelsRounded(page.WidthMm, dpi);
        int pxH = DomainMath.MmToPixelsRounded(page.HeightMm, dpi);
        using var bitmap = new SKBitmap(new SKImageInfo(pxW, pxH, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(bitmap))
        {
            renderer.RenderPage(canvas, page, new RenderOptions(dpi, RenderQualityMode.PrintFullResolution));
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
        byte[] pdfBytes = pdfExporter.ExportSinglePageToPdfBytes(page, dpi);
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
