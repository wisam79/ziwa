using System.Collections.Immutable;
using Xunit;
using Ziwa.Application.Interaction;
using Ziwa.Application.Printing;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Application.Tests;

public sealed class SmartPrintPlannerTests
{
    private static readonly RectMm A4 = new(0, 0, 210, 297);
    private static readonly SmartPrintSettings NoMargin = new(MarginMm: 0, GapMm: 0, AllowRotation: false);

    private static ImageNode Photo(double w = 35, double h = 45, double x = 0, double y = 0) =>
        new(NodeId.New(), "صورة", new RectMm(x, y, w, h), new AssetId("a"), new AssetId("a"), CropSpec.Identity);

    private static PageModel Page(params SceneNode[] nodes) =>
        new(PageId.New(), "ورقة", A4.Width, A4.Height, 0, 0, new SolidBackground(ColorRgba.White), [.. nodes]);

    private static SmartPrintItem Order(ImageNode photo, int copies = 1, bool pinned = false) =>
        new(photo.Id, photo.BoundsMm.Width, photo.BoundsMm.Height, copies, pinned);

    [Theory]
    [InlineData(0, 2, 1)]
    [InlineData(5, 0, 1)]
    [InlineData(5, 2, 2)]
    public void A4MixedOrder_PreservesEveryCopyAndRanksDistinctLayouts(double margin, double gap, int maxPages)
    {
        ImageNode id = Photo(), visa = Photo(40, 60), portrait = Photo(100, 150);
        SmartPrintItem[] items = [Order(id, 8), Order(visa, 4), Order(portrait, 2)];
        var settings = new SmartPrintSettings(margin, gap);
        var layouts = SmartPrintPlanner.Plan(Page(id, visa, portrait), items, A4, settings, maxPages);

        Assert.InRange(layouts.Length, 1, 3);
        var usable = new RectMm(margin, margin, A4.Width - 2 * margin, A4.Height - 2 * margin);
        for (int i = 0; i < layouts.Length; i++)
        {
            SmartPrintLayout layout = layouts[i];
            Assert.InRange(layout.Sheets.Length, 1, maxPages);
            Assert.False(string.IsNullOrWhiteSpace(layout.NameAr));
            Assert.Equal(52200.0 / (210 * 297 * layout.Sheets.Length) * 100, layout.UtilizationPercent, 8);
            Assert.InRange(layout.LargestFreeAreaMm2, 0, usable.Width * usable.Height);
            AssertGeometry(layout, items, usable, gap);
            if (i == 0) { continue; }
            SmartPrintLayout previous = layouts[i - 1];
            Assert.True(previous.Sheets.Length < layout.Sheets.Length ||
                previous.Sheets.Length == layout.Sheets.Length && previous.LargestFreeAreaMm2 >= layout.LargestFreeAreaMm2);
            Assert.False(previous.Sheets.SelectMany(s => s).SequenceEqual(layout.Sheets.SelectMany(s => s)));
        }
    }

    [Fact]
    public void HardwareAndMarginsIntersect_OnlyOneGapAndNoEdgeGapNeeded()
    {
        ImageNode image = Photo();
        var item = new SmartPrintItem(image.Id, 93, 277, 2);
        var settings = new SmartPrintSettings(10, 2, false);
        var hardware = new RectMm(12, 3, 193, 290);
        // The usable width is 188 mm: [12, 200].
        var layout = Assert.Single(SmartPrintPlanner.Plan(Page(image), [item], hardware, settings, 1));
        var placements = Assert.Single(layout.Sheets);
        Assert.Equal(new RectMm(12, 10, 93, 277), placements[0].BoundsMm);
        Assert.Equal(new RectMm(107, 10, 93, 277), placements[1].BoundsMm);
        Assert.Equal(0, layout.LargestFreeAreaMm2);
        Assert.Throws<InvalidOperationException>(() => SmartPrintPlanner.Plan(
            Page(image), [item], hardware, settings with { GapMm = 2.001 }, 1));
    }

