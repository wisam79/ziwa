using System.Collections.Immutable;
using Ziwa.Application.Pages;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Validation;

namespace Ziwa.Application.Printing;

public static class PrintCalibrationPlanner
{
    public const string VirtualPrinterName = "طابعة زِيوا الافتراضية";
    public const string VirtualPrinterReadyStatusAr = "جاهزة للمعاينة";
    public const double CropMarksMarginMm = PrePressMediaMath.DefaultMarksMarginMm;
    public const double MinOffsetMm = -10.0;
    public const double MaxOffsetMm = 10.0;

    public static ExportOutputDimensions ComputeOutputDimensions(
        PageModel page,
        double dpi,
        bool includeBleed = false,
        bool includeCropMarks = false,
        bool includeRegistrationMarks = false) =>
        PrePressMediaMath.ComputeOutputDimensions(page, dpi, includeBleed, includeCropMarks, includeRegistrationMarks);

    public static HardwarePrintCapabilities CreateVirtualA4Capabilities(
        string printerName,
        PrintOrientationKind orientation = PrintOrientationKind.Portrait,
        bool borderless = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(printerName);

        const int dpi = 300;
        const int portraitWidthPx = 2480;
        const int portraitHeightPx = 3508;

        int physicalWidthPx = orientation == PrintOrientationKind.Landscape ? portraitHeightPx : portraitWidthPx;
        int physicalHeightPx = orientation == PrintOrientationKind.Landscape ? portraitWidthPx : portraitHeightPx;
        int offsetPx = borderless ? 0 : 50;
        int printableWidthPx = physicalWidthPx - (offsetPx * 2);
        int printableHeightPx = physicalHeightPx - (offsetPx * 2);

        return new HardwarePrintCapabilities(
            PrinterName: printerName,
            DpiX: dpi,
            DpiY: dpi,
            PhysicalWidthPx: physicalWidthPx,
            PhysicalHeightPx: physicalHeightPx,
            PhysicalOffsetXPx: offsetPx,
            PhysicalOffsetYPx: offsetPx,
            PrintableWidthPx: printableWidthPx,
            PrintableHeightPx: printableHeightPx);
    }

