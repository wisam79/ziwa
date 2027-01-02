using Xunit;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Tests;

public sealed class TextRunEditingTests
{
    private static TextNode Node(string text, params TextStyleRun[] runs) =>
        new(NodeId.New(), "Text", new RectMm(0, 0, 50, 20), text, "Arial", 12, 400, ColorRgba.Black,
            StyleRuns: [.. runs]);

    private static ZiwaDocument Document(TextNode node) =>
        new(DocumentId.New(), 1, "Test", EditorWorkflow.Freeform,
            [new PageModel(PageId.New(), "Page", 210, 297, 0, 5, new SolidBackground(ColorRgba.White), [node])],
            0, new PrintTicketSpec(300), DateTimeOffset.UtcNow);

    private static TextNode Text(ZiwaDocument doc) => Assert.IsType<TextNode>(Assert.Single(doc.ActivePage.Nodes));

    [Fact]
    public void UpdateContent_MovesRunWithItsText_AndDoesNotCreateSpuriousEdits()
    {
        var run = new TextStyleRun(2, 3, IsItalic: true);
        var node = Node("abنصّ", run);
        var doc = Document(node);
        Assert.Same(doc, FreeformSceneOperations.UpdateTextNodeContent(doc, node.Id, node.Text));
        var changed = Text(FreeformSceneOperations.UpdateTextNodeContent(doc, node.Id, "123abنصّ"));
        Assert.Equal(run with { StartIndex = 5 }, Assert.Single(changed.StyleRuns));
    }

    [Fact]
    public void ApplyStyle_MergesOverlaps_ClampsValues_AndHonorsLocks()
    {
        var bold = new TextStyleRun(0, 4, FontWeight: 700);
        var patch = new TextStyleRun(2, int.MaxValue, "  Serif ", 1000, 20, IsItalic: true);
        var node = Node("abcd", bold);
        var locked = Document(node with { IsLocked = true });
        Assert.Same(locked, FreeformSceneOperations.ApplyTextStyleRun(locked, node.Id, patch));
        var doc = FreeformSceneOperations.ApplyTextStyleRun(Document(node), node.Id, patch);
        Assert.Collection(Text(doc).StyleRuns,
            r => Assert.Equal(bold with { Length = 2 }, r),
            r => Assert.Equal(new TextStyleRun(2, 2, "Serif", 240, 100, IsItalic: true), r));
        Assert.Same(doc, FreeformSceneOperations.ApplyTextStyleRun(doc, node.Id, patch));
    }

    [Fact]
    public void CommitDraft_TargetsOnlyCurrentTextAndRuns_IgnoresLockedAndEquivalentDrafts()
    {
        var node = Node("abc") with { FontSizePt = 20, IsUnderline = true, StyleRuns = default };
        var doc = Document(node);
        Assert.Same(doc, FreeformSceneOperations.CommitTextDraft(doc, node.Id, node.Text, []));
        Assert.Same(doc, FreeformSceneOperations.CommitTextDraft(doc, NodeId.New(), "other", default));
        var locked = Document(node with { IsLocked = true });
        Assert.Same(locked, FreeformSceneOperations.CommitTextDraft(locked, node.Id, "other", default));

        var run = new TextStyleRun(2, 2, IsItalic: true);
        var changed = FreeformSceneOperations.CommitTextDraft(doc, node.Id, "abcd", [run]);
        var current = Text(changed);
        Assert.Equal("abcd", current.Text);
        Assert.Equal(20, current.FontSizePt);
        Assert.True(current.IsUnderline);
        Assert.Equal(run, Assert.Single(current.StyleRuns));
        Assert.Same(changed, FreeformSceneOperations.CommitTextDraft(changed, node.Id, current.Text, [run with { }]));
        var cleared = FreeformSceneOperations.CommitTextDraft(changed, node.Id, current.Text, default);
        Assert.True(Text(cleared).StyleRuns.IsDefaultOrEmpty);
    }

