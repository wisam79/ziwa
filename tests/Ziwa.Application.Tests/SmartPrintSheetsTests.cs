using Xunit;
using Ziwa.Application.Printing;
using Ziwa.Application.Services;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Application.Tests;

public sealed class SmartPrintSheetsTests
{
    [Theory]
    [InlineData(4, -3, 0, 9, 94, 141)]
    [InlineData(-4, 3, 7, 3, 93, 145)]
    public void PrintableArea_MapsAsymmetricHardwareMarginsAndCalibratedPageOrigin(
        double offsetX, double offsetY, double left, double top, double width, double height)
    {
        PageModel source = Source().ActivePage;
        // 110 x 160 mm stock; hardware margins left/top/right/bottom are 8/11/7/4 mm.
        var printer = new HardwarePrintCapabilities("Test", 254, 254, 1100, 1600, 80, 110, 950, 1450);
        var ticket = new DirectPrintJobTicket("Test", "Smart print", OffsetXMm: offsetX, OffsetYMm: offsetY);
        var plan = PrintCalibrationPlanner.ComputeCalibrationPlan(source, printer, ticket);

        RectMm area = SmartPrintSheets.PrintableArea(source, plan);

        Assert.Equal(left, area.X, 8);
        Assert.Equal(top, area.Y, 8);
        Assert.Equal(width, area.Width, 8);
        Assert.Equal(height, area.Height, 8);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(50)]
    public void BorderlessRequest_UsesMeasuredMarginsAndRejectsChangedDevice(int marginPx)
    {
        var page = Source().ActivePage with { WidthMm = 100, HeightMm = 150 };
        var printer = new HardwarePrintCapabilities("Studio", 254, 254, 1000, 1500, marginPx, marginPx,
            1000 - 2 * marginPx, 1500 - 2 * marginPx);
        var ticket = new DirectPrintJobTicket("Studio", "دفعة", Borderless: true);
        var plan = PrintCalibrationPlanner.ComputeCalibrationPlan(page, printer, ticket);
        var area = SmartPrintSheets.PrintableArea(page, plan);
        double margin = marginPx / 10.0;
        Assert.Equal(margin, area.X, 6);
        Assert.Equal(margin, area.Y, 6);
        Assert.Equal(100 - 2 * margin, area.Width, 6);
        Assert.Equal(150 - 2 * margin, area.Height, 6);
        Assert.Equal(marginPx > 0, plan.ClipsAtHardwareMargins);
        var batch = ticket with { PlannedPrintableAreaMm = area };
        Assert.Equal(1, PrintCalibrationPlanner.ComputeJobPlan(page, printer, batch).ScaleFactor);
        Assert.Throws<InvalidOperationException>(() => PrintCalibrationPlanner.ComputeJobPlan(
            page, printer with { PrintableWidthPx = 850 }, batch));
    }

    [Fact]
    public void Batch_ProtectsActualPhotoArea_NotUnprintedPageEdges()
    {
        PageModel page = Source().ActivePage with { WidthMm = 210, HeightMm = 297 };
        HardwarePrintCapabilities printer = PrintCalibrationPlanner.CreateVirtualA4Capabilities("A4");
        var ticket = new DirectPrintJobTicket("A4", "دفعة");
        var regular = PrintCalibrationPlanner.ComputeCalibrationPlan(page, printer, ticket);
        Assert.True(regular.ClipsAtHardwareMargins);
        var batch = ticket with { PlannedPrintableAreaMm = SmartPrintSheets.PrintableArea(page, regular) };
        Assert.False(PrintCalibrationPlanner.ComputeJobPlan(page, printer, batch).ClipsAtHardwareMargins);
        Assert.Throws<InvalidOperationException>(() => PrintCalibrationPlanner.ComputeJobPlan(page, printer with { PrintableWidthPx = 1800 }, batch));
        Assert.True(PrintCalibrationPlanner.ComputeCalibrationPlan(page, printer, batch with { OffsetXMm = 2 }).ClipsAtHardwareMargins);
        Assert.True(PrintCalibrationPlanner.ComputeCalibrationPlan(page, printer with { PrintableWidthPx = 1800 }, batch).ClipsAtHardwareMargins);
        Assert.True(PrintCalibrationPlanner.ComputeCalibrationPlan(page, printer, batch with { ScaleMode = PrintScaleMode.FitToPrintableArea }).ClipsAtHardwareMargins);
    }

