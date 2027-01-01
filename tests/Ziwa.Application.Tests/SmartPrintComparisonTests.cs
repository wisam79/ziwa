using Xunit;
using Ziwa.Application.Interaction;
using Ziwa.Application.Printing;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Application.Tests;

public sealed class SmartPrintComparisonTests
{
    private static readonly SmartPrintPaper Portrait = new(210, 297, new(0, 0, 210, 297), PrintOrientationKind.Portrait);
    private static readonly SmartPrintPaper Landscape = new(297, 210, new(0, 0, 297, 210), PrintOrientationKind.Landscape);
    private static readonly SmartPrintSettings NoTurn = new(AllowRotation: false);

    [Fact]
    public void A4MixedOrder_SuggestsOneSheetWithoutChangingTheFourteenCopyOrder()
    {
        ImageNode id = Photo(35, 45), visa = Photo(40, 60), portrait = Photo(100, 150);
        PageModel page = Page(id, visa, portrait);
        SmartPrintItem[] items = [Order(id, 8), Order(visa, 4), Order(portrait, 2)];
        var settings = new SmartPrintSettings();

        var result = SmartPrintComparison.Plan(page, items, Portrait, Landscape, settings, 3);

        Assert.Equal(2, result.Layouts[0].Sheets.Length);
        Assert.Contains(result.Layouts, layout => layout.Paper == Portrait);
        Assert.Contains(result.Layouts, layout => layout.Paper == Landscape);
        Assert.All(result.Layouts, layout =>
        {
            Assert.Equal(14, layout.Sheets.Sum(sheet => sheet.Length));
            foreach (SmartPrintItem item in items)
            {
                Assert.Equal(item.Copies, layout.Sheets.SelectMany(sheet => sheet).Count(p => p.SourceId == item.SourceId));
            }
        });
        var suggestion = Assert.IsType<SmartPrintSaving>(result.Saving);
        Assert.Equal(1, suggestion.SheetCount);
        Assert.Contains(suggestion.GapMm, new[] { 1.5, 1, 0.5, 0 });
        Assert.Equal(2, settings.GapMm);

        var accepted = SmartPrintComparison.Plan(page, items, Portrait, Landscape, settings with { GapMm = suggestion.GapMm }, 3);
        Assert.Equal(14, Assert.Single(accepted.Layouts[0].Sheets).Length);
        Assert.Null(accepted.Saving);
    }

    [Theory]
    [InlineData(99.25, 1.5)]
    [InlineData(99.5, 1)]
    [InlineData(99.75, 0.5)]
    [InlineData(100, 0)]
    public void Suggestion_UsesNearestHalfMillimetreThatSavesASheet(double width, double expectedGap)
    {
        ImageNode photo = Photo(width, 200);
        var result = SmartPrintComparison.Plan(Page(photo), [Order(photo, 2)], Portrait, null, NoTurn, 2);

        Assert.Equal(new SmartPrintSaving(expectedGap, 1), result.Saving);
        Assert.Equal(2, result.Layouts[0].Sheets.Length);
    }

    [Fact]
    public void Suggestion_AlsoChecksTheDirectionThatInitiallyRankedSecond()
    {
        ImageNode photo = Photo(143, 150);
        var alternate = Landscape with { PrintableArea = new(5, 5, 287, 150) };
        var result = SmartPrintComparison.Plan(Page(photo), [Order(photo, 2)], Portrait, alternate, NoTurn, 2);

        Assert.Same(Portrait, result.Layouts[0].Paper);
        Assert.All(result.Layouts, layout => Assert.Equal(2, layout.Sheets.Length));
        Assert.Equal(new SmartPrintSaving(1, 1), result.Saving);
    }

    [Fact]
    public void Suggestion_DoesNotSearchBeyondTwoMillimetresOrOverrideThePageLimit()
    {
        ImageNode photo = Photo(100, 200);
        var settings = NoTurn with { GapMm = 2.5 };
        var result = SmartPrintComparison.Plan(Page(photo), [Order(photo, 2)], Portrait, null, settings, 2);
        Assert.Null(result.Saving);
        Assert.Throws<InvalidOperationException>(() => SmartPrintComparison.Plan(
            Page(photo), [Order(photo, 2)], Portrait, null, NoTurn, 1));
    }

    [Fact]
    public void Ranking_PrefersFewerSheetsOverFreeSpaceAndNeverSuggestsSavingsAgainstTheWorseDirection()
    {
        ImageNode photo = Photo(140, 190);
        var result = SmartPrintComparison.Plan(Page(photo), [Order(photo, 2)], Portrait, Landscape, NoTurn, 2);

        Assert.Collection(result.Layouts,
            first => { Assert.Same(Landscape, first.Paper); Assert.Single(first.Sheets); },
            second => { Assert.Same(Portrait, second.Paper); Assert.Equal(2, second.Sheets.Length); });
        Assert.True(result.Layouts[0].LargestFreeAreaMm2 < result.Layouts[1].LargestFreeAreaMm2);
        Assert.Null(result.Saving);

        var tiedSheets = SmartPrintComparison.Plan(Page(photo), [Order(photo)], Portrait, Landscape, NoTurn, 2);
        Assert.Same(Landscape, tiedSheets.Layouts[0].Paper);
        Assert.True(tiedSheets.Layouts[0].LargestFreeAreaMm2 > tiedSheets.Layouts[1].LargestFreeAreaMm2);
    }

