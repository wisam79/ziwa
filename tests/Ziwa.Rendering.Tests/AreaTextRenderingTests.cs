using SkiaSharp;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Export;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Tests;

public sealed class AreaTextRenderingTests : IDisposable
{
    private readonly AssetStore _assets = new();
    private readonly FontRegistry _fonts = new();
    private readonly HarfBuzzArabicShaper _shaper;
    private readonly SceneRenderer _renderer;

    public AreaTextRenderingTests()
    {
        _shaper = new HarfBuzzArabicShaper(_fonts);
        _renderer = new SceneRenderer(_assets, _shaper, new TextOnCurveRenderer(_fonts, _shaper));
    }

    [Theory]
    [InlineData(TextAlignmentKind.Left)]
    [InlineData(TextAlignmentKind.Center)]
    [InlineData(TextAlignmentKind.Right)]
    public void ArabicParagraph_MixedContinuationKeepsParagraphDirection_AndMatches300DpiPng(TextAlignmentKind alignment)
    {
        const string first = "الْمُسْتَنَدَاتُالْمُسْتَنَدَاتُ";
        const string second = "DPI 300 زِيوا";
        TextNode node = Node(first + " " + second) with { WrapToFrame = true, Alignment = alignment };
        double width = Math.Max(Shape(node, first).TotalAdvanceMm, Shape(node, second).TotalAdvanceMm) + 0.5;
        Assert.True(Shape(node, first + " DPI").TotalAdvanceMm > width);
        node = node with { BoundsMm = node.BoundsMm with { Width = width } };
        Assert.False(_renderer.HasTextOverflow(node));

        using SKBitmap actual = Preview(node);
        var hardBreak = node with { Text = first + "\n" + second };
        using SKBitmap paragraphRtl = Preview(hardBreak with { Direction = TextDirectionMode.Rtl });
        using SKBitmap independentParagraphs = Preview(hardBreak);
        Assert.True(SamePixels(actual, paragraphRtl));
        Assert.False(SamePixels(actual, independentParagraphs)); // Auto on the second hard paragraph is LTR.

        byte[] png = new PngJpegExporter(_renderer).ExportPageToBytes(Page(node), 300);
        using SKBitmap exported = SKBitmap.Decode(png, actual.Info);
        Assert.True(SamePixels(actual, exported));
    }

    [Fact]
    public void ArabicIndicDigits_AreReadLeftToRightInAreaText_ButDoNotChooseParagraphDirection()
    {
        TextNode digits = Node("١٢٣") with { Direction = TextDirectionMode.Rtl };
        using SKBitmap area = Preview(digits with { WrapToFrame = true });
        using SKBitmap legacy = Preview(digits);
        // Legacy runs shape the whole Arabic block RTL. Reversing the source gives a visual ١,٢,٣ oracle.
        using SKBitmap logicalOrder = Preview(digits with { Text = "٣٢١" });
        Assert.True(SamePixels(area, logicalOrder));
        Assert.False(SamePixels(area, legacy));

        TextNode mixed = Node("١٢٣ DPI زِيوا") with { WrapToFrame = true };
        using SKBitmap auto = Preview(mixed);
        using SKBitmap ltr = Preview(mixed with { Direction = TextDirectionMode.Ltr });
        using SKBitmap rtl = Preview(mixed with { Direction = TextDirectionMode.Rtl });
        Assert.True(SamePixels(auto, ltr));
        Assert.False(SamePixels(auto, rtl));
    }

    [Fact]
    public void HardBreaksAndBlankLines_UsePhysicalBaselines_IncludingTrailingBlankLine()
    {
        TextNode node = Node("زِيوا\r\n\rLatin\n") with { WrapToFrame = true };
        using SKBitmap actual = Preview(node);
        using SKBitmap expected = Preview(node with { Text = "زِيوا\n\nLatin\n", WrapToFrame = false });
        using SKBitmap noBlank = Preview(node with { Text = "زِيوا\nLatin" });
        Assert.True(SamePixels(expected, actual));
        Assert.False(SamePixels(noBlank, actual));

        ShapedLineResult font = Shape(node, string.Empty);
        double step = DomainMath.PtToMm(node.FontSizePt) * node.LineHeight;
        double fourLines = font.AscentMm + font.DescentMm + (3 * step);
        Assert.False(_renderer.HasTextOverflow(node with { BoundsMm = node.BoundsMm with { Height = fourLines + 0.01 } }));
        Assert.True(_renderer.HasTextOverflow(node with { BoundsMm = node.BoundsMm with { Height = fourLines - 0.01 } }));
        Assert.True(_renderer.HasTextOverflow(node with { Text = "\n\n\n", BoundsMm = node.BoundsMm with { Height = fourLines - 0.01 } }));
        Assert.False(_renderer.HasTextOverflow(node with { Text = string.Empty, BoundsMm = new RectMm(0, 0, 1, 1) }));
    }