    [Fact]
    public void PrintableAreaIsClippedToPhysicalPaper_AndFreeAreaIsOneRectangle()
    {
        ImageNode image = Photo(100, 100);
        var layout = Assert.Single(SmartPrintPlanner.Plan(Page(image), [Order(image)],
            new RectMm(-3, -5, 220, 310), NoMargin with { GapMm = 3 }, 1));
        Assert.Equal(new RectMm(0, 0, 100, 100), Assert.Single(Assert.Single(layout.Sheets)).BoundsMm);
        Assert.Equal(210 * 194, layout.LargestFreeAreaMm2);
    }

    [Fact]
    public void QuarterTurn_RetainsRequestedFrameAtRotatedCentreAndNeverScales()
    {
        ImageNode image = Photo(20, 20) with { RotationDeg = 90 };
        var item = new SmartPrintItem(image.Id, 75, 40, 1);
        var hardware = new RectMm(15, 20, 75, 40);
        Assert.Throws<InvalidOperationException>(() => SmartPrintPlanner.Plan(Page(image), [item], hardware, NoMargin, 1));
        var settings = NoMargin with { AllowRotation = true };
        var layout = Assert.Single(SmartPrintPlanner.Plan(Page(image), [item], hardware, settings, 1));
        SmartPrintPlacement placed = Assert.Single(Assert.Single(layout.Sheets));
        Assert.Equal(180, placed.RotationDeg);
        AssertGeometry(layout, [item], hardware, 0);
        Assert.Equal(hardware.CenterX, placed.BoundsMm.CenterX, 8);
        Assert.Equal(hardware.CenterY, placed.BoundsMm.CenterY, 8);
        Assert.Throws<InvalidOperationException>(() => SmartPrintPlanner.Plan(
            Page(image), [item with { WidthMm = 75.01 }], hardware, settings, 1));
    }

