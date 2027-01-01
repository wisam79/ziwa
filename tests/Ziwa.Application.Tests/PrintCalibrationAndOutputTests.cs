using Xunit;
using Ziwa.Application.Printing;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Tests;

public sealed class PrintCalibrationAndOutputTests
{
    private static HardwarePrintCapabilities CreateTestA4Capabilities() =>
        new(
            PrinterName: "Test Printer",
            DpiX: 300,
            DpiY: 300,
            PhysicalWidthPx: 2480,
            PhysicalHeightPx: 3508,
            PhysicalOffsetXPx: 60,
            PhysicalOffsetYPx: 60,
            PrintableWidthPx: 2360,
            PrintableHeightPx: 3388);

    private static PageModel CreateCardPage(double widthMm = 90.0, double heightMm = 50.0, double bleedMm = 3.0) =>
        new(
            Id: PageId.New(),
            Name: "بطاقة",
            WidthMm: widthMm,
            HeightMm: heightMm,
            BleedMm: bleedMm,
            SafeMarginMm: 3.0,
            Background: new SolidBackground(ColorRgba.White),
            Nodes: []);

    [Fact]
    public void ComputeCalibrationPlan_IncludesMarksMarginForRegistrationMarksWithoutDoubleCounting()
    {
        HardwarePrintCapabilities caps = CreateTestA4Capabilities();
        PageModel page = CreateCardPage();

        var regOnlyTicket = new DirectPrintJobTicket(
            PrinterName: "Test Printer",
            DocumentTitle: "Card",
            IncludeBleed: true,
            IncludeCropMarks: false,
            IncludeRegistrationMarks: true);

        PhysicalPrintCalibrationPlan regOnlyPlan = PrintCalibrationPlanner.ComputeCalibrationPlan(page, caps, regOnlyTicket);

        double expectedW = 90.0 + (2.0 * (3.0 + PrintCalibrationPlanner.CropMarksMarginMm));
        double expectedH = 50.0 + (2.0 * (3.0 + PrintCalibrationPlanner.CropMarksMarginMm));
        Assert.Equal(expectedW, regOnlyPlan.ContentWidthMm, 6);
        Assert.Equal(expectedH, regOnlyPlan.ContentHeightMm, 6);

        var bothTicket = regOnlyTicket with { IncludeCropMarks = true };
        PhysicalPrintCalibrationPlan bothPlan = PrintCalibrationPlanner.ComputeCalibrationPlan(page, caps, bothTicket);

        Assert.Equal(regOnlyPlan.ContentWidthMm, bothPlan.ContentWidthMm, 6);
        Assert.Equal(regOnlyPlan.ContentHeightMm, bothPlan.ContentHeightMm, 6);
    }