    public static PhysicalPrintCalibrationPlan ComputeCalibrationPlan(
        PageModel page,
        HardwarePrintCapabilities capabilities,
        DirectPrintJobTicket ticket)
    {
        ValidateCalibrationInputs(page, capabilities, ticket);

        double offsetXMm = Math.Clamp(ticket.OffsetXMm, MinOffsetMm, MaxOffsetMm);
        double offsetYMm = Math.Clamp(ticket.OffsetYMm, MinOffsetMm, MaxOffsetMm);

        ExportOutputDimensions natural = PrePressMediaMath.ComputeOutputDimensions(
            page,
            Math.Max(capabilities.DpiX, capabilities.DpiY),
            ticket.IncludeBleed,
            ticket.IncludeCropMarks,
            ticket.IncludeRegistrationMarks);

        double printableLeftMm = ticket.Borderless ? 0.0 : capabilities.UnprintableLeftMm;
        double printableTopMm = ticket.Borderless ? 0.0 : capabilities.UnprintableTopMm;
        double printableWidthMm = ticket.Borderless ? capabilities.PhysicalWidthMm : capabilities.PrintableWidthMm;
        double printableHeightMm = ticket.Borderless ? capabilities.PhysicalHeightMm : capabilities.PrintableHeightMm;

        double scaleFactor;
        double contentWidthMm;
        double contentHeightMm;
        double baseLeftMm;
        double baseTopMm;

        bool cannotFit = false;
        if (ticket.ScaleMode == PrintScaleMode.FitToPrintableArea)
        {
            // The closer edge limits both halves of the page around the calibrated centre.
            double availableWidthMm = printableWidthMm - 2.0 * Math.Abs(offsetXMm);
            double availableHeightMm = printableHeightMm - 2.0 * Math.Abs(offsetYMm);
            cannotFit = availableWidthMm <= 0.0 || availableHeightMm <= 0.0;
            if (cannotFit)
            {
                // Preserve a valid preview and warn if the centre itself is outside the sheet.
                availableWidthMm = printableWidthMm;
                availableHeightMm = printableHeightMm;
            }

            scaleFactor = Math.Min(
                availableWidthMm / natural.TotalWidthMm,
                availableHeightMm / natural.TotalHeightMm);
            contentWidthMm = natural.TotalWidthMm * scaleFactor;
            contentHeightMm = natural.TotalHeightMm * scaleFactor;
            baseLeftMm = printableLeftMm + ((printableWidthMm - contentWidthMm) * 0.5);
            baseTopMm = printableTopMm + ((printableHeightMm - contentHeightMm) * 0.5);
        }
        else
        {
            scaleFactor = 1.0;
            contentWidthMm = natural.TotalWidthMm;
            contentHeightMm = natural.TotalHeightMm;
            baseLeftMm = (capabilities.PhysicalWidthMm - contentWidthMm) * 0.5;
            baseTopMm = (capabilities.PhysicalHeightMm - contentHeightMm) * 0.5;
        }

        double leftMm = baseLeftMm + offsetXMm;
        double topMm = baseTopMm + offsetYMm;

        int effOffsetX = capabilities.PhysicalOffsetXPx;
        int effOffsetY = capabilities.PhysicalOffsetYPx;

        int destDcLeftPx = (int)Math.Round(DomainMath.MmToPx(leftMm, capabilities.DpiX), MidpointRounding.AwayFromZero) - effOffsetX;
        int destDcTopPx = (int)Math.Round(DomainMath.MmToPx(topMm, capabilities.DpiY), MidpointRounding.AwayFromZero) - effOffsetY;
        int destDcWidthPx = DomainMath.MmToPixelsRounded(contentWidthMm, capabilities.DpiX);
        int destDcHeightPx = DomainMath.MmToPixelsRounded(contentHeightMm, capabilities.DpiY);

        bool clips = cannotFit || (!ticket.Borderless &&
            (leftMm < printableLeftMm - 0.05 ||
             topMm < printableTopMm - 0.05 ||
             (leftMm + contentWidthMm) > (printableLeftMm + printableWidthMm + 0.05) ||
             (topMm + contentHeightMm) > (printableTopMm + printableHeightMm + 0.05)));

        var plan = new PhysicalPrintCalibrationPlan(
            SheetWidthMm: capabilities.PhysicalWidthMm,
            SheetHeightMm: capabilities.PhysicalHeightMm,
            PrintableLeftMm: printableLeftMm,
            PrintableTopMm: printableTopMm,
            PrintableWidthMm: printableWidthMm,
            PrintableHeightMm: printableHeightMm,
            ContentPhysicalLeftMm: leftMm,
            ContentPhysicalTopMm: topMm,
            ContentWidthMm: contentWidthMm,
            ContentHeightMm: contentHeightMm,
            DestDcLeftPx: destDcLeftPx,
            DestDcTopPx: destDcTopPx,
            DestDcWidthPx: destDcWidthPx,
            DestDcHeightPx: destDcHeightPx,
            ClipsAtHardwareMargins: clips,
            ScaleFactor: scaleFactor);

        // Production sheets leave hardware margins blank. Only the planned region must fit.
        if (ticket.PlannedPrintableAreaMm is { } expected)
        {
            bool changed = ticket.ScaleMode != PrintScaleMode.ActualSize1To1 || ticket.IncludeBleed ||
                ticket.IncludeCropMarks || ticket.IncludeRegistrationMarks || ticket.IncludeCutContour ||
                SmartPrintSheets.PrintableArea(page, plan) != expected;
            return plan with { ClipsAtHardwareMargins = changed };
        }

        return plan;
    }

    public static PhysicalPrintCalibrationPlan ComputeJobPlan(PageModel page, HardwarePrintCapabilities capabilities, DirectPrintJobTicket ticket)
    {
        PhysicalPrintCalibrationPlan plan = ComputeCalibrationPlan(page, capabilities, ticket);
        if (ticket.PlannedPrintableAreaMm is not null && plan.ClipsAtHardwareMargins)
        {
            throw new InvalidOperationException("تغيّرت مساحة الطابعة — أعد التوزيع قبل الطباعة.");
        }

        return plan;
    }

    private static void ValidateCalibrationInputs(
        PageModel page,
        HardwarePrintCapabilities capabilities,
        DirectPrintJobTicket ticket)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(capabilities);
        ArgumentNullException.ThrowIfNull(ticket);

        SchemaValidator.AssertFinitePositive(page.WidthMm, nameof(page.WidthMm));
        SchemaValidator.AssertFinitePositive(page.HeightMm, nameof(page.HeightMm));
        if (!SchemaValidator.IsFiniteNonNegative(page.BleedMm))
        {
            throw new ArgumentOutOfRangeException(nameof(page.BleedMm), page.BleedMm, "Bleed must be finite and >= 0.");
        }