    [Fact]
    public void ExistingArbitraryAngle_UsesRotatedFootprintWhenTurningDisabled()
    {
        ImageNode image = Photo(65, 40) with { RotationDeg = -33 };
        var item = Order(image, 5);
        var settings = new SmartPrintSettings(0, 3.5, false);
        var layouts = SmartPrintPlanner.Plan(Page(image), [item], A4, settings, 1);
        Assert.All(layouts, layout =>
        {
            AssertGeometry(layout, [item], A4, 3.5);
            Assert.All(layout.Sheets[0], p => Assert.Equal(-33, p.RotationDeg));
        });
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(
            Page(image), [item], A4, settings with { TrimMarks = true }, 1));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void LockedOrPinned_OnlyFirstCopyIsFixedOnSheetOne(bool locked, bool pinned)
    {
        ImageNode fixedPhoto = Photo(55, 80, 80, 100) with { IsLocked = locked, RotationDeg = 90 };
        ImageNode other = Photo(45, 35);
        SmartPrintItem[] items = [Order(other, 5), Order(fixedPhoto, 8, pinned)];
        var layouts = SmartPrintPlanner.Plan(Page(other, fixedPhoto), items, A4, new(), 3);
        foreach (SmartPrintLayout layout in layouts)
        {
            SmartPrintPlacement pin = Assert.Single(layout.Sheets.SelectMany(s => s), p => p.Pinned);
            Assert.Contains(pin, layout.Sheets[0]);
            Assert.Equal(fixedPhoto.Id, pin.SourceId);
            Assert.Equal(fixedPhoto.BoundsMm, pin.BoundsMm);
            Assert.Equal(fixedPhoto.RotationDeg, pin.RotationDeg);
            AssertGeometry(layout, items, new RectMm(5, 5, 200, 287), 2);
        }

        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(
            Page(fixedPhoto), [items[1] with { WidthMm = 54 }], A4, new(), 3));
    }

    [Fact]
    public void FixedCopies_ExactGapAllowedButConflictOrOutsideIsRejectedEvenWithSparePages()
    {
        ImageNode a = Photo(30, 45, 5, 5), b = Photo(30, 45, 37, 5);
        SmartPrintItem[] items = [Order(a, pinned: true), Order(b, pinned: true)];
        var layout = Assert.Single(SmartPrintPlanner.Plan(Page(a, b), items, A4, new(), 3));
        Assert.All(Assert.Single(layout.Sheets), p => Assert.True(p.Pinned));
        Assert.Throws<InvalidOperationException>(() => SmartPrintPlanner.Plan(
            Page(a, b), items, A4, new(GapMm: 2.01), 3));
        Assert.Throws<InvalidOperationException>(() => SmartPrintPlanner.Plan(
            Page(a, b), items, new RectMm(6, 0, 204, 297), new(), 3));
    }

    [Fact]
    public void TrimMarks_ReserveTwoMillimetresOnEachSideOfRotatedPhotos()
    {
        ImageNode image = Photo(50, 30) with { RotationDeg = 90 };
        var item = Order(image, 2);
        var hardware = new RectMm(10, 20, 71, 54);
        var settings = NoMargin with { TrimMarks = true, GapMm = 3 };
        var layout = Assert.Single(SmartPrintPlanner.Plan(Page(image), [item], hardware, settings, 1));
        AssertGeometry(layout, [item], new RectMm(12, 22, 67, 50), 7);
        Assert.Throws<InvalidOperationException>(() => SmartPrintPlanner.Plan(
            Page(image), [item], hardware with { Height = 53.99 }, settings, 1));
    }

    [Fact]
    public void ShadowAndBorder_AreReservedWithoutChangingNominalArea()
    {
        ImageNode photo = Photo(40, 30) with
        {
            Border = new StrokeSpec(ColorRgba.Black, 4),
            Shadow = new ShadowSpec(ColorRgba.Black, 5, -3, 2),
        };
        var hardware = new RectMm(0, 0, 104, 39);
        var item = Order(photo, 2);
        var settings = NoMargin with { GapMm = 2 };
        var layout = Assert.Single(SmartPrintPlanner.Plan(Page(photo), [item], hardware, settings, 1));
        Assert.Equal(new RectMm(2, 7, 40, 30), layout.Sheets[0][0].BoundsMm);
        Assert.Equal(new RectMm(55, 7, 40, 30), layout.Sheets[0][1].BoundsMm);
        Assert.Equal(2400.0 / (210 * 297) * 100, layout.UtilizationPercent, 9);
        Assert.Throws<InvalidOperationException>(() => SmartPrintPlanner.Plan(
            Page(photo), [item], hardware with { Width = 103.9 }, settings, 1));
        Assert.Throws<InvalidOperationException>(() => SmartPrintPlanner.Plan(
            Page(photo), [Order(photo, pinned: true)], A4, settings, 1));
    }

    [Fact]
    public void SourceIds_MustIdentifyUniqueVisiblePageImages()
    {
        ImageNode image = Photo();
        SmartPrintItem item = Order(image);
        var group = new GroupNode(image.Id, "مجموعة", image.BoundsMm, []);
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(Page(image), [], A4, new(), 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(Page(image), [item, item], A4, new(), 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(Page(image, image), [item], A4, new(), 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(Page(Photo()), [item], A4, new(), 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(Page(group), [item], A4, new(), 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(Page(image with { IsVisible = false }), [item], A4, new(), 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(Page(image with { Opacity = 0 }), [item], A4, new(), 1));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(-0.1)]
    public void InvalidGeometry_IsRejectedBeforePacking(double value)
    {
        ImageNode photo = Photo();
        PageModel page = Page(photo);
        SmartPrintItem item = Order(photo);
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(page, [item with { WidthMm = value }], A4, new(), 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(page, [item], A4 with { Height = value }, new(), 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(page with { WidthMm = value }, [item], A4, new(), 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(page, [item], A4, new(MarginMm: value), 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(page, [item], A4, new(GapMm: value), 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(
            Page(photo with { Shadow = new ShadowSpec(ColorRgba.Black, 0, 0, value) }), [item], A4, new(), 1));
    }

    [Fact]
    public void InvalidSourceAndEmptyIntersection_AreNotSilentlyRepaired()
    {
        ImageNode photo = Photo();
        SmartPrintItem item = Order(photo);
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(
            Page(photo with { RotationDeg = double.NaN }), [item], A4, new(), 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(
            Page(photo with { BoundsMm = photo.BoundsMm with { X = double.PositiveInfinity } }), [item], A4, new(), 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(
            Page(photo with { Border = new StrokeSpec(ColorRgba.Black, double.NaN) }), [item], A4, new(), 1));
        Assert.Throws<InvalidOperationException>(() => SmartPrintPlanner.Plan(
            Page(photo), [item], new RectMm(0, 0, 5, 5), new(MarginMm: 5), 1));
    }

    [Fact]
    public void Limits_RejectExcessBeforeExpansionAndNeverReturnTruncatedOrder()
    {
        ImageNode a = Photo(210, 297), b = Photo();
        PageModel page = Page(a, b);
        Assert.Equal(256, SmartPrintPlanner.MaxCopies);
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(page, [Order(a, 0)], A4, NoMargin, 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(page, [Order(a, int.MaxValue)], A4, NoMargin, 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(page, [Order(a, 256), Order(b)], A4, NoMargin, 1));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(page, [Order(a)], A4, NoMargin, 0));
        Assert.Throws<ArgumentException>(() => SmartPrintPlanner.Plan(page, [Order(a)], A4, NoMargin, SchemaValidator.MaxPages + 1));
        Assert.Throws<InvalidOperationException>(() => SmartPrintPlanner.Plan(page, [Order(a, 2)], A4, NoMargin, 1));
        var layout = Assert.Single(SmartPrintPlanner.Plan(page, [Order(a, 2)], A4, NoMargin, 2));
        Assert.Equal(100, layout.UtilizationPercent);
        Assert.Collection(layout.Sheets, s => Assert.Single(s), s => Assert.Single(s));
        Assert.Throws<OperationCanceledException>(() => SmartPrintPlanner.Plan(
            page, [Order(a)], A4, NoMargin, 1, new CancellationToken(canceled: true)));
    }

    [Fact]
    public void MaxCopies_MixedFractionalSizesAreDeterministicAndSeparated()
    {
        ImageNode[] photos = Enumerable.Range(0, 32).Select(i => Photo(10.25 + i % 9, 13.5 + i % 12) with
        {
            RotationDeg = i % 5 * 17,
        }).ToArray();
        PageModel page = Page(photos);
        SmartPrintItem[] items = photos.Select(p => Order(p, 8)).ToArray();
        var settings = new SmartPrintSettings(5, 1.25);
        var first = SmartPrintPlanner.Plan(page, items, A4, settings, 8);
        var second = SmartPrintPlanner.Plan(page, items, A4, settings, 8);
        Assert.Equal(first.Length, second.Length);
        for (int i = 0; i < first.Length; i++)
        {
            AssertGeometry(first[i], items, new RectMm(5, 5, 200, 287), 1.25);
            Assert.Equal(first[i].NameAr, second[i].NameAr);
            Assert.Equal(first[i].LargestFreeAreaMm2, second[i].LargestFreeAreaMm2);
            Assert.Equal(first[i].Sheets.Length, second[i].Sheets.Length);
            for (int j = 0; j < first[i].Sheets.Length; j++)
            {
                Assert.Equal(first[i].Sheets[j].ToArray(), second[i].Sheets[j].ToArray());
            }
        }
    }

    private static void AssertGeometry(SmartPrintLayout layout, SmartPrintItem[] items, RectMm usable, double gap)
    {
        const double tolerance = 1e-7;
        var orders = items.ToDictionary(i => i.SourceId);
        var remaining = items.ToDictionary(i => i.SourceId, i => i.Copies);
        foreach (ImmutableArray<SmartPrintPlacement> sheet in layout.Sheets)
        {
            Assert.NotEmpty(sheet);
            var occupied = new List<RectMm>();
            foreach (SmartPrintPlacement p in sheet)
            {
                SmartPrintItem item = orders[p.SourceId];
                remaining[p.SourceId]--;
                Assert.Equal(item.WidthMm, p.BoundsMm.Width);
                Assert.Equal(item.HeightMm, p.BoundsMm.Height);
                RectMm box = HitTestEngine.ComputeRotatedAabb(p.BoundsMm, p.RotationDeg);
                Assert.True(box.X >= usable.X - tolerance && box.Y >= usable.Y - tolerance);
                Assert.True(box.Right <= usable.Right + tolerance && box.Bottom <= usable.Bottom + tolerance);
                foreach (RectMm other in occupied)
                {
                    Assert.True(box.Right + gap <= other.X + tolerance || other.Right + gap <= box.X + tolerance ||
                        box.Bottom + gap <= other.Y + tolerance || other.Bottom + gap <= box.Y + tolerance);
                }

                occupied.Add(box);
            }
        }

        Assert.All(remaining.Values, count => Assert.Equal(0, count));
    }
}