    [Fact]
    public void ComputeCalibrationPlan_AppliesAndClampsPhysicalOffsetsAndDetectsHardwareClip()
    {
        HardwarePrintCapabilities caps = CreateTestA4Capabilities();
        PageModel card = CreateCardPage();

        var baseTicket = new DirectPrintJobTicket(
            PrinterName: "Test Printer",
            DocumentTitle: "Card");
        PhysicalPrintCalibrationPlan basePlan = PrintCalibrationPlanner.ComputeCalibrationPlan(card, caps, baseTicket);

        var shiftedTicket = baseTicket with { OffsetXMm = 4.5, OffsetYMm = -3.0 };
        PhysicalPrintCalibrationPlan shiftedPlan = PrintCalibrationPlanner.ComputeCalibrationPlan(card, caps, shiftedTicket);

        Assert.Equal(basePlan.ContentPhysicalLeftMm + 4.5, shiftedPlan.ContentPhysicalLeftMm, 6);
        Assert.Equal(basePlan.ContentPhysicalTopMm - 3.0, shiftedPlan.ContentPhysicalTopMm, 6);
        Assert.Equal(
            (int)Math.Round(DomainMath.MmToPx(basePlan.ContentPhysicalLeftMm + 4.5, 300), MidpointRounding.AwayFromZero) - 60,
            shiftedPlan.DestDcLeftPx);
        Assert.Equal(
            (int)Math.Round(DomainMath.MmToPx(basePlan.ContentPhysicalTopMm - 3.0, 300), MidpointRounding.AwayFromZero) - 60,
            shiftedPlan.DestDcTopPx);
        Assert.False(shiftedPlan.ClipsAtHardwareMargins);

        // Offsets outside [-10, +10] clamp cleanly
        PhysicalPrintCalibrationPlan clampedPlan = PrintCalibrationPlanner.ComputeCalibrationPlan(
            card,
            caps,
            baseTicket with { OffsetXMm = 25.0, OffsetYMm = -18.0 });
        Assert.Equal(basePlan.ContentPhysicalLeftMm + 10.0, clampedPlan.ContentPhysicalLeftMm, 6);
        Assert.Equal(basePlan.ContentPhysicalTopMm - 10.0, clampedPlan.ContentPhysicalTopMm, 6);

        // Non-finite offsets are rejected
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PrintCalibrationPlanner.ComputeCalibrationPlan(card, caps, baseTicket with { OffsetXMm = double.NaN }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PrintCalibrationPlanner.ComputeCalibrationPlan(card, caps, baseTicket with { OffsetYMm = double.PositiveInfinity }));

        // Page that fits when centered clips when shifted past printable margin
        // Printable width = 2360 px @ 300 DPI = 199.81 mm; 192 mm wide leaves ~3.9 mm margin each side -> 6 mm shift clips
        PageModel tightFitPage = CreateCardPage(widthMm: 192.0, heightMm: 270.0, bleedMm: 0.0);
        PhysicalPrintCalibrationPlan centeredTight = PrintCalibrationPlanner.ComputeCalibrationPlan(tightFitPage, caps, baseTicket);
        Assert.False(centeredTight.ClipsAtHardwareMargins);

        PhysicalPrintCalibrationPlan shiftedTight = PrintCalibrationPlanner.ComputeCalibrationPlan(
            tightFitPage,
            caps,
            baseTicket with { OffsetXMm = 6.0 });
        Assert.True(shiftedTight.ClipsAtHardwareMargins);
    }

    [Fact]
    public void ComputeCalibrationPlan_FitToPrintableArea_ScalesOversizedPageAndCentersInsidePrintableBounds()
    {
        var caps = new HardwarePrintCapabilities(
            PrinterName: "Asymmetric Printer",
            DpiX: 300,
            DpiY: 300,
            PhysicalWidthPx: 2480,
            PhysicalHeightPx: 3508,
            PhysicalOffsetXPx: 60,
            PhysicalOffsetYPx: 120,
            PrintableWidthPx: 2300,
            PrintableHeightPx: 3200);

        PageModel oversized = CreateCardPage(widthMm: 210.0, heightMm: 297.0, bleedMm: 3.0);

        var actualTicket = new DirectPrintJobTicket(
            PrinterName: "Asymmetric Printer",
            DocumentTitle: "Oversized",
            IncludeBleed: true,
            IncludeCropMarks: true,
            ScaleMode: PrintScaleMode.ActualSize1To1);

        PhysicalPrintCalibrationPlan actualPlan = PrintCalibrationPlanner.ComputeCalibrationPlan(oversized, caps, actualTicket);
        Assert.Equal(1.0, actualPlan.ScaleFactor, 6);
        Assert.True(actualPlan.ClipsAtHardwareMargins);

        PhysicalPrintCalibrationPlan fitPlan = PrintCalibrationPlanner.ComputeCalibrationPlan(
            oversized,
            caps,
            actualTicket with { ScaleMode = PrintScaleMode.FitToPrintableArea });

        Assert.True(fitPlan.ScaleFactor < 1.0);
        Assert.False(fitPlan.ClipsAtHardwareMargins);
        Assert.True(fitPlan.ContentPhysicalLeftMm >= fitPlan.PrintableLeftMm - 0.01);
        Assert.True(fitPlan.ContentPhysicalTopMm >= fitPlan.PrintableTopMm - 0.01);
        Assert.True(fitPlan.ContentPhysicalLeftMm + fitPlan.ContentWidthMm <= fitPlan.PrintableLeftMm + fitPlan.PrintableWidthMm + 0.01);
        Assert.True(fitPlan.ContentPhysicalTopMm + fitPlan.ContentHeightMm <= fitPlan.PrintableTopMm + fitPlan.PrintableHeightMm + 0.01);

        PhysicalPrintCalibrationPlan shiftedFit = PrintCalibrationPlanner.ComputeCalibrationPlan(
            oversized,
            caps,
            actualTicket with { ScaleMode = PrintScaleMode.FitToPrintableArea, OffsetXMm = 8.0 });
        Assert.False(shiftedFit.ClipsAtHardwareMargins);
        Assert.True(shiftedFit.ScaleFactor < fitPlan.ScaleFactor);
        Assert.Equal(shiftedFit.PrintableWidthMm - 16.0, shiftedFit.ContentWidthMm, 6);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(-2, 0)]
    [InlineData(0, 10)]
    [InlineData(2, -10)]
    public void FitToPrintableArea_KeepsCalibratedCentreAndAllEdgesInsidePaper(double x, double y)
    {
        HardwarePrintCapabilities caps = PrintCalibrationPlanner.CreateVirtualA4Capabilities("Virtual");
        PageModel page = CreateCardPage(210, 297, 0);
        var ticket = new DirectPrintJobTicket("Virtual", "A4", OffsetXMm: x, OffsetYMm: y, ScaleMode: PrintScaleMode.FitToPrintableArea);
        PhysicalPrintCalibrationPlan plan = PrintCalibrationPlanner.ComputeCalibrationPlan(page, caps, ticket);

        Assert.False(plan.ClipsAtHardwareMargins);
        Assert.Equal(x, plan.ContentPhysicalLeftMm - plan.PrintableLeftMm + (plan.ContentWidthMm - plan.PrintableWidthMm) / 2, 6);
        Assert.Equal(y, plan.ContentPhysicalTopMm - plan.PrintableTopMm + (plan.ContentHeightMm - plan.PrintableHeightMm) / 2, 6);
        Assert.InRange(plan.DestDcLeftPx, 0, caps.PrintableWidthPx - plan.DestDcWidthPx);
        Assert.InRange(plan.DestDcTopPx, 0, caps.PrintableHeightPx - plan.DestDcHeightPx);
        Assert.Equal(210.0 / 297.0, plan.ContentWidthMm / plan.ContentHeightMm, 6);
    }