    [Fact]
    public void SingleLineFit_UsesShapedAdvancesIncludingMarksLigaturesAndLetterSpacing()
    {
        TextNode node = Node("لا زِيوا 300") with { WrapToFrame = true, LetterSpacingEm = 0.1 };
        ShapedLineResult shaped = Shape(node, node.Text);
        Assert.Contains(shaped.Glyphs, g => g.AdvanceMm == 0);
        var oneLine = new RectMm(0, 0, shaped.TotalAdvanceMm + 0.01, shaped.AscentMm + shaped.DescentMm + 0.01);
        Assert.False(_renderer.HasTextOverflow(node with { BoundsMm = oneLine }));
        Assert.True(_renderer.HasTextOverflow(node with { BoundsMm = oneLine with { Width = shaped.TotalAdvanceMm - 0.01 } }));
        Assert.True(_renderer.HasTextOverflow(node with { BoundsMm = oneLine, LetterSpacingEm = 0.3 }));
    }

    [Theory]
    [InlineData("\u00A0")]
    [InlineData("\u202F")]
    public void OverwideNonBreakingToken_IsNotSplitAcrossAvailableLines(string noBreak)
    {
        TextNode node = Node("Wide Wide") with { WrapToFrame = true };
        node = node with { BoundsMm = node.BoundsMm with { Width = Shape(node, "Wide").TotalAdvanceMm + 0.2 } };
        Assert.False(_renderer.HasTextOverflow(node));
        using SKBitmap wrapped = Preview(node);
        using SKBitmap twoLines = Preview(node with { Text = "Wide\nWide" });
        Assert.True(SamePixels(wrapped, twoLines));

        TextNode indivisible = node with { Text = "Wide" + noBreak + "Wide" };
        Assert.True(_renderer.HasTextOverflow(indivisible));
        using SKBitmap overflowing = Preview(indivisible);
        Assert.True(InkBounds(overflowing).Bottom < InkBounds(wrapped).Bottom);
    }

    [Fact]
    public void AreaClipsInkPillOutlineAndBlurredShadow_FreeTextStillPaintsBeyondBounds()
    {
        // At 300 DPI this frame lies exactly on pixel boundaries, away from any page clip.
        TextNode free = Node("WIDETOKEN\nWIDETOKEN") with
        {
            Alignment = TextAlignmentKind.Left,
            BoundsMm = new RectMm(12.7, 12.7, 12.7, 6.35),
            Effects = new TextEffectSpec(Outline: new StrokeSpec(new ColorRgba(0, 0, 180), 0.7),
                PillBackgroundColor: new ColorRgba(240, 200, 80), PillPaddingMm: 2, PillCornerRadiusMm: 0,
                Shadow: new ShadowSpec(new ColorRgba(190, 0, 50), 1.5, 4, 1.2)),
        };
        Assert.False(free.WrapToFrame);
        Assert.False(_renderer.HasTextOverflow(free));
        using SKBitmap legacy = Preview(free);
        SKRectI oldInk = InkBounds(legacy);
        Assert.True(oldInk.Left < 150 && oldInk.Top < 150 && oldInk.Right > 300 && oldInk.Bottom > 225);

        TextNode area = free with { WrapToFrame = true };
        Assert.True(_renderer.HasTextOverflow(area));
        using SKBitmap clipped = Preview(area);
        Assert.Equal(new SKRectI(150, 150, 300, 225), InkBounds(clipped));
        // Text itself is still drawn inside the pill, not replaced by an empty clipped background.
        Assert.Contains(SKColors.Black, clipped.Pixels);
    }

    [Fact]
    public void ActiveCurveIgnoresWrapFlag_ForBothPixelsAndPreflight()
    {
        TextNode curve = Node("زِيوا 300 DPI") with { Curve = new TextCurveSpec(TextCurveKind.ArcUp) };
        using SKBitmap legacy = Preview(curve);
        using SKBitmap enabled = Preview(curve with { WrapToFrame = true });
        Assert.False(InkBounds(legacy).IsEmpty);
        Assert.True(SamePixels(legacy, enabled));
        Assert.False(_renderer.HasTextOverflow(curve with { WrapToFrame = true, BoundsMm = new RectMm(0, 0, 1, 1) }));
    }

