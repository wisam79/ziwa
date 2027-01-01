using System.Collections.Immutable;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Ziwa.Application.Pages;
using Ziwa.Application.Printing;
using Ziwa.Domain.Models;
using Ziwa.Domain.Validation;
using static Ziwa.Platform.Windows.Printing.GdiNativeMethods;

namespace Ziwa.Platform.Windows.Printing;

[SupportedOSPlatform("windows")]
public sealed class GdiPrintSpooler : IPrintSpooler
{
    private readonly IPrintPageRasterizer _rasterizer;
    private readonly VirtualPrintSpoolerCore _virtualFallback;

    public GdiPrintSpooler(IPrintPageRasterizer rasterizer)
    {
        _rasterizer = rasterizer ?? throw new ArgumentNullException(nameof(rasterizer));
        _virtualFallback = new VirtualPrintSpoolerCore(rasterizer);
    }

    public IReadOnlyList<PrinterDeviceInfo> EnumeratePrinters()
    {
        var printers = new List<PrinterDeviceInfo>();
        bool hasHardwareDefault = false;

        try
        {
            string? defaultPrinterName = TryGetDefaultPrinterName();
            uint flags = PrinterEnumLocal | PrinterEnumConnections;

            _ = EnumPrintersW(flags, null, 2, IntPtr.Zero, 0, out uint bytesNeeded, out _);
            if (bytesNeeded > 0)
            {
                using SafeGlobalMemoryHandle buffer = SafeGlobalMemoryHandle.Allocate((int)bytesNeeded);
                IntPtr bufferPtr = buffer.DangerousGetHandle();

                if (EnumPrintersW(flags, null, 2, bufferPtr, bytesNeeded, out _, out uint returned) && returned > 0)
                {
                    int structSize = Marshal.SizeOf<PRINTER_INFO_2W>();
                    for (uint i = 0; i < returned; i++)
                    {
                        IntPtr itemPtr = IntPtr.Add(bufferPtr, checked((int)(i * (uint)structSize)));
                        PRINTER_INFO_2W info = Marshal.PtrToStructure<PRINTER_INFO_2W>(itemPtr);
                        string? name = Marshal.PtrToStringUni(info.pPrinterName);
                        if (string.IsNullOrWhiteSpace(name) ||
                            string.Equals(name, PrintCalibrationPlanner.VirtualPrinterName, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        bool isDefault = !string.IsNullOrWhiteSpace(defaultPrinterName) &&
                            string.Equals(name, defaultPrinterName, StringComparison.OrdinalIgnoreCase);
                        if (isDefault)
                        {
                            hasHardwareDefault = true;
                        }

                        printers.Add(new PrinterDeviceInfo(name, isDefault, IsVirtualPreview: false, FormatPrinterStatusAr(info.Status)));
                    }
                }
            }
        }
        catch
        {
        }

        printers.Add(new PrinterDeviceInfo(
            PrintCalibrationPlanner.VirtualPrinterName,
            !hasHardwareDefault,
            IsVirtualPreview: true,
            PrintCalibrationPlanner.VirtualPrinterReadyStatusAr));

        return printers;
    }

    public HardwarePrintCapabilities QueryCapabilities(string printerName, PrintOrientationKind orientation = PrintOrientationKind.Portrait)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(printerName);
        if (IsVirtualPrinter(printerName))
        {
            return _virtualFallback.QueryCapabilities(printerName, orientation);
        }

        using SafeGdiDcHandle hdc = CreateConfiguredPrinterDc(printerName, orientation, copies: null);
        return ReadCapabilitiesFromDc(printerName, hdc);
    }

    public Task<PrintJobSubmissionResult> PrintDocumentAsync(ZiwaDocument document, DirectPrintJobTicket ticket, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(ticket);
        ArgumentException.ThrowIfNullOrWhiteSpace(ticket.PrinterName);
        cancellationToken.ThrowIfCancellationRequested();

        if (document.Pages.IsDefaultOrEmpty)
        {
            throw new InvalidOperationException("Cannot print a document with no pages.");
        }

        return IsVirtualPrinter(ticket.PrinterName)
            ? _virtualFallback.PrintDocumentAsync(document, ticket, cancellationToken)
            : Task.Run(() => PrintDocumentOnGdi(document, ticket, cancellationToken), cancellationToken);
    }

    public bool CancelSpoolJob(string printerName, int spoolJobId)
    {
        if (string.IsNullOrWhiteSpace(printerName) || spoolJobId <= 0) { return false; }
        if (IsVirtualPrinter(printerName)) { return _virtualFallback.CancelSpoolJob(printerName, spoolJobId); }

        if (!OpenPrinterW(printerName, out SafePrinterHandle hPrinter, IntPtr.Zero))
        {
            hPrinter.Dispose();
            return false;
        }

        using (hPrinter)
        {
            return !hPrinter.IsInvalid && SetJobW(hPrinter, (uint)spoolJobId, 0, IntPtr.Zero, JobControlCancel);
        }
    }

    private PrintJobSubmissionResult PrintDocumentOnGdi(ZiwaDocument document, DirectPrintJobTicket ticket, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        int copies = Math.Clamp(ticket.Copies, 1, 999);
        ImmutableArray<int> pageIndices = MultiPageOperations.ResolvePageIndices(document, ticket.PageRange, ticket.SpecificPageIndices);

        // Software collation loop below emits `copies` sets; keep driver dmCopies=1 to prevent copies * copies printing.
        using SafeGdiDcHandle hdc = CreateConfiguredPrinterDc(ticket.PrinterName, ticket.Orientation, copies: 1);
        HardwarePrintCapabilities capabilities = ReadCapabilitiesFromDc(ticket.PrinterName, hdc);

        PrintRasterBuffer Rasterize(PageModel page) => _rasterizer.RasterizePageForGdi(
            page, capabilities.DpiX, capabilities.DpiY,
            ticket.IncludeBleed, ticket.IncludeCropMarks, ticket.IncludeRegistrationMarks, ticket.IncludeCutContour,
            cutContourOffsetMm: document.PrintSettings.CutContourOffsetMm);

        // Validate every sheet before starting the job. For large production runs retain only
        // geometry, not a full printer-resolution bitmap for every sheet in the batch.
        bool streamBatch = ticket.PlannedPrintableAreaMm is not null && pageIndices.Length > 1;
        var preparedPages = new List<(PageModel Page, PrintRasterBuffer? Buffer, PhysicalPrintCalibrationPlan Plan)>(pageIndices.Length);
        foreach (int pageIndex in pageIndices)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PageModel page = document.Pages[pageIndex];
            PhysicalPrintCalibrationPlan plan = PrintCalibrationPlanner.ComputeJobPlan(page, capabilities, ticket);
            preparedPages.Add((page, streamBatch ? null : Rasterize(page), plan));
        }

        var docInfo = new DOCINFOW
        {
            cbSize = Marshal.SizeOf<DOCINFOW>(),
            lpszDocName = string.IsNullOrWhiteSpace(ticket.DocumentTitle) ? "Ziwa Studio Document" : ticket.DocumentTitle,
        };

        int spoolJobId = StartDocW(hdc, ref docInfo);
        if (spoolJobId <= 0)
        {
            throw new InvalidOperationException($"Win32 StartDocW failed for '{ticket.PrinterName}' (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        bool docStarted = true;
        int pagesPrinted = 0;
        try
        {
            for (int copy = 0; copy < copies; copy++)
            {
                foreach (var (page, buffer, plan) in preparedPages)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    PrintRasterBuffer raster = buffer ?? Rasterize(page);
                    cancellationToken.ThrowIfCancellationRequested();
                    if (StartPage(hdc) <= 0)
                    {
                        throw new InvalidOperationException($"Win32 StartPage failed for '{ticket.PrinterName}' (Win32 error {Marshal.GetLastWin32Error()}).");
                    }

                    BlitTopDownBgraToDc(hdc, raster, plan, ticket.PrinterName);

                    if (EndPage(hdc) <= 0)
                    {
                        throw new InvalidOperationException($"Win32 EndPage failed for '{ticket.PrinterName}' (Win32 error {Marshal.GetLastWin32Error()}).");
                    }

                    pagesPrinted++;
                }
            }

            if (EndDoc(hdc) <= 0)
            {
                throw new InvalidOperationException($"Win32 EndDoc failed for '{ticket.PrinterName}' (Win32 error {Marshal.GetLastWin32Error()}).");
            }

            docStarted = false;
        }
        catch
        {
            if (docStarted) { _ = AbortDoc(hdc); }
            throw;
        }

        return new PrintJobSubmissionResult(spoolJobId, pagesPrinted, ticket.PrinterName, preparedPages[0].Plan);
    }

    private static SafeGdiDcHandle CreateConfiguredPrinterDc(string printerName, PrintOrientationKind orientation, int? copies)
    {
        if (!OpenPrinterW(printerName, out SafePrinterHandle hPrinter, IntPtr.Zero) || hPrinter.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            hPrinter.Dispose();
            throw new InvalidOperationException($"Win32 OpenPrinterW failed for '{printerName}' (Win32 error {err}).");
        }

        using (hPrinter)
        {
            int devModeBytes = DocumentPropertiesW(IntPtr.Zero, hPrinter, printerName, IntPtr.Zero, IntPtr.Zero, 0);
            if (devModeBytes <= 0)
            {
                throw new InvalidOperationException($"Win32 DocumentPropertiesW size query failed for '{printerName}' (Win32 error {Marshal.GetLastWin32Error()}).");
            }

            using SafeGlobalMemoryHandle devModeMem = SafeGlobalMemoryHandle.Allocate(devModeBytes);
            IntPtr devModePtr = devModeMem.DangerousGetHandle();
            if (DocumentPropertiesW(IntPtr.Zero, hPrinter, printerName, devModePtr, IntPtr.Zero, DmOutBuffer) < 0)
            {
                throw new InvalidOperationException($"Win32 DocumentPropertiesW read failed for '{printerName}' (Win32 error {Marshal.GetLastWin32Error()}).");
            }

            uint dmFields = unchecked((uint)Marshal.ReadInt32(devModePtr, DmFieldsOffset)) | DmOrientation;
            Marshal.WriteInt16(devModePtr, DmOrientationOffset, orientation == PrintOrientationKind.Landscape ? DmOrientLandscape : DmOrientPortrait);
            if (copies is int copyCount)
            {
                dmFields |= DmCopies;
                Marshal.WriteInt16(devModePtr, DmCopiesOffset, (short)Math.Clamp(copyCount, 1, 999));
            }

            Marshal.WriteInt32(devModePtr, DmFieldsOffset, unchecked((int)dmFields));
            if (DocumentPropertiesW(IntPtr.Zero, hPrinter, printerName, devModePtr, devModePtr, DmInBuffer | DmOutBuffer) < 0)
            {
                throw new InvalidOperationException($"Win32 DocumentPropertiesW apply failed for '{printerName}' (Win32 error {Marshal.GetLastWin32Error()}).");
            }

            SafeGdiDcHandle hdc = CreateDCW("WINSPOOL", printerName, null, devModePtr);
            if (hdc.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                hdc.Dispose();
                throw new InvalidOperationException($"Win32 CreateDCW failed for '{printerName}' (Win32 error {err}).");
            }

            return hdc;
        }
    }

    private static HardwarePrintCapabilities ReadCapabilitiesFromDc(string printerName, SafeGdiDcHandle hdc)
    {
        int dpiX = GetDeviceCaps(hdc, LogPixelsX);
        int dpiY = GetDeviceCaps(hdc, LogPixelsY);
        int physicalWidthPx = GetDeviceCaps(hdc, PhysicalWidth);
        int physicalHeightPx = GetDeviceCaps(hdc, PhysicalHeight);
        int physicalOffsetXPx = GetDeviceCaps(hdc, PhysicalOffsetX);
        int physicalOffsetYPx = GetDeviceCaps(hdc, PhysicalOffsetY);
        int printableWidthPx = GetDeviceCaps(hdc, HorzRes);
        int printableHeightPx = GetDeviceCaps(hdc, VertRes);

        if (!SchemaValidator.IsFinitePositive(dpiX) || !SchemaValidator.IsFinitePositive(dpiY) ||
            !SchemaValidator.IsFinitePositive(physicalWidthPx) || !SchemaValidator.IsFinitePositive(physicalHeightPx) ||
            !SchemaValidator.IsFinitePositive(printableWidthPx) || !SchemaValidator.IsFinitePositive(printableHeightPx) ||
            physicalOffsetXPx < 0 || physicalOffsetYPx < 0)
        {
            throw new InvalidOperationException($"Win32 GetDeviceCaps returned invalid capabilities for '{printerName}' (Win32 error {Marshal.GetLastWin32Error()}).");
        }

        return new HardwarePrintCapabilities(printerName, dpiX, dpiY, physicalWidthPx, physicalHeightPx, physicalOffsetXPx, physicalOffsetYPx, printableWidthPx, printableHeightPx);
    }

    private static void BlitTopDownBgraToDc(SafeGdiDcHandle hdc, PrintRasterBuffer raster, PhysicalPrintCalibrationPlan plan, string printerName)
    {
        var bmi = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = raster.WidthPx,
            biHeight = -raster.HeightPx,
            biPlanes = 1,
            biBitCount = 32,
            biCompression = BiRgb,
            biSizeImage = (uint)raster.BgraTopDownBytes.Length,
        };

        var pinned = GCHandle.Alloc(raster.BgraTopDownBytes, GCHandleType.Pinned);
        try
        {
            int scanLines = StretchDIBits(
                hdc, plan.DestDcLeftPx, plan.DestDcTopPx, plan.DestDcWidthPx, plan.DestDcHeightPx,
                0, 0, raster.WidthPx, raster.HeightPx, pinned.AddrOfPinnedObject(), ref bmi, DibRgbColors, SrcCopy);
            if (scanLines <= 0)
            {
                throw new InvalidOperationException($"Win32 StretchDIBits failed for '{printerName}' (Win32 error {Marshal.GetLastWin32Error()}).");
            }
        }
        finally
        {
            pinned.Free();
        }
    }