    [Fact]
    public void FitToPrintableArea_ImpossibleOffsetKeepsValidPreviewWithWarning()
    {
        HardwarePrintCapabilities caps = CreateTestA4Capabilities() with { PrintableWidthPx = 120 };
        var ticket = new DirectPrintJobTicket("Test Printer", "Card", OffsetXMm: 8, ScaleMode: PrintScaleMode.FitToPrintableArea);
        PhysicalPrintCalibrationPlan plan = PrintCalibrationPlanner.ComputeCalibrationPlan(CreateCardPage(), caps, ticket);
        Assert.True(plan.ClipsAtHardwareMargins);
        Assert.True(plan.ScaleFactor > 0);
        Assert.True(plan.DestDcWidthPx > 0);
    }

    [Fact]
    public void ComputeOutputDimensions_ReturnsConsistentMmAndPxWithBleedAndMarks()
    {
        PageModel page = CreateCardPage(widthMm: 100.0, heightMm: 50.0, bleedMm: 3.0);

        ExportOutputDimensions plain = PrintCalibrationPlanner.ComputeOutputDimensions(page, 300.0);
        Assert.Equal(0.0, plain.BleedMm);
        Assert.Equal(0.0, plain.MarksMarginMm);
        Assert.Equal(100.0, plain.TotalWidthMm, 6);
        Assert.Equal(50.0, plain.TotalHeightMm, 6);
        Assert.Equal(DomainMath.MmToPixelsRounded(100.0, 300.0), plain.WidthPx);
        Assert.Equal(DomainMath.MmToPixelsRounded(50.0, 300.0), plain.HeightPx);

        ExportOutputDimensions full = PrintCalibrationPlanner.ComputeOutputDimensions(
            page,
            600.0,
            includeBleed: true,
            includeCropMarks: false,
            includeRegistrationMarks: true);

        double expectedMmW = 100.0 + (2.0 * (3.0 + PrintCalibrationPlanner.CropMarksMarginMm));
        double expectedMmH = 50.0 + (2.0 * (3.0 + PrintCalibrationPlanner.CropMarksMarginMm));
        Assert.Equal(3.0, full.BleedMm);
        Assert.Equal(PrintCalibrationPlanner.CropMarksMarginMm, full.MarksMarginMm);
        Assert.Equal(expectedMmW, full.TotalWidthMm, 6);
        Assert.Equal(expectedMmH, full.TotalHeightMm, 6);
        Assert.Equal(DomainMath.MmToPixelsRounded(expectedMmW, 600.0), full.WidthPx);
        Assert.Equal(DomainMath.MmToPixelsRounded(expectedMmH, 600.0), full.HeightPx);
    }
}
