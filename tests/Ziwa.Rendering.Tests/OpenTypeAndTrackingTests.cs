using SkiaSharp;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Export;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Tests;

public sealed class OpenTypeAndTrackingTests : IDisposable
{
    private const string Family = "IBM Plex Sans Arabic";
    private readonly FontRegistry _fonts = new();
    private readonly AssetStore _store = new();
    private readonly HarfBuzzArabicShaper _shaper;
    private readonly SceneRenderer _renderer;

    public OpenTypeAndTrackingTests()
    {
        _shaper = new HarfBuzzArabicShaper(_fonts);
        _renderer = new SceneRenderer(_store, _shaper, new TextOnCurveRenderer(_fonts, _shaper));
    }

    public void Dispose()
    {
        _renderer.Dispose();
        _fonts.Dispose();
        _store.Dispose();
    }

    private ShapedLineResult Shape(string value, double tracking = 0, OpenTypeFeatures features = default) =>
        _shaper.ShapeLine(value, Family, 400, 5, TextDirectionMode.AutoRtl, tracking, features);

    [Fact]
    public void VisualRunsRetainUtf16SourceClustersAndDirection()
    {
        var glyphs = Shape("بَAB𝄞بُ").Glyphs;
        Assert.Equal([6, 2, 3, 4, 0], glyphs.Select(g => g.SourceIndex).Distinct().ToArray());
        Assert.All(glyphs, g => Assert.Equal(g.SourceIndex is 0 or 6, g.IsRightToLeft));
        Assert.Equal(5, glyphs.Select(g => g.Cluster).Distinct().Count());
        Assert.All(glyphs.GroupBy(g => g.Cluster), group => Assert.Single(group.Select(g => g.SourceIndex).Distinct()));
    }

    [Theory]
    [InlineData("زِيْوَا")]
    [InlineData("ب\u200Dت")]
    [InlineData("لا")]
    [InlineData("a\u0301")]
    [InlineData("X")]
    public void TrackingDoesNotSplitArabicOrLeaveTrailingSpace(string text)
    {
        var plain = Shape(text);
        foreach (double tracking in new[] { -0.1, 0.3 })
        {
            var tracked = Shape(text, tracking);
            Assert.Equal(plain.Glyphs.ToArray(), tracked.Glyphs.ToArray());
            Assert.Equal(plain.TotalAdvanceMm, tracked.TotalAdvanceMm);
        }
    }

    [Theory]
    [InlineData("a\u0301bc", 2)]
    [InlineData("زيوا ١٢", 3)]
    [InlineData("بَتAB", 2)]
    [InlineData("بَت ثَج", 2)]
    public void TrackingAddsOneGapPerEligibleBoundary(string value, int gaps)
    {
        var plain = Shape(value);
        var tracked = Shape(value, 0.2);
        Assert.Equal(plain.TotalAdvanceMm + gaps, tracked.TotalAdvanceMm, 4);
        Assert.Equal(tracked.TotalAdvanceMm, tracked.Glyphs.Sum(g => g.AdvanceMm), 4);
        Assert.Equal(plain.Glyphs.Last(g => g.AdvanceMm > 0).AdvanceMm, tracked.Glyphs.Last(g => g.AdvanceMm > 0).AdvanceMm);
        foreach (var cluster in plain.Glyphs.GroupBy(g => g.Cluster))
        {
            var offsets = tracked.Glyphs.Where(g => g.Cluster == cluster.Key).Zip(cluster, (a, b) => a.XMm - b.XMm).ToArray();
            Assert.All(offsets, x => Assert.Equal(offsets[0], x, 4));
        }
    }

    [Fact]
    public void DiscoveryUsesResolvedFaceAndFiltersMandatorySubstitutions()
    {
        var tags = _renderer.GetSupportedOpenTypeFeatures(Family, 400);
        Assert.Equal(["dlig", "calt", "ss01", "ss02", "ss03", "ss04", "ss05", "ss06"], tags);
        Assert.Same(tags, _renderer.GetSupportedOpenTypeFeatures(Family, 400));
        Assert.Equal(["dlig"], _renderer.GetSupportedOpenTypeFeatures("Cairo", 400));
    }

    [Theory]
    [InlineData("الله", "dlig", true)]
    [InlineData("زج", "calt", false)]
    [InlineData("a", "ss01", true)]
    [InlineData("السلام عليكم", "ss06", true)]
    public void HarfBuzzOverridesChangeGlyphsAndDoNotPolluteCache(string text, string tag, bool enabled)
    {
        var before = Shape(text);
        var options = default(OpenTypeFeatures).WithEnabled(tag, enabled);
        var after = Shape(text, features: options);
        Assert.False(before.Glyphs.Select(g => g.GlyphId).SequenceEqual(after.Glyphs.Select(g => g.GlyphId)));
        Assert.Same(before, Shape(text));
        Assert.Same(after, Shape(text, features: options));
    }

    [Theory]
    [InlineData(false, TextCurveKind.None)]
    [InlineData(true, TextCurveKind.None)]
    [InlineData(false, TextCurveKind.ArcUp)]
    public void TrackingAndSubstitutionsReachPreviewAndExport(bool wrap, TextCurveKind curve)
    {
        var node = new TextNode(NodeId.New(), "Title", new RectMm(2, 2, 68, 40), "الله ab", Family, 20, 400,
            ColorRgba.Black, TextAlignmentKind.Center, Curve: curve == TextCurveKind.None ? null : new TextCurveSpec(curve),
            WrapToFrame: wrap);
        var feature = node with { OpenTypeFeatures = new OpenTypeFeatures(DiscretionaryLigatures: true) };
        var tracked = feature with { LetterSpacingEm = 0.15 };
        var page = new PageModel(PageId.New(), "Print", 76.2, 50.8, 0, 0, new SolidBackground(ColorRgba.White), [tracked]);
        byte[] Preview(TextNode sample)
        {
            using var bitmap = new SKBitmap(900, 600, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(bitmap);
            _renderer.RenderPage(canvas, page with { Nodes = [sample] }, new RenderOptions(300, RenderQualityMode.InteractivePreview));
            return bitmap.Bytes;
        }

        byte[] regular = Preview(node);
        byte[] styled = Preview(feature);
        byte[] spaced = Preview(tracked);
        Assert.False(regular.AsSpan().SequenceEqual(styled));
        Assert.False(styled.AsSpan().SequenceEqual(spaced));
        using var exported = SKBitmap.Decode(new PngJpegExporter(_renderer).ExportPageToBytes(page, 300),
            new SKImageInfo(900, 600, SKColorType.Rgba8888, SKAlphaType.Premul));
        Assert.True(spaced.AsSpan().SequenceEqual(exported.GetPixelSpan()));
    }
}