    [Fact]
    public void ExactTie_KeepsOriginalFirstAndDistinctPaperDirectionsEvenWithIdenticalPlacements()
    {
        ImageNode photo = Photo(50, 50);
        PageModel page = Page(photo) with { WidthMm = 297, HeightMm = 210 };
        var result = SmartPrintComparison.Plan(page, [Order(photo)], Landscape, Portrait, NoTurn, 1);

        Assert.Collection(result.Layouts,
            first => { Assert.Same(Landscape, first.Paper); Assert.Contains("أفقي", first.NameAr); },
            second => { Assert.Same(Portrait, second.Paper); Assert.Contains("عمودي", second.NameAr); });
        Assert.Equal(result.Layouts[0].LargestFreeAreaMm2, result.Layouts[1].LargestFreeAreaMm2);
        Assert.Equal(result.Layouts[0].Sheets[0][0], result.Layouts[1].Sheets[0][0]);
        Assert.Single(SmartPrintComparison.Plan(page, [Order(photo)], Landscape, Landscape, NoTurn, 1).Layouts);
    }

    [Fact]
    public void OnlyLandscapeFits_UsesCalibratedBoundsAndPreservesTransformsAndPhysicalMarks()
    {
        ImageNode photo = Photo(185, 270) with { RotationDeg = 90, FlipHorizontal = true, Crop = new(1.5, 0.2, -0.1) };
        PageModel page = Page(photo);
        var paper = Landscape with { PrintableArea = new(13, 8, 274, 189) };
        var settings = NoTurn with { TrimMarks = true };

        var result = SmartPrintComparison.Plan(page, [Order(photo)], Portrait, paper, settings, 1);
        SmartPrintLayout layout = Assert.Single(result.Layouts);
        Assert.Same(paper, layout.Paper);
        PageModel preview = SmartPrintSheets.CreatePage(page, layout, 0, true);
        PageModel inserted = SmartPrintSheets.Insert(Document(page), layout, true).ActivePage;
        foreach (PageModel sheet in new[] { preview, inserted })
        {
            Assert.Equal(297, sheet.WidthMm);
            Assert.Equal(210, sheet.HeightMm);
            var image = Assert.Single(sheet.Nodes.OfType<ImageNode>());
            Assert.Equal(photo with { Id = image.Id, BoundsMm = image.BoundsMm }, image);
            RectMm footprint = HitTestEngine.ComputeRotatedAabb(image.BoundsMm, image.RotationDeg);
            Assert.Equal(15, footprint.X, 7);
            Assert.Equal(10, footprint.Y, 7);
            Assert.Equal(270, footprint.Width, 7);
            Assert.Equal(185, footprint.Height, 7);
            var marks = sheet.Nodes.OfType<ShapeNode>().ToArray();
            Assert.Equal(8, marks.Length);
            foreach (ShapeNode mark in marks)
            {
                RectMm bounds = HitTestEngine.ComputeRotatedAabb(mark.BoundsMm, mark.RotationDeg);
                Assert.True(mark.IsLocked);
                Assert.True(bounds.X >= paper.PrintableArea.X && bounds.Right <= paper.PrintableArea.Right);
                Assert.True(bounds.Y >= paper.PrintableArea.Y && bounds.Bottom <= paper.PrintableArea.Bottom);
            }
        }

        Assert.Equal(210, page.WidthMm);
        Assert.Same(photo, Assert.Single(page.Nodes));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void SelectedFixedCopy_DisablesPaperChangesEvenWhenCurrentCalibrationCannotFit(bool locked, bool pinned)
    {
        ImageNode photo = Photo(45, 35) with { IsLocked = locked };
        SmartPrintItem item = Order(photo) with { Pinned = pinned };
        var result = SmartPrintComparison.Plan(Page(photo), [item], Portrait, Landscape, NoTurn, 2);
        SmartPrintLayout layout = Assert.Single(result.Layouts);
        Assert.Same(Portrait, layout.Paper);
        SmartPrintPlacement placement = Assert.Single(Assert.Single(layout.Sheets));
        Assert.True(placement.Pinned);
        Assert.Equal(photo.BoundsMm, placement.BoundsMm);

        var clipped = Portrait with { PrintableArea = new(30, 30, 180, 267) };
        Assert.Throws<InvalidOperationException>(() => SmartPrintComparison.Plan(Page(photo), [item], clipped, Landscape, NoTurn, 2));
    }

    [Fact]
    public void UnselectedLock_DoesNotBlockAnAlternateThatMeetsThePageLimit()
    {
        ImageNode photo = Photo(140, 190);
        PageModel page = Page(photo, Photo(10, 10) with { IsLocked = true });
        var result = SmartPrintComparison.Plan(page, [Order(photo, 2)], Portrait, Landscape, NoTurn, 1);
        Assert.Same(Landscape, Assert.Single(result.Layouts).Paper);
    }

    [Fact]
    public void InvalidCalibration_IsIsolatedButInvalidOrdersAndCancellationPropagate()
    {
        ImageNode photo = Photo(50, 50);
        PageModel page = Page(photo);
        SmartPrintItem item = Order(photo);
        var empty = Portrait with { PrintableArea = default };
        Assert.Same(Landscape, Assert.Single(SmartPrintComparison.Plan(page, [item], empty, Landscape, NoTurn, 1).Layouts).Paper);
        Assert.Same(Landscape, Assert.Single(SmartPrintComparison.Plan(page, [item], Landscape, empty, NoTurn, 1).Layouts).Paper);
        Assert.Throws<ArgumentException>(() => SmartPrintComparison.Plan(page, [item], empty, null, NoTurn, 1));
        Assert.Throws<ArgumentException>(() => SmartPrintComparison.Plan(page, [], Portrait, Landscape, NoTurn, 1));
        Assert.Throws<ArgumentException>(() => SmartPrintComparison.Plan(page, [item, item], Portrait, Landscape, NoTurn, 1));
        Assert.Throws<ArgumentException>(() => SmartPrintComparison.Plan(page, [item with { Copies = SmartPrintPlanner.MaxCopies + 1 }],
            Portrait, Landscape, NoTurn, 1));
        Assert.Throws<ArgumentException>(() => SmartPrintComparison.Plan(page, [item], Portrait, Landscape, NoTurn, 0));
        Assert.Throws<ArgumentException>(() => SmartPrintComparison.Plan(page, [item], Portrait, Landscape, NoTurn, SchemaValidator.MaxPages + 1));
        Assert.Throws<ArgumentException>(() => SmartPrintComparison.Plan(page, [item], Portrait, Landscape, NoTurn with { GapMm = double.NaN }, 1));
        Assert.Throws<OperationCanceledException>(() => SmartPrintComparison.Plan(page, [item], Portrait, Landscape, NoTurn, 1,
            new CancellationToken(canceled: true)));
    }

    [Fact]
    public void Insert_ResolvesDraftOnlyImportsWithoutReplacingOrMutatingOriginalPhotos()
    {
        ImageNode original = Photo(35, 45);
        ImageNode imported = Photo(40, 60) with { CurrentAssetId = new AssetId(new string('b', 64)), FlipVertical = true };
        PageModel source = Page(original);
        ZiwaDocument document = Document(source);
        PageModel draft = source with { Nodes = [original with { FlipHorizontal = true }, imported] };
        var layout = SmartPrintComparison.Plan(draft, [Order(original), Order(imported, 2)], Portrait, null, NoTurn, 1).Layouts[0];

        Assert.Throws<InvalidOperationException>(() => SmartPrintSheets.Insert(document, layout, false));
        ZiwaDocument result = SmartPrintSheets.Insert(document, layout, false, draftSource: draft);

        Assert.Same(source, Assert.Single(document.Pages));
        Assert.Same(source, result.Pages[0]);
        Assert.Same(original, Assert.Single(result.Pages[0].Nodes));
        Assert.Equal(1, result.ActivePageIndex);
        Assert.Equal(3, result.ActivePage.Nodes.Length);
        Assert.True(SchemaValidator.ValidateDocument(result).IsValid);
        foreach (var (node, placement) in result.ActivePage.Nodes.Zip(layout.Sheets[0]))
        {
            ImageNode expected = placement.SourceId == original.Id ? original : imported;
            Assert.NotEqual(expected.Id, node.Id);
            Assert.Equal(expected with { Id = node.Id, BoundsMm = placement.BoundsMm }, Assert.IsType<ImageNode>(node));
        }
    }

    private static ImageNode Photo(double width, double height) => new(NodeId.New(), "صورة", new(10, 10, width, height),
        new AssetId(new string('a', 64)), new AssetId(new string('a', 64)), CropSpec.Identity);

    private static SmartPrintItem Order(ImageNode photo, int copies = 1) =>
        new(photo.Id, photo.BoundsMm.Width, photo.BoundsMm.Height, copies);

    private static PageModel Page(params ImageNode[] images) =>
        new(PageId.New(), "ورقة", 210, 297, 0, 0, new SolidBackground(ColorRgba.White), [.. images]);

    private static ZiwaDocument Document(PageModel page) =>
        new(DocumentId.New(), 1, "اختبار", EditorWorkflow.Freeform, [page], 0, new PrintTicketSpec(), DateTimeOffset.UnixEpoch);
}
