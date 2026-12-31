using System.Collections.Immutable;
using SkiaSharp;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Svg;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Tests;

public sealed class Phase4SvgSecurityTests
{
    [Fact]
    public void SvgArabicTextOutliner_OutlinesArabicStickerTextIntoVectorPaths()
    {
        using var fontRegistry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fontRegistry);
        using var store = new AssetStore(fontRegistry, shaper);

        foreach (StickerTemplateDefinition def in ParametricStickerCatalog.ExtendedAll)
        {
            var node = new StickerNode(
                NodeId.New(),
                def.TitleAr,
                new RectMm(0, 0, def.DefaultWidthMm, def.DefaultHeightMm),
                def.Id,
                def.Fields.ToImmutableDictionary(f => f.Key, f => f.DefaultValue),
                def.DefaultPalette);

            string rawXml = ParametricStickerCatalog.BuildSvgXml(node);
            string outlined = SvgArabicTextOutliner.OutlineTextElements(rawXml, fontRegistry, shaper);

            Assert.DoesNotContain("<text", outlined, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("<path", outlined, StringComparison.OrdinalIgnoreCase);

            SKPicture? picture = store.GetOrBuildSvgPicture(rawXml);
            Assert.NotNull(picture);
            Assert.True(picture!.CullRect.Width > 0 && picture.CullRect.Height > 0);
        }
    }

    [Theory]
    [InlineData("fill:url(file:///external.png)")]
    [InlineData("fill:url( https://invalid.example/image.png )")]
    [InlineData("fill:url(//invalid.example/image.png)")]
    public void Sanitizer_RemovesExternalCssReferencesBeforeProjectAssetsAreParsed(string style)
    {
        string svg = $"<svg xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"10\" height=\"10\" style=\"{style}\" /></svg>";
        string safe = SvgSanitizer.Sanitize(svg);
        Assert.DoesNotContain("style=", safe);
        Assert.DoesNotContain("url(", safe);
    }

    [Fact]
    public void Sanitizer_RemovesStylesheetImportsAndProcessingInstructionsButKeepsInternalPaint()
    {
        string svg = "<?xml-stylesheet href=\"file:///external.css\"?><svg xmlns=\"http://www.w3.org/2000/svg\"><style>@import 'https://invalid.example/style.css';</style><rect fill=\"url(#local)\" width=\"10\" height=\"10\" /></svg>";
        string safe = SvgSanitizer.Sanitize(svg);
        Assert.DoesNotContain("xml-stylesheet", safe);
        Assert.DoesNotContain("@import", safe);
        Assert.Contains("url(#local)", safe);
    }

    [Fact]
    public void Sanitizer_RemovesSmilAnimationsAndXmlBase()
    {
        string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" xml:base=\"https://invalid.example/\" xml:space=\"preserve\" xml:lang=\"ar\"><rect width=\"10\" height=\"10\"><animate attributeName=\"width\" to=\"50\" dur=\"1s\" /><set attributeName=\"height\" to=\"50\" /></rect></svg>";
        string safe = SvgSanitizer.Sanitize(svg);
        Assert.DoesNotContain("<animate", safe, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<set", safe, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("xml:base", safe, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("xml:space=\"preserve\"", safe, StringComparison.Ordinal);
        Assert.Contains("xml:lang=\"ar\"", safe, StringComparison.Ordinal);
    }

    [Fact]
    public void VisualRuns_ClassifyHebrewSeparatelyFromArabic()
    {
        List<HarfBuzzArabicShaper.TextRun> hebrewRuns = HarfBuzzArabicShaper.SplitAndOrderVisualRuns("שלום", baseIsRtl: true);
        Assert.NotEmpty(hebrewRuns);
        Assert.All(hebrewRuns, run =>
        {
            Assert.True(run.IsHebrew);
            Assert.False(run.IsArabic);
        });

        List<HarfBuzzArabicShaper.TextRun> arabicRuns = HarfBuzzArabicShaper.SplitAndOrderVisualRuns("مرحبا", baseIsRtl: true);
        Assert.All(arabicRuns, run =>
        {
            Assert.True(run.IsArabic);
            Assert.False(run.IsHebrew);
        });
    }

    [Fact]
    public void SvgArabicTextOutliner_FitsLongArabicTextWithinDataMaxWidth()
    {
        using var fontRegistry = new FontRegistry();
        var shaper = new HarfBuzzArabicShaper(fontRegistry);
        using var store = new AssetStore(fontRegistry, shaper);

        var longFields = ImmutableDictionary<string, string>.Empty
            .Add("company", "مختبر التصوير الرقمي والطباعة المعمارية الفائقة الدقة والختم المعتمد")
            .Add("subtitle", "قسم الوثائق والمعاملات الرسمية والتصديق الفوري")
            .Add("badge", "نسخة أصلية معتمدة");

        var node = new StickerNode(
            NodeId.New(),
            "ختم طويل",
            new RectMm(0, 0, 55, 55),
            "commercial-seal",
            longFields,
            ParametricStickerCatalog.CommercialSeal.DefaultPalette,
            FontFamily: "Cairo");

        string rawXml = ParametricStickerCatalog.BuildSvgXml(node);
        string safeXml = SvgSanitizer.Sanitize(rawXml);
        string outlined = SvgArabicTextOutliner.OutlineTextElements(safeXml, fontRegistry, shaper);

        Assert.DoesNotContain("<text", outlined, StringComparison.OrdinalIgnoreCase);

        var doc = System.Xml.Linq.XDocument.Parse(outlined);
        var pathElements = doc.Descendants()
            .Where(e => e.Name.LocalName == "path")
            .ToList();
        Assert.Equal(3, pathElements.Count);

        foreach (System.Xml.Linq.XElement pathEl in pathElements)
        {
            string? d = pathEl.Attribute("d")?.Value;
            Assert.False(string.IsNullOrWhiteSpace(d));
            using SKPath parsedPath = SKPath.ParseSvgPathData(d!);
            Assert.NotNull(parsedPath);
            Assert.True(parsedPath!.GetTightBounds(out SKRect tight));
            Assert.True(tight.Width <= 126.0f, $"Expected fitted path width <= 126 viewBox units, got {tight.Width}.");
        }

        SKPicture? pic = store.GetOrBuildSvgPicture(rawXml);
        Assert.NotNull(pic);
    }
}