    [Fact]
    public void Insert_IsOneUndoableCommandAndPreservesSourcePhotosAndOtherPages()
    {
        ZiwaDocument document = Source() with { UpdatedAtUtc = DateTimeOffset.UnixEpoch };
        PageModel source = document.ActivePage;
        var photo = Assert.IsType<ImageNode>(source.Nodes[0]);
        var locked = Assert.IsType<ImageNode>(source.Nodes[1]);
        var first = new SmartPrintPlacement(photo.Id, new RectMm(10, 20, 40, 20), 90, false);
        var second = new SmartPrintPlacement(locked.Id, new RectMm(30, 70, 30, 40), 0, false);
        var pinned = first with { Pinned = true, RotationDeg = 180 };
        var layout = new SmartPrintLayout("اختبار", [[first, second], [pinned]], 0, 0);
        var session = new DocumentSession(document);

        Assert.True(session.ApplyCommand("طباعة ذكية", doc => SmartPrintSheets.Insert(doc, layout, false)));

        ZiwaDocument result = session.CommittedDocument;
        Assert.True(SchemaValidator.ValidateDocument(result).IsValid);
        Assert.Equal(1, session.UndoCount);
        Assert.Equal(2, result.ActivePageIndex);
        Assert.Equal(5, result.Pages.Length);
        Assert.Same(document.Pages[0], result.Pages[0]);
        Assert.Same(source, result.Pages[1]);
        Assert.Same(document.Pages[2], result.Pages[4]);
        Assert.Equal(result.Pages.Length, result.Pages.Select(page => page.Id).Distinct().Count());
        Assert.Same(document.PrintSettings, result.PrintSettings);
        Assert.Equal(0.5, result.PrintSettings.CutContourOffsetMm);
        Assert.True(result.UpdatedAtUtc > document.UpdatedAtUtc);
        foreach (PageModel sheet in result.Pages.Skip(2).Take(2))
        {
            Assert.Equal(source.WidthMm, sheet.WidthMm);
            Assert.Equal(source.HeightMm, sheet.HeightMm);
            Assert.Equal(0, sheet.BleedMm);
            Assert.Equal(0, sheet.SafeMarginMm);
            Assert.Equal(new SolidBackground(ColorRgba.White), sheet.Background);
            Assert.Null(sheet.CollageLayout);
        }

        Assert.Collection(result.ActivePage.Nodes,
            node => AssertClone(photo, first, node),
            node => AssertClone(locked, second, node));
        AssertClone(photo, pinned, Assert.Single(result.Pages[3].Nodes));
        Assert.NotEqual(result.ActivePage.Nodes[0].Id, result.Pages[3].Nodes[0].Id);
        Assert.True(session.Undo());
        Assert.Equal(document.Pages, session.CommittedDocument.Pages);
        Assert.Equal(document.ActivePageIndex, session.CommittedDocument.ActivePageIndex);
        Assert.Equal(document.PrintSettings, session.CommittedDocument.PrintSettings);
        Assert.True(session.Redo());
        Assert.Equal(result.Pages, session.CommittedDocument.Pages);
        Assert.Equal(result.ActivePageIndex, session.CommittedDocument.ActivePageIndex);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(-90)]
    [InlineData(270)]
    public void TrimTicks_RenderOutsideAllFourCornersWithinTwoMillimetres(double rotation)
    {
        PageModel source = Source().ActivePage;
        // The actual footprint is (2, 2)..(32, 52), even when the unrotated frame starts off-page.
        var frame = rotation % 180 == 0 ? new RectMm(2, 2, 30, 50) : new RectMm(-8, 12, 50, 30);
        var placement = new SmartPrintPlacement(source.Nodes[0].Id, frame, rotation, false);
        var layout = new SmartPrintLayout("اختبار", [[placement]], 0, 0);

        PageModel sheet = SmartPrintSheets.CreatePage(source, layout, 0, true);

        Assert.Equal(frame, sheet.Nodes[0].BoundsMm);
        Assert.Equal(rotation, sheet.Nodes[0].RotationDeg);
        Assert.Equal(9, sheet.Nodes.Length);
        Assert.Equal(9, sheet.Nodes.Select(node => node.Id).Distinct().Count());
        var expected = new HashSet<(double X, double Y, bool Vertical)>();
        foreach (double x in new[] { 2.0, 32.0 })
        {
            foreach (double y in new[] { 2.0, 52.0 })
            {
                expected.Add((x, y, true));
                expected.Add((x, y, false));
            }
        }

        foreach (SceneNode node in sheet.Nodes.Skip(1))
        {
            var tick = Assert.IsType<ShapeNode>(node);
            Assert.Equal(ShapeKind.Line, tick.Kind);
            Assert.True(tick.IsLocked);
            var stroke = Assert.IsType<StrokeSpec>(tick.Stroke);
            Assert.InRange(stroke.WidthMm, 0.01, 0.2);
            Assert.Equal(ColorRgba.Black, stroke.Color);
            RectMm bounds = tick.BoundsMm;
            double radians = tick.RotationDeg * Math.PI / 180;
            // The renderer rotates the horizontal midline, then adds a round cap at each end.
            double dx = Math.Abs(Math.Cos(radians)) * bounds.Width / 2;
            double dy = Math.Abs(Math.Sin(radians)) * bounds.Width / 2;
            bool vertical = dy > dx;
            double x = bounds.CenterX < 17 ? 2 : 32;
            double y = bounds.CenterY < 27 ? 2 : 52;
            Assert.True(expected.Remove((x, y, vertical)));
            Assert.Equal(vertical ? x : y, vertical ? bounds.CenterX : bounds.CenterY, 8);
            Assert.Equal(0, Math.Min(dx, dy), 8);
            double distance = vertical ? (bounds.CenterY - y) * (y == 2 ? -1 : 1)
                                       : (bounds.CenterX - x) * (x == 2 ? -1 : 1);
            double extent = Math.Max(dx, dy) + stroke.WidthMm / 2;
            Assert.True(distance > extent);
            Assert.True(distance + extent <= 2);
        }
        Assert.Empty(expected);
    }