    private static bool IsVirtualPrinter(string printerName) =>
        string.Equals(printerName, PrintCalibrationPlanner.VirtualPrinterName, StringComparison.Ordinal);

    private static string? TryGetDefaultPrinterName()
    {
        int charCount = 0;
        _ = GetDefaultPrinterW(null, ref charCount);
        if (charCount <= 0) { return null; }
        char[] buffer = new char[charCount];
        return GetDefaultPrinterW(buffer, ref charCount) && charCount > 1
            ? new string(buffer, 0, charCount - 1).TrimEnd('\0')
            : null;
    }

    private static string FormatPrinterStatusAr(uint status)
    {
        if (status == 0) { return "جاهزة"; }
        if ((status & PrinterStatusOffline) != 0) { return "غير متصلة"; }
        if ((status & PrinterStatusPaperJam) != 0) { return "انحشار ورق"; }
        if ((status & PrinterStatusPaperOut) != 0) { return "نفاد الورق"; }
        if ((status & PrinterStatusError) != 0) { return "خطأ في الطابعة"; }
        if ((status & PrinterStatusPaused) != 0) { return "متوقفة مؤقتاً"; }
        if ((status & PrinterStatusPrinting) != 0) { return "جاري الطباعة"; }
        return "جاهزة";
    }
}