    [Fact]
    public void Patch_UsesDocumentOrderForLegacyOverlaps_AndExplicitFalseOverridesTrue()
    {
        var first = new TextStyleRun(2, 4, FontWeight: 700, Color: ColorRgba.White, IsItalic: true);
        var second = new TextStyleRun(0, 4, FontWeight: 400, IsUnderline: true);
        var node = Node("abcdef", first, second);
        var patch = new TextStyleRun(0, 0, IsItalic: false, HighlightColor: ColorRgba.Black);
        var runs = TextRunEditing.Patch(node, 2, 2, patch);
        Assert.Collection(runs,
            r => Assert.Equal(second with { Length = 2 }, r),
            r => Assert.Equal(patch with
            {
                StartIndex = 2,
                Length = 2,
                Color = ColorRgba.White,
                FontWeight = 400,
                IsUnderline = true,
            }, r),
            r => Assert.Equal(first with { StartIndex = 4, Length = 2 }, r));
    }

    [Fact]
    public void Patch_PartialClearLeavesBothEdges_AndReapplyingCoalesces()
    {
        var original = new TextStyleRun(1, 6, FontWeight: 700, IsStrikethrough: true);
        var node = Node("01234567", original);
        var split = node with { StyleRuns = TextRunEditing.Patch(node, 3, 2, null) };
        Assert.Collection(split.StyleRuns,
            r => Assert.Equal(original with { Length = 2 }, r),
            r => Assert.Equal(original with { StartIndex = 5, Length = 2 }, r));
        Assert.Equal(original, Assert.Single(TextRunEditing.Patch(split, 3, 2, original)));
        Assert.True(TextRunEditing.Patch(split, 0, int.MaxValue, null).IsDefaultOrEmpty);
        Assert.Equal(node.StyleRuns, TextRunEditing.Patch(node, 1, 0, null));
        Assert.Equal(node.StyleRuns, TextRunEditing.Patch(node, int.MaxValue, 5, null));
    }

    [Fact]
    public void TransparentHighlight_ClearsOnlyTheHighlightWithinSelection()
    {
        var run = new TextStyleRun(0, 4, IsItalic: true, HighlightColor: ColorRgba.Black);
        var node = Node("abcd", run);
        var erase = new TextStyleRun(0, 0, HighlightColor: new ColorRgba(50, 20, 0, 0));
        node = node with { StyleRuns = TextRunEditing.Patch(node, 1, 2, erase) };
        Assert.Null(node.StyleRuns[1].HighlightColor);
        Assert.True(TextRunEditing.State(node, 0, 4, "italic"));
        Assert.True(TextRunEditing.State(node, 0, 1, "highlight"));
        Assert.False(TextRunEditing.State(node, 1, 2, "highlight"));
        Assert.Null(TextRunEditing.State(node, 0, 4, "highlight"));
    }

    [Theory]
    [InlineData("Bold")]
    [InlineData("italic")]
    [InlineData("underline")]
    [InlineData("strike")]
    public void State_CombinesBaseAndExplicitOverrides(string action)
    {
        var off = new TextStyleRun(1, 3, FontWeight: 400, IsItalic: false, IsUnderline: false, IsStrikethrough: false);
        var on = new TextStyleRun(2, 1, FontWeight: 700, IsItalic: true, IsUnderline: true, IsStrikethrough: true);
        var node = Node("abcde", off, on) with
        {
            FontWeight = 600,
            IsItalic = true,
            IsUnderline = true,
            IsStrikethrough = true,
        };
        Assert.True(TextRunEditing.State(node, 0, 1, action));
        Assert.False(TextRunEditing.State(node, 1, 1, action));
        Assert.True(TextRunEditing.State(node, 2, 1, action));
        Assert.Null(TextRunEditing.State(node, 1, 3, action));
        Assert.Null(TextRunEditing.State(node, 3, 2, action));
    }

    [Theory]
    [InlineData("\ud83d\udc69\u200d\ud83d\udcbb")]
    [InlineData("\ud83c\uddee\ud83c\uddf6")]
    [InlineData("ن\u0651\u064e")]
    [InlineData("\r\n")]
    public void PartialSelections_SnapOutwardToWholeTextElements(string element)
    {
        var node = Node("x" + element + "y");
        var patch = new TextStyleRun(0, 0, IsUnderline: true);
        node = node with { StyleRuns = TextRunEditing.Patch(node, 2, 1, patch) };
        Assert.Equal(patch with { StartIndex = 1, Length = element.Length }, Assert.Single(node.StyleRuns));
        Assert.True(TextRunEditing.State(node, 2, 1, "underline"));
        Assert.True(TextRunEditing.Patch(node, 2, 1, null).IsDefaultOrEmpty);
    }

