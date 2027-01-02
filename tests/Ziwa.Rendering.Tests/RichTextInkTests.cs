using SkiaSharp;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Tests;

public sealed class RichTextInkTests : IDisposable
{
    private readonly FontRegistry _fonts = new();
    private readonly AssetStore _assets = new();
    private readonly SceneRenderer _renderer;

    public RichTextInkTests() => _renderer = new SceneRenderer(_assets, new HarfBuzzArabicShaper(_fonts));

    [Fact]
    public void SyntheticItalic_ReservesShearedInkAtRightEdgeAndReportsOversizeGlyph()
    {
        TextNode node = Sample("T") with { IsItalic = true };
        double upright = Width(node with { IsItalic = false });
        double italic = Width(node);
        Assert.True(italic > upright);
        Assert.True(_renderer.HasTextOverflow(node with { WrapToFrame = true, BoundsMm = node.BoundsMm with { Width = upright } }));
        using var free = Render(node);
        using var framed = Render(node with { WrapToFrame = true });
        Assert.True(free.GetPixelSpan().SequenceEqual(framed.GetPixelSpan()));
        Assert.Contains(SKColors.Black, framed.Pixels);
    }

    [Fact]
    public void SyntheticDecorations_SkipTrailingWhitespaceAndOutlineBothRules()
    {
        TextNode node = Sample("I    I") with
        {
            IsItalic = true,
            IsUnderline = true,
            IsStrikethrough = true,
            Effects = new TextEffectSpec(Outline: new StrokeSpec(new ColorRgba(255, 0, 0), 0.25)),
        };
        using var decorated = Render(node);
        using var padded = Render(node with { Text = node.Text + "    " });
        Assert.True(decorated.GetPixelSpan().SequenceEqual(padded.GetPixelSpan()));
        int center = DomainMath.MmToPixelsRounded(node.BoundsMm.Right - Width(node) / 2, 300);
        var colors = Enumerable.Range(0, decorated.Height).Select(y => decorated.GetPixel(center, y)).ToArray();
        Assert.True(colors.Count(c => c == SKColors.Red) >= 4);
        Assert.True(colors.Count(c => c == SKColors.Black) >= 4);
    }

    [Fact]
    public void SyntheticUnderline_LeavesClearanceAroundTheDescender()
    {
        TextNode node = Sample("I    g    I") with { IsItalic = true, IsUnderline = true };
        using var decorated = Render(node);
        // The longest horizontal stroke is the underline. It must have white space
        // around the descender even though the descender itself crosses the rule.
        var rows = decorated.Pixels.Chunk(decorated.Width);
        SKColor[] row = rows.MaxBy(r => r.Count(c => c == SKColors.Black))!;
        int start = Array.IndexOf(row, SKColors.Black);
        int end = Array.LastIndexOf(row, SKColors.Black);
        Assert.True(end - start > 200);
        Assert.Contains(SKColors.White, row[start..end]);
    }

    [Theory]
    [InlineData("بَت ثَج", 2)]
    [InlineData("بَتAB", 2)]
    [InlineData("زيوا ١٢", 3)]
    [InlineData("a\u0301bc", 2)]
    public void Tracking_PreservesGapsAcrossScriptAndFormattingBoundaries(string text, int gaps)
    {
        var node = Sample(text) with
        {
            StyleRuns = [new TextStyleRun(0, 2, Color: new ColorRgba(255, 0, 0), HighlightColor: new ColorRgba(255, 255, 0))],
        };
        var tracked = node with { LetterSpacingEm = 0.1 };
        Assert.Equal(Width(node) + DomainMath.PtToMm(gaps * node.FontSizePt * 0.1), Width(tracked), 3);
        using var rendered = Render(tracked);
        Assert.Contains(SKColors.Red, rendered.Pixels);
        Assert.Contains(SKColors.Yellow, rendered.Pixels);
        Assert.Contains(SKColors.Black, rendered.Pixels);
    }

    [Theory]
    [InlineData(0.2)]
    [InlineData(-0.05)]
    public void Tracking_LeavesArabicJoinsUnchangedButSpacesLatinAndDigits(double tracking)
    {
        TextNode arabic = Sample("سَــلام") with
        {
            StyleRuns = [new TextStyleRun(0, 2, Color: new ColorRgba(255, 0, 0)), new TextStyleRun(2, 2, IsItalic: true)],
        };
        using var baseline = Render(arabic);
        using var tracked = Render(arabic with { LetterSpacingEm = tracking });
        Assert.Contains(SKColors.Red, tracked.Pixels);
        Assert.Contains(SKColors.Black, tracked.Pixels);
        Assert.True(baseline.GetPixelSpan().SequenceEqual(tracked.GetPixelSpan()));
        foreach (string text in new[] { "A", "HI", "١٢٣", "HI   " })
        {
            TextNode node = Sample(text);
            double expected = Width(node) + DomainMath.PtToMm((text.TrimEnd().Length - 1) * tracking * node.FontSizePt);
            var spaced = node with { LetterSpacingEm = tracking };
            Assert.Equal(expected, Width(spaced), 3);
            spaced = spaced with { WrapToFrame = true, BoundsMm = node.BoundsMm with { Width = expected + 0.01 } };
            Assert.Single(_renderer.MeasureTextMetrics(spaced).VisualLines);
            Assert.False(_renderer.HasTextOverflow(spaced));
        }
    }

    private double Width(TextNode node) => _renderer.MeasureTextMetrics(node).TightWidthMm;

    private static TextNode Sample(string text) => new(NodeId.New(), "Rich", new RectMm(6.35, 6.35, 63.5, 31.75),
        text, "Cairo", 32, 400, ColorRgba.Black, StyleRuns: [new TextStyleRun(0, text.Length, FontWeight: 400)]);

    private SKBitmap Render(TextNode node)
    {
        var page = new PageModel(PageId.New(), "Print", 76.2, 44.45, 0, 0, new SolidBackground(ColorRgba.White), [node]);
        var bitmap = new SKBitmap(900, 525);
        using var canvas = new SKCanvas(bitmap);
        _renderer.RenderPage(canvas, page, new RenderOptions(300, RenderQualityMode.PrintFullResolution));
        return bitmap;
    }

    public void Dispose()
    {
        _renderer.Dispose();
        _assets.Dispose();
        _fonts.Dispose();
    }
}