    [Fact]
    public void CreatePage_DeduplicatesCoincidentTicksButKeepsBothImages()
    {
        PageModel source = Source().ActivePage;
        var left = new SmartPrintPlacement(source.Nodes[0].Id, new RectMm(2, 2, 30, 50), 0, false);
        var right = left with { BoundsMm = new RectMm(34, 2, 30, 50) };
        var layout = new SmartPrintLayout("اختبار", [[left, right]], 0, 0);

        PageModel sheet = SmartPrintSheets.CreatePage(source, layout, 0, true);

        Assert.Equal(2, sheet.Nodes.OfType<ImageNode>().Count());
        Assert.Equal(14, sheet.Nodes.OfType<ShapeNode>().Count());
    }

    private static void AssertClone(ImageNode source, SmartPrintPlacement placement, SceneNode node)
    {
        var clone = Assert.IsType<ImageNode>(node);
        Assert.NotEqual(source.Id, clone.Id);
        Assert.Equal(source with
        {
            Id = clone.Id,
            BoundsMm = placement.BoundsMm,
            RotationDeg = placement.RotationDeg,
            IsLocked = source.IsLocked || placement.Pinned
        }, clone);
    }

    private static ZiwaDocument Source()
    {
        var original = new AssetId(new string('a', 64));
        var current = new AssetId(new string('b', 64));
        var sample = SampleVerticalSliceFactory.CreateShowcaseDocument(original);
        var photo = new ImageNode(NodeId.New(), "صورة", new RectMm(20, 20, 50, 40), current, original,
            new CropSpec(1.5, 0.2, -0.1), Border: new StrokeSpec(ColorRgba.Black, 0.4),
            RotationDeg: 12, Opacity: 0.8, FlipHorizontal: true, FlipVertical: true);
        var locked = photo with { Id = NodeId.New(), IsLocked = true };
        var shape = new ShapeNode(NodeId.New(), "شكل", new RectMm(0, 0, 10, 10), ShapeKind.Rectangle,
            new SolidShapeFill(ColorRgba.Black));
        var source = new PageModel(PageId.New(), "أصل", 100, 150, 3, 4, new SolidBackground(ColorRgba.Black),
            [photo, locked, shape]);
        var blank = source with { Id = PageId.New(), Nodes = [] };
        return sample with
        {
            Pages = [blank, source, blank with { Id = PageId.New() }],
            ActivePageIndex = 1,
            PrintSettings = new PrintTicketSpec(600, true, true, true, true, CutContourOffsetMm: 0.5)
        };
    }
}