    [Theory]
    [InlineData("abXcdef", 3, 3)]
    [InlineData("abcXdef", 2, 4)]
    [InlineData("abcdeXf", 2, 3)]
    [InlineData("abcef", 2, 2)]
    [InlineData("abc123ef", 2, 5)]
    [InlineData("adef", 1, 2)]
    [InlineData("abc", 2, 1)]
    public void Rebase_ShiftsBeforeRun_InheritsInside_AndClipsDeletions(string after, int start, int length)
    {
        var run = new TextStyleRun(2, 3, IsItalic: true);
        var rebased = TextRunEditing.Rebase("abcdef", after, [run]);
        Assert.Equal(run with { StartIndex = start, Length = length }, Assert.Single(rebased));
        Assert.True(TextRunEditing.Rebase("abcdef", "abf", [run]).IsDefaultOrEmpty);
    }

    [Theory]
    [InlineData("a link b", "XX link YYY", 2, 3)]
    [InlineData("a\r\nlink\r\nb", "Xa\nlink\nb", 3, 3)]
    [InlineData("link", "before link after", 0, 7)]
    public void Rebase_PreservesInteriorTextBetweenSeparateChanges(string before, string after, int start, int expected)
    {
        var run = new TextStyleRun(start, 4, FontWeight: 700);
        var actual = Assert.Single(TextRunEditing.Rebase(before, after, [run]));
        Assert.Equal(run with { StartIndex = expected }, actual);
    }

    [Fact]
    public void Rebase_UsesEditStartToResolveRepeatedCharacters()
    {
        var run = new TextStyleRun(1, 2, FontWeight: 700);
        var inserted = TextRunEditing.Rebase("aaaa", "aaaaa", [run], editStart: 1);
        Assert.Equal(run with { StartIndex = 2 }, Assert.Single(inserted));
        var removed = TextRunEditing.Rebase("aaaa", "aaa", [run], editStart: 0);
        Assert.Equal(run with { StartIndex = 0 }, Assert.Single(removed));
    }

    [Theory]
    [InlineData("\ud83d\ude01", "\ud83d\ude02\ud83d\ude01", 2, 2)]
    [InlineData("ن", "ن\u0651", 0, 2)]
    [InlineData("\r\n", "\n", 0, 1)]
    [InlineData("e\u0301", "e", 0, 1)]
    public void Rebase_PreservesWholeGraphemesWhenCodeUnitsMatchPartially(string before, string after, int start, int length)
    {
        var run = new TextStyleRun(0, before.Length, IsUnderline: true);
        var rebased = TextRunEditing.Rebase(before, after, [run]);
        Assert.Equal(run with { StartIndex = start, Length = length }, Assert.Single(rebased));
    }

    [Fact]
    public void ConvertFrame_MapsRepeatedWordsThroughSoftWraps_TrimmedSpaces_AndHardBreaks()
    {
        var run = new TextStyleRun(5, 2, IsUnderline: true);
        var last = new TextStyleRun(14, 2, IsItalic: true);
        var node = Node("aa   aa\r\n\r\naa aa", run, last) with { WrapToFrame = true };
        var point = FreeformSceneOperations.ConvertTextFramingMode(Document(node), node.Id, false, 30, 20,
            ["aa", "aa", "", "aa", "aa"]);
        var converted = Text(point);
        Assert.Equal("aa\naa\n\naa\naa", converted.Text);
        Assert.Collection(converted.StyleRuns,
            r => Assert.Equal(run with { StartIndex = 3 }, r),
            r => Assert.Equal(last with { StartIndex = 10 }, r));
        var back = Text(FreeformSceneOperations.ConvertTextFramingMode(point, node.Id, true, 30, 20));
        Assert.Equal(converted.Text, back.Text);
        Assert.Equal(converted.StyleRuns, back.StyleRuns);
    }
}
