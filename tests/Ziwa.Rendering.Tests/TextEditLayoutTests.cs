using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;
using Ziwa.Rendering.Typography;

namespace Ziwa.Rendering.Tests;

public sealed class TextEditLayoutTests : IDisposable
{
    private readonly AssetStore _assets = new();
    private readonly FontRegistry _fonts = new();
    private readonly SceneRenderer _renderer;

    public TextEditLayoutTests()
    {
        var shaper = new HarfBuzzArabicShaper(_fonts);
        _renderer = new SceneRenderer(_assets, shaper, new TextOnCurveRenderer(_fonts, shaper));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PointText_UsesActualAdvancesAndOffset_BeforeRotationAndBeyondFrame(bool rich)
    {
        TextNode node = Node("WiiW", rich) with
        {
            RotationDeg = 73,
            Alignment = TextAlignmentKind.Center,
            LetterSpacingEm = 0.08,
            BoundsMm = new RectMm(70, 31, 6, 4),
        };
        MeasuredTextMetrics metrics = _renderer.MeasureTextMetrics(node);
        TextEditLayout layout = _renderer.GetTextEditLayout(node);
        Assert.Same(layout, _renderer.GetTextEditLayout(node));
        RectMm all = Assert.Single(layout.Selection(0, node.Text.Length));
        Assert.Equal(metrics.TightWidthMm, all.Width, 4);
        Assert.Equal(metrics.TightHeightMm, all.Height, 4);
        Assert.Equal(node.BoundsMm.CenterX, all.CenterX, 4);
        Assert.Equal(node.BoundsMm.Y, all.Y, 4);
        Assert.True(all.X < node.BoundsMm.X);
        Assert.True(layout.Contains(all.X + 0.01, all.CenterY));
        Assert.False(layout.Contains(all.X - 1, all.CenterY));
        Assert.Equal(all.X, layout.Caret(0).X, 4);
        Assert.Equal(all.Right, layout.Caret(node.Text.Length).X, 4);
        Assert.True(Assert.Single(layout.Selection(0, 1)).Width > Assert.Single(layout.Selection(1, 1)).Width);
        for (int i = 0; i <= node.Text.Length; i++)
        {
            Assert.Equal(i, HitCaret(layout, i));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Bidi_SelectionDoesNotFillVisuallyUnselectedArabic(bool rich)
    {
        TextNode node = Node("ABسلمCD", rich);
        TextEditLayout layout = _renderer.GetTextEditLayout(node);
        RectMm arabic = Assert.Single(layout.Selection(2, 3));
        RectMm seen = Assert.Single(layout.Selection(2, 1));
        Assert.Equal(arabic.Right, seen.Right, 4);
        Assert.Equal(2, layout.HitTest(seen.Right - 0.01, seen.CenterY));
        Assert.Equal(3, layout.HitTest(seen.X + 0.01, seen.CenterY));
        IReadOnlyList<RectMm> mixed = layout.Selection(1, 2);
        Assert.Equal(2, mixed.Count);
        Assert.True(mixed[0].Right < mixed[1].X);
        Assert.Equal(seen, mixed[1]);
    }

    [Theory]
    [InlineData(false, "ABسلم")]
    [InlineData(true, "ABسلم")]
    [InlineData(false, "سلمAB")]
    [InlineData(true, "سلمAB")]
    public void OppositeDirectionAtEnd_TerminalCaretIsNotThePreviousRunsTrailingEdge(bool rich, string text)
    {
        TextEditLayout layout = _renderer.GetTextEditLayout(Node(text, rich));
        for (int i = 0; i <= text.Length; i++)
        {
            Assert.Equal(i, HitCaret(layout, i));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Arabic_CombiningMarkAndLigature_HaveOnlyGraphemeStops(bool rich)
    {
        TextNode node = Node("لَا", rich) with { Alignment = TextAlignmentKind.Right };
        TextEditLayout layout = _renderer.GetTextEditLayout(node);
        RectMm first = layout.Caret(0);
        Assert.Equal(node.BoundsMm.Right, first.X, 4);
        Assert.Equal(first, layout.Caret(1));
        Assert.True(first.X > layout.Caret(2).X);
        Assert.True(layout.Caret(2).X > layout.Caret(3).X);
        Assert.Equal(2, HitCaret(layout, 2));
        Assert.Equal(3, HitCaret(layout, 3));
        Assert.Equal(Assert.Single(layout.Selection(0, 2)), Assert.Single(layout.Selection(1, 1)));
        Assert.Equal(_renderer.MeasureTextMetrics(node).TightWidthMm, first.X - layout.Caret(3).X, 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SurrogatesAndCombiningMarks_AreAtomicAndDoNotShiftSubsequentIndices(bool rich)
    {
        TextNode node = Node("A\u0301\U0001F600B", rich) with { Direction = TextDirectionMode.Ltr };
        TextEditLayout layout = _renderer.GetTextEditLayout(node);
        Assert.Equal(layout.Caret(0), layout.Caret(1));
        Assert.Equal(layout.Caret(2), layout.Caret(3));
        RectMm all = Assert.Single(layout.Selection(0, node.Text.Length));
        for (int i = 0; i < 100; i++)
        {
            Assert.Contains(layout.HitTest(all.X + all.Width * i / 100, all.CenterY), new[] { 0, 2, 4, 5 });
        }
        Assert.Equal(4, HitCaret(layout, 4));
        Assert.Equal(all.Right, Assert.Single(layout.Selection(4, 1)).Right, 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EmojiSequence_IsASingleStopEvenAcrossFontAndStyleBoundaries(bool rich)
    {
        const string emoji = "\U0001F469\u200D\U0001F4BB";
        TextNode node = Node(emoji + "x\r\ny", rich) with
        {
            Direction = TextDirectionMode.Ltr,
            StyleRuns = rich ? [new TextStyleRun(3, 2, FontSizePt: 24)] : default,
        };
        TextEditLayout layout = _renderer.GetTextEditLayout(node);
        for (int i = 1; i < emoji.Length; i++)
        {
            Assert.Equal(layout.Caret(0), layout.Caret(i));
        }
        Assert.Equal(emoji.Length, HitCaret(layout, emoji.Length));
        Assert.Equal(emoji.Length + 3, HitCaret(layout, emoji.Length + 3));
        Assert.Equal(Assert.Single(layout.Selection(0, emoji.Length)), Assert.Single(layout.Selection(3, 1)));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ExplicitCrLf_BlankAndTrailingParagraphs_PreserveOriginalIndices(bool rich, bool area)
    {
        TextNode node = Node("x\r\n\r\nx\r\n", rich) with
        {
            WrapToFrame = area,
            Alignment = TextAlignmentKind.Right,
            ParagraphSpacingPt = 8,
        };
        TextEditLayout layout = _renderer.GetTextEditLayout(node);
        Assert.Equal(layout.Caret(1), layout.Caret(2));
        Assert.Equal(3, HitCaret(layout, 3));
        Assert.Equal(5, HitCaret(layout, 5));
        Assert.Equal(8, HitCaret(layout, 8));
        Assert.Equal(node.BoundsMm.Right, layout.Caret(3).X, 4);
        Assert.True(layout.Caret(3).Y < layout.Caret(5).Y);
        Assert.True(layout.Caret(5).Y < layout.Caret(8).Y);
        Assert.Equal(3, layout.MoveVertical(0, 1));
        Assert.Equal(3, layout.MoveVertical(5, -1));
        Assert.Equal(8, layout.MoveVertical(8, 1));
        Assert.Single(layout.Selection(3, 2));
        Assert.Equal(3, layout.Selection(0, node.Text.Length).Count);
        Assert.Equal(_renderer.MeasureTextMetrics(node).TightHeightMm, layout.Caret(8).Bottom - node.BoundsMm.Y, 4);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Area_UsesTheRenderedSoftWrapsForNavigationAndRespectsClipping(bool rich)
    {
        TextNode word = Node("Wide", rich);
        double width = _renderer.MeasureTextMetrics(word).TightWidthMm + 0.3;
        TextNode node = Node("Wide Wide Wide", rich) with
        {
            BoundsMm = new RectMm(17, 12, width, 2),
            WrapToFrame = true,
        };
        Assert.Equal(3, _renderer.MeasureTextMetrics(node).VisualLines.Length);
        TextEditLayout layout = _renderer.GetTextEditLayout(node);
        Assert.Equal(6, layout.MoveVertical(1, 1));
        Assert.Equal(1, layout.MoveVertical(6, -1));
        Assert.Equal(11, layout.MoveVertical(6, 1));
        Assert.True(layout.Caret(5).Y > layout.Caret(0).Y);
        Assert.Equal(10, HitCaret(layout, 10));
        Assert.False(layout.Contains(layout.Caret(6).X, layout.Caret(6).CenterY));
        Assert.Equal(3, layout.Selection(0, node.Text.Length).Count);
    }

    [Fact]
    public void PlainArea_TrimmedSpacesAndRepeatedWords_KeepSourceOffsets()
    {
        TextNode node = Node("X\r\n  Word   Word", false) with { WrapToFrame = true };
        double width = _renderer.MeasureTextMetrics(node with { Text = "Word" }).TightWidthMm;
        node = node with { BoundsMm = node.BoundsMm with { Width = width + 0.2 } };
        TextEditLayout layout = _renderer.GetTextEditLayout(node);
        Assert.Equal(5, HitCaret(layout, 5));
        Assert.Equal(12, HitCaret(layout, 12));
        Assert.Equal(layout.Caret(3), layout.Caret(5));
        Assert.Equal(12, layout.MoveVertical(5, 1));
        Assert.Empty(layout.Selection(9, 3));
        Assert.Equal(width, Assert.Single(layout.Selection(12, 4)).Width, 4);
    }

    [Fact]
    public void RichRuns_SizeChangeAffectsActualAdvanceAndLineHeight()
    {
        TextNode node = Node("WW", true) with { StyleRuns = [new TextStyleRun(1, 1, FontSizePt: 48)] };
        TextEditLayout layout = _renderer.GetTextEditLayout(node);
        RectMm first = Assert.Single(layout.Selection(0, 1));
        RectMm second = Assert.Single(layout.Selection(1, 1));
        Assert.True(second.Width > first.Width * 2);
        Assert.Equal(second.X, layout.Caret(1).X, 4);
        Assert.Equal(_renderer.MeasureTextMetrics(node).TightHeightMm, second.Height, 4);
    }

    [Fact]
    public void EmptyNode_ProvidesAnAlignedInsertionPointWithoutFakeSelection()
    {
        TextNode node = Node(string.Empty, false) with { Alignment = TextAlignmentKind.Center };
        TextEditLayout layout = _renderer.GetTextEditLayout(node);
        RectMm caret = layout.Caret(0);
        Assert.Equal(node.BoundsMm.CenterX, caret.X, 4);
        Assert.Equal(node.BoundsMm.Y, caret.Y, 4);
        Assert.True(caret.Height > 0);
        Assert.Equal(0, layout.HitTest(-10, 1000));
        Assert.Empty(layout.Selection(0, 1));
    }

    private static int HitCaret(TextEditLayout layout, int index)
    {
        RectMm caret = layout.Caret(index);
        return layout.HitTest(caret.X, caret.CenterY);
    }

    private static TextNode Node(string text, bool rich) => new(NodeId.New(), "Edit", new RectMm(17, 12, 90, 60),
        text, "Cairo", 18, 400, ColorRgba.Black, Alignment: TextAlignmentKind.Left,
        StyleRuns: rich ? [new TextStyleRun(0, text.Length, FontWeight: 700)] : default);

    public void Dispose()
    {
        _renderer.Dispose();
        _fonts.Dispose();
        _assets.Dispose();
    }
}