    [Fact]
    public void LongParagraph_FitsAtMeasuredWidth_WithoutArbitraryWordLimit()
    {
        TextNode node = Node(string.Join(' ', Enumerable.Repeat("AV", 4096))) with { WrapToFrame = true };
        ShapedLineResult oneLine = Shape(node, node.Text);
        var bounds = new RectMm(0, 0, oneLine.TotalAdvanceMm, oneLine.AscentMm + oneLine.DescentMm + 0.01);
        Assert.False(_renderer.HasTextOverflow(node with { BoundsMm = bounds }));
        Assert.True(_renderer.HasTextOverflow(node with { BoundsMm = bounds with { Width = bounds.Width - 2 } }));
    }

    [Fact]
    public void ItalicUnderlineStrikethroughAndParagraphSpacing_RenderAndMeasureWith300DpiParity()
    {
        TextNode baseNode = Node("السطر الأول\nالسطر الثاني") with { WrapToFrame = true };
        using SKBitmap plain = Preview(baseNode);

        TextNode styled = baseNode with
        {
            IsItalic = true,
            IsUnderline = true,
            IsStrikethrough = true,
            ParagraphSpacingPt = 12.0,
        };
        using SKBitmap styledPreview = Preview(styled);
        Assert.False(SamePixels(plain, styledPreview));

        byte[] png = new PngJpegExporter(_renderer).ExportPageToBytes(Page(styled), 300);
        using SKBitmap exported = SKBitmap.Decode(png, styledPreview.Info);
        Assert.True(SamePixels(styledPreview, exported));

        MeasuredTextMetrics baseMetrics = _renderer.MeasureTextMetrics(baseNode);
        MeasuredTextMetrics styledMetrics = _renderer.MeasureTextMetrics(styled);
        double expectedGapMm = DomainMath.PtToMm(12.0);
        Assert.InRange(styledMetrics.TightHeightMm - baseMetrics.TightHeightMm, expectedGapMm - 0.1, expectedGapMm + 0.1);
        Assert.Equal(2, styledMetrics.VisualLines.Length);

        // Curved italic + underline/strikethrough also render cleanly without throwing or disappearing
        TextNode curved = Node("ختم مائل") with
        {
            Curve = new TextCurveSpec(TextCurveKind.ArcUp, 0.7),
            IsItalic = true,
            IsUnderline = true,
        };
        using SKBitmap curvedImg = Preview(curved);
        Assert.False(InkBounds(curvedImg).IsEmpty);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RichParagraphs_MoveOnlySecondColorAndMatch300DpiExport(bool wrap)
    {
        const string first = "زِيوا 300";
        const string second = "Ziwa طباعة";
        const string text = first + "\r\n" + second;
        TextNode node = Node(text) with
        {
            FontFamily = "Cairo",
            Alignment = TextAlignmentKind.Right,
            WrapToFrame = wrap,
            StyleRuns =
            [
                new TextStyleRun(0, first.Length, FontWeight: 500, Color: new ColorRgba(255, 0, 0, 255)),
                new TextStyleRun(first.Length + 2, second.Length, FontWeight: 800, Color: new ColorRgba(0, 0, 255, 255)),
            ],
        };
        TextNode spaced = node with { ParagraphSpacingPt = 12 };
        using SKBitmap compact = Preview(node);
        using SKBitmap preview = Preview(spaced);
        Assert.Equal(FirstRow(compact, SKColors.Red), FirstRow(preview, SKColors.Red));
        // 12 points at 300 DPI = 50 pixels. The CRLF must not shift the second style range.
        Assert.InRange(FirstRow(preview, SKColors.Blue) - FirstRow(compact, SKColors.Blue), 49, 51);
        Assert.DoesNotContain(SKColors.Black, preview.Pixels);
        Assert.Equal([first, second], _renderer.MeasureTextMetrics(spaced).VisualLines.ToArray());

        byte[] png = new PngJpegExporter(_renderer).ExportPageToBytes(Page(spaced), 300);
        using SKBitmap exported = SKBitmap.Decode(png, preview.Info);
        Assert.True(SamePixels(preview, exported));

        static int FirstRow(SKBitmap bitmap, SKColor color)
        {
            int index = Array.IndexOf(bitmap.Pixels, color);
            Assert.True(index >= 0, $"Missing styled glyph color {color}");
            return index / bitmap.Width;
        }
    }

    [Theory]
    [InlineData("italic")]
    [InlineData("strike")]
    [InlineData("underline")]
    [InlineData("weight")]
    [InlineData("family")]
    [InlineData("size")]
    public void InlineFormats_ChangeInkAndMatchExport(string format)
    {
        var run = new TextStyleRun(0, 4, Color: ColorRgba.Black);
        var node = Node("زيوا Studio") with { StyleRuns = [run] };
        var styled = node with
        {
            StyleRuns = [format switch
            {
                "italic" => run with { IsItalic = true },
                "strike" => run with { IsStrikethrough = true },
                "underline" => run with { IsUnderline = true },
                "weight" => run with { FontWeight = 700 },
                "family" => run with { FontFamily = "Cairo" },
                _ => run with { FontSizePt = 24 },
            }],
        };
        using var before = Preview(node);
        using var after = Preview(styled);
        Assert.False(SamePixels(before, after));
        using var exported = SKBitmap.Decode(new PngJpegExporter(_renderer).ExportPageToBytes(Page(styled), 300), after.Info);
        Assert.True(SamePixels(after, exported));
    }

    [Fact]
    public void RichParagraphSpacing_OnlyCountsExplicitBreaksAndDrivesFrameOverflow()
    {
        const string text = "طباعة Ziwa طباعة Ziwa طباعة Ziwa\r\n\nA𝄞B\n";
        TextNode node = Node(text) with
        {
            BoundsMm = new RectMm(0, 0, 28, 200),
            WrapToFrame = true,
            StyleRuns = [new TextStyleRun(0, text.Length, FontWeight: 700)],
        };
        MeasuredTextMetrics compact = _renderer.MeasureTextMetrics(node);
        Assert.True(compact.VisualLines.Length > 4);
        Assert.Equal(["", "A𝄞B", ""], compact.VisualLines.TakeLast(3).ToArray());
        node = node with { BoundsMm = node.BoundsMm with { Height = compact.TightHeightMm + 1 } };
        Assert.False(_renderer.HasTextOverflow(node));

        TextNode spaced = node with { ParagraphSpacingPt = 8 };
        MeasuredTextMetrics metrics = _renderer.MeasureTextMetrics(spaced);
        Assert.Equal(compact.VisualLines.ToArray(), metrics.VisualLines.ToArray());
        Assert.Equal(compact.TightWidthMm, metrics.TightWidthMm);
        Assert.Equal(DomainMath.PtToMm(3 * 8), metrics.TightHeightMm - compact.TightHeightMm, 3);
        Assert.True(metrics.HasOverflow);
        Assert.True(_renderer.HasTextOverflow(spaced));
        Assert.False(_renderer.HasTextOverflow(spaced with { WrapToFrame = false }));
    }

    private ShapedLineResult Shape(TextNode node, string text) => _shaper.ShapeLine(text, node.FontFamily,
        node.FontWeight, DomainMath.PtToMm(node.FontSizePt), node.Direction, node.LetterSpacingEm);

    private static TextNode Node(string text) => new(NodeId.New(), "Text", new RectMm(6, 6, 55, 36),
        text, "IBM Plex Sans Arabic", 12, 400, ColorRgba.Black, TextAlignmentKind.Center);

    private static PageModel Page(TextNode node) => new(PageId.New(), "Print", 76.2, 50.8, 0, 0,
        new SolidBackground(ColorRgba.White), [node]);

    private SKBitmap Preview(TextNode node)
    {
        const double dpi = 300;
        PageModel page = Page(node);
        var info = new SKImageInfo(DomainMath.MmToPixelsRounded(page.WidthMm, dpi), DomainMath.MmToPixelsRounded(page.HeightMm, dpi),
            SKColorType.Rgba8888, SKAlphaType.Premul);
        var bitmap = new SKBitmap(info);
        using var canvas = new SKCanvas(bitmap);
        canvas.Scale((float)DomainMath.PixelsPerMm(dpi));
        _renderer.RenderPage(canvas, page, new RenderOptions(dpi, RenderQualityMode.InteractivePreview, IsPreScaledToMillimeters: true));
        return bitmap;
    }

    private static bool SamePixels(SKBitmap a, SKBitmap b) => a.GetPixelSpan().SequenceEqual(b.GetPixelSpan());

    private static SKRectI InkBounds(SKBitmap bitmap)
    {
        int left = bitmap.Width, top = bitmap.Height, right = 0, bottom = 0;
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                if (bitmap.GetPixel(x, y) != SKColors.White)
                {
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x + 1);
                    bottom = Math.Max(bottom, y + 1);
                }
            }
        }

        return right > left ? new SKRectI(left, top, right, bottom) : SKRectI.Empty;
    }

    public void Dispose()
    {
        _fonts.Dispose();
        _assets.Dispose();
    }
}
