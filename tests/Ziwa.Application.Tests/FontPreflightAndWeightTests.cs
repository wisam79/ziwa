using Xunit;
using Ziwa.Application.Interaction;
using Ziwa.Application.PrePress;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Application.Tests;

public sealed class FontPreflightAndWeightTests
{
    private static readonly TextNode Text = new(NodeId.New(), "Title", new RectMm(10, 10, 90, 22),
        "Text", "Cairo", 12, 400, ColorRgba.Black);

    private static PageModel Page(params SceneNode[] nodes) => new(PageId.New(), "Page", 210, 297, 0, 5,
        new SolidBackground(ColorRgba.White), [.. nodes]);

    private static ZiwaDocument Document(params PageModel[] pages) => new(DocumentId.New(), 1, "Project",
        EditorWorkflow.Freeform, [.. pages], 0, new PrintTicketSpec(300), DateTimeOffset.UtcNow);

    [Fact]
    public void Preflight_FindsDistinctMissingFamiliesInVisibleLayersAcrossPages_WithoutReplacingNames()
    {
        var label = Text with
        {
            FontFamily = "Original Family",
            StyleRuns = [new(0, 1, "Run Family"), new(1, 1, " run FAMILY "), new(2, 1, "Cairo"), new(3, 1, "original family")],
        };
        var group = new GroupNode(NodeId.New(), "Group", label.BoundsMm, [label]);
        var document = Document(Page(Text with { Id = NodeId.New() }), Page(group));
        var issues = PreflightChecker.CheckDocument(document, isFontFamilyAvailable: family => family == "Cairo");
        Assert.Equal(new[] { "Original Family", "Run Family" }, issues.Select(i => i.FontFamily));
        Assert.All(issues, issue =>
        {
            Assert.Equal(PreflightIssueKind.MissingFont, issue.Kind);
            Assert.Equal(PreflightSeverity.Warning, issue.Severity);
            Assert.Equal(1, issue.PageIndex);
            Assert.Equal(label.Id, issue.NodeId);
            Assert.Contains(issue.FontFamily!, issue.MessageAr);
        });
        Assert.Equal("Original Family", label.FontFamily);
        Assert.Equal(" run FAMILY ", label.StyleRuns[1].FontFamily);
        Assert.Empty(PreflightChecker.CheckDocument(document));
        Assert.Empty(PreflightChecker.CheckPage(Page(group with { IsVisible = false }), 0, 300, isFontFamilyAvailable: _ => false));
    }

    [Theory]
    [InlineData(99, 100)]
    [InlineData(100, 100)]
    [InlineData(950, 950)]
    [InlineData(1000, 1000)]
    [InlineData(1001, 1000)]
    public void NodeAndRunEdits_AcceptTheSameRangeAsTheSchema(int requested, int expected)
    {
        var run = new TextStyleRun(1, 2, FontWeight: requested);
        var nodeEdit = FreeformSceneOperations.UpdateTextNodeStyle(Document(Page(Text)), Text.Id, fontWeight: requested);
        var edited = FreeformSceneOperations.ApplyTextStyleRun(nodeEdit, Text.Id, run);
        var result = Assert.IsType<TextNode>(Assert.Single(edited.ActivePage.Nodes));
        Assert.Equal(expected, result.FontWeight);
        Assert.Equal(expected, Assert.Single(result.StyleRuns).FontWeight);
        Assert.True(SchemaValidator.ValidateDocument(edited).IsValid);
        Assert.Equal(requested == expected, SchemaValidator.ValidateDocument(Document(Page(Text with { FontWeight = requested }))).IsValid);
        Assert.Equal(requested == expected, SchemaValidator.ValidateDocument(Document(Page(Text with { StyleRuns = [run] }))).IsValid);
    }
}