        SchemaValidator.AssertFinitePositive(capabilities.DpiX, nameof(capabilities.DpiX));
        SchemaValidator.AssertFinitePositive(capabilities.DpiY, nameof(capabilities.DpiY));
        SchemaValidator.AssertFinitePositive(capabilities.PhysicalWidthPx, nameof(capabilities.PhysicalWidthPx));
        SchemaValidator.AssertFinitePositive(capabilities.PhysicalHeightPx, nameof(capabilities.PhysicalHeightPx));
        SchemaValidator.AssertFinitePositive(capabilities.PrintableWidthPx, nameof(capabilities.PrintableWidthPx));
        SchemaValidator.AssertFinitePositive(capabilities.PrintableHeightPx, nameof(capabilities.PrintableHeightPx));
        if (capabilities.PhysicalOffsetXPx < 0 || capabilities.PhysicalOffsetYPx < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(capabilities), "Physical printer offsets cannot be negative.");
        }

        if (!double.IsFinite(ticket.OffsetXMm))
        {
            throw new ArgumentOutOfRangeException(nameof(ticket), ticket.OffsetXMm, "OffsetXMm must be finite.");
        }

        if (!double.IsFinite(ticket.OffsetYMm))
        {
            throw new ArgumentOutOfRangeException(nameof(ticket), ticket.OffsetYMm, "OffsetYMm must be finite.");
        }
    }
}

public sealed class VirtualPrintSpoolerCore : IPrintSpooler
{
    private readonly IPrintPageRasterizer _rasterizer;
    private int _nextJobId;
    private int _lastSpoolJobId;

    public VirtualPrintSpoolerCore(IPrintPageRasterizer rasterizer)
    {
        _rasterizer = rasterizer ?? throw new ArgumentNullException(nameof(rasterizer));
    }

    public IReadOnlyList<PrinterDeviceInfo> EnumeratePrinters()
    {
        return
        [
            new PrinterDeviceInfo(
                PrintCalibrationPlanner.VirtualPrinterName,
                IsDefault: true,
                IsVirtualPreview: true,
                StatusTextAr: PrintCalibrationPlanner.VirtualPrinterReadyStatusAr),
        ];
    }

    public HardwarePrintCapabilities QueryCapabilities(
        string printerName,
        PrintOrientationKind orientation = PrintOrientationKind.Portrait)
    {
        return PrintCalibrationPlanner.CreateVirtualA4Capabilities(ResolvePrinterName(printerName), orientation);
    }

    public Task<PrintJobSubmissionResult> PrintDocumentAsync(
        ZiwaDocument document,
        DirectPrintJobTicket ticket,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(ticket);
        cancellationToken.ThrowIfCancellationRequested();

        if (document.Pages.IsDefaultOrEmpty)
        {
            throw new InvalidOperationException("Cannot print a document with no pages.");
        }

        string effectivePrinterName = ResolvePrinterName(ticket.PrinterName);

        HardwarePrintCapabilities capabilities = PrintCalibrationPlanner.CreateVirtualA4Capabilities(
            effectivePrinterName,
            ticket.Orientation,
            ticket.Borderless);

        ImmutableArray<int> pageIndices = MultiPageOperations.ResolvePageIndices(
            document,
            ticket.PageRange,
            ticket.SpecificPageIndices);

        int copies = Math.Clamp(ticket.Copies, 1, 999);
        PhysicalPrintCalibrationPlan? firstPagePlan = null;

        foreach (int pageIndex in pageIndices)
        {
            cancellationToken.ThrowIfCancellationRequested();

            PageModel page = document.Pages[pageIndex];
            PhysicalPrintCalibrationPlan plan = PrintCalibrationPlanner.ComputeJobPlan(page, capabilities, ticket);
            firstPagePlan ??= plan;

            _ = _rasterizer.RasterizePageForGdi(
                page,
                capabilities.DpiX,
                capabilities.DpiY,
                ticket.IncludeBleed,
                ticket.IncludeCropMarks,
                ticket.IncludeRegistrationMarks,
                ticket.IncludeCutContour,
                cutContourOffsetMm: document.PrintSettings.CutContourOffsetMm);
        }

        cancellationToken.ThrowIfCancellationRequested();

        int spoolJobId = Interlocked.Increment(ref _nextJobId);
        Volatile.Write(ref _lastSpoolJobId, spoolJobId);

        int pagesPrinted = pageIndices.Length * copies;
        return Task.FromResult(new PrintJobSubmissionResult(
            SpoolJobId: spoolJobId,
            PagesPrinted: pagesPrinted,
            PrinterName: effectivePrinterName,
            FirstPagePlan: firstPagePlan!));
    }

    public bool CancelSpoolJob(string printerName, int spoolJobId)
    {
        // Virtual print jobs complete synchronously before PrintDocumentAsync returns. Keep only
        // the latest id so canceling the last job succeeds once without retaining unbounded state.
        if (spoolJobId <= 0)
        {
            return false;
        }

        return Interlocked.CompareExchange(ref _lastSpoolJobId, 0, spoolJobId) == spoolJobId;
    }

    private static string ResolvePrinterName(string? printerName) =>
        string.IsNullOrWhiteSpace(printerName)
            ? PrintCalibrationPlanner.VirtualPrinterName
            : printerName;
}
