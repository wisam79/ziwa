using Avalonia.Controls.Notifications;
using SkiaSharp;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Printing;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Rendering.PrePress;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private DirectPrintJobTicket BuildCurrentDirectPrintTicket(string? printerName = null) =>
        new(
            PrinterName: printerName ?? SelectedPrinter?.PrinterName ?? PrintCalibrationPlanner.VirtualPrinterName,
            DocumentTitle: Document.Title,
            Orientation: SelectedPrintOrientation,
            Copies: Math.Clamp(PrintCopies, 1, 99),
            Borderless: PrintBorderless,
            IncludeBleed: PrintIncludeBleed,
            IncludeCropMarks: PrintIncludeCropMarks,
            PageRange: IsSmartPrintRangeActive ? ExportPageRangeKind.SpecificPages :
                PrintAllPages ? ExportPageRangeKind.AllPages : ExportPageRangeKind.ActivePageOnly,
            SpecificPageIndices: _smartPrintRange?.Indices ?? default,
            IncludeRegistrationMarks: PrintIncludeRegistrationMarks,
            IncludeCutContour: PrintIncludeCutContour,
            OffsetXMm: PrintOffsetXMm,
            OffsetYMm: PrintOffsetYMm,
            ScaleMode: SelectedPrintScaleMode,
            PlannedPrintableAreaMm: _smartPrintRange?.Paper.PrintableArea);

    private void UpdateExportOutputDimensionsBadge()
    {
        ExportOutputDimensions dims = PrintCalibrationPlanner.ComputeOutputDimensions(
            ActivePage,
            CurrentExportDpi,
            PrintIncludeBleed,
            PrintIncludeCropMarks,
            PrintIncludeRegistrationMarks);

        ExportOutputDimensionsBadgeText =
            $"{dims.WidthPx}×{dims.HeightPx} px · {dims.TotalWidthMm:0.#}×{dims.TotalHeightMm:0.#} mm @ {dims.Dpi:0} DPI";
    }

    private void RefreshPrintCalibrationAndPreview()
    {
        if (_isSyncingPrintOptions || !ValidateSmartPrintRange())
        {
            return;
        }

        if (_smartPrintRange is { } batch)
        {
            SyncSmartPrintGeometry(batch, restore: false);
        }

        UpdateExportOutputDimensionsBadge();

        string printerName = SelectedPrinter?.PrinterName ?? PrintCalibrationPlanner.VirtualPrinterName;
        HardwarePrintCapabilities capabilities = ResolvePrintCapabilities(printerName);
        DirectPrintJobTicket ticket = BuildCurrentDirectPrintTicket(printerName);
        PhysicalPrintCalibrationPlan plan = PrintCalibrationPlanner.ComputeCalibrationPlan(ActivePage, capabilities, ticket);
        HasHardwareMarginClipWarning = plan.ClipsAtHardwareMargins;
        PrintCalibrationSummaryText = FormatCalibrationSummary(plan, capabilities, ticket);
        UpdatePrintSheetPreview(plan, ticket);
    }

    private HardwarePrintCapabilities ResolvePrintCapabilities(string printerName, PrintOrientationKind? orientation = null)
    {
        PrintOrientationKind direction = orientation ?? SelectedPrintOrientation;
        try
        {
            return _printSpooler is not null && printerName != PrintCalibrationPlanner.VirtualPrinterName
                ? _printSpooler.QueryCapabilities(printerName, direction)
                : PrintCalibrationPlanner.CreateVirtualA4Capabilities(printerName, direction, PrintBorderless);
        }
        catch (Exception ex) when (orientation is null)
        {
            HardwarePrintCapabilities fallback = PrintCalibrationPlanner.CreateVirtualA4Capabilities(
                printerName,
                direction,
                PrintBorderless);
            StatusMessage = $"تعذر قراءة المقاسات — افتراضي ({ex.Message})";
            return fallback;
        }
    }

    private string FormatCalibrationSummary(
        PhysicalPrintCalibrationPlan plan,
        HardwarePrintCapabilities capabilities,
        DirectPrintJobTicket ticket)
    {
        static string Ltr(string value) => $"\u200E{value}\u200E";

        string scaleText = ticket.ScaleMode == PrintScaleMode.FitToPrintableArea
            ? $"ملاءمة ({Ltr($"{plan.ScaleFactor * 100.0:0.#}%")})"
            : Ltr("1:1");
        string offsetText = HasNonZeroPrintOffset
            ? $" · إزاحة {Ltr($"({PrintOffsetXMm:+0.#;-0.#;0}, {PrintOffsetYMm:+0.#;-0.#;0})")} مم"
            : string.Empty;

        return
            $"الورقة: {Ltr($"{plan.SheetWidthMm:0.#}×{plan.SheetHeightMm:0.#}")} مم · " +
            $"المحتوى ({scaleText}): {Ltr($"{plan.ContentWidthMm:0.#}×{plan.ContentHeightMm:0.#}")} مم\n" +
            $"عند {Ltr($"({plan.ContentPhysicalLeftMm:0.#}, {plan.ContentPhysicalTopMm:0.#})")} مم{offsetText} · " +
            $"{Ltr($"{capabilities.DpiX}×{capabilities.DpiY}")} DPI" +
            (ticket.Borderless && !plan.CoversEntireSheet ? " · هوامش الطابعة مفروضة" : string.Empty);
    }

    private void UpdatePrintSheetPreview(PhysicalPrintCalibrationPlan plan, DirectPrintJobTicket ticket)
    {
        if (!IsPrintDialogOpen)
        {
            return;
        }

        ZiwaDocument documentSnapshot = Document;
        var spec = new PrintSheetPreviewSpec(
            SheetWidthMm: plan.SheetWidthMm,
            SheetHeightMm: plan.SheetHeightMm,
            PrintableLeftMm: plan.PrintableLeftMm,
            PrintableTopMm: plan.PrintableTopMm,
            PrintableWidthMm: plan.PrintableWidthMm,
            PrintableHeightMm: plan.PrintableHeightMm,
            ContentPhysicalLeftMm: plan.ContentPhysicalLeftMm,
            ContentPhysicalTopMm: plan.ContentPhysicalTopMm,
            ContentWidthMm: plan.ContentWidthMm,
            ContentHeightMm: plan.ContentHeightMm,
            Borderless: plan.CoversEntireSheet,
            IncludeBleed: ticket.IncludeBleed,
            IncludeCropMarks: ticket.IncludeCropMarks,
            IncludeRegistrationMarks: ticket.IncludeRegistrationMarks,
            IncludeCutContour: ticket.IncludeCutContour,
            ClipsAtHardwareMargins: plan.ClipsAtHardwareMargins,
            PreviewDpi: 150.0,
            CutContourOffsetMm: documentSnapshot.PrintSettings.CutContourOffsetMm);

        SKBitmap nextBmp = PrintSheetPreviewRenderer.RenderSheetPreviewBitmap(SceneRenderer, documentSnapshot.ActivePage, spec, maxEdgePx: 720);
        SKBitmap? oldBmp = _printSheetPreviewBitmap;
        _printSheetPreviewBitmap = nextBmp;
        OnPropertyChanged(nameof(PrintSheetPreviewBitmap));
        DisposeBitmapAfterCompositorPass(oldBmp);
    }

    private void ReleasePrintPreviewBitmap()
    {
        SKBitmap? oldBmp = _printSheetPreviewBitmap;
        if (oldBmp is null)
        {
            return;
        }

        _printSheetPreviewBitmap = null;
        OnPropertyChanged(nameof(PrintSheetPreviewBitmap));
        DisposeBitmapAfterCompositorPass(oldBmp);
    }

    private async Task RunPrintExportOperationAsync(
        string busyMessageAr,
        string cancelledMessageAr,
        Func<CancellationToken, Task> operation,
        CancellationToken externalCt)
    {
        if (!CanExecutePrintOrExport || !ValidateSmartPrintRange())
        {
            return;
        }

        long attemptId = Interlocked.Increment(ref _printExportOperationAttemptId);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
        _printExportOperationCts = linkedCts;
        IsPrintExportBusy = true;
        PrintExportBusyStatusText = busyMessageAr;

        try
        {
            await operation(linkedCts.Token);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = cancelledMessageAr;
            ShowToast("إلغاء العملية", cancelledMessageAr, NotificationType.Information);
        }
        catch (Exception ex)
        {
            _appLogger?.LogError("PrintExport", $"Print/export operation failed: {ex.Message}", ex);
            StatusMessage = $"تعذّر إتمام العملية: {ex.Message}";
            ShowToast("الطباعة والتصدير", StatusMessage, NotificationType.Error);
        }
        finally
        {
            if (_printExportOperationAttemptId == attemptId)
            {
                _printExportOperationCts = null;
                IsPrintExportBusy = false;
                PrintExportBusyStatusText = string.Empty;
            }
        }
    }

    private async Task ExecuteDirectPrintCoreAsync(CancellationToken ct)
    {
        if (_printSpooler is null)
        {
            StatusMessage = "الطباعة المباشرة غير مهيأة";
            return;
        }

        string printerName = SelectedPrinter?.PrinterName ?? PrintCalibrationPlanner.VirtualPrinterName;
        DirectPrintJobTicket ticket = BuildCurrentDirectPrintTicket(printerName);
        ZiwaDocument documentSnapshot = Document;

        await RunPrintExportOperationAsync(
            $"جارٍ إرسال الطباعة إلى {printerName}...",
            "تم إلغاء عملية الطباعة",
            async token =>
            {
                PrintJobSubmissionResult result = await _printSpooler.PrintDocumentAsync(documentSnapshot, ticket, token);
                LastSpoolPrinterName = result.PrinterName;
                LastSpoolJobId = result.SpoolJobId;
                StatusMessage = $"مهمة #{result.SpoolJobId} ({result.PagesPrinted} صفحة): {result.PrinterName}";
                ShowToast("الطباعة المباشرة", StatusMessage, NotificationType.Success);
            },
            ct);
    }

    private Task<T> RunExportWorkerAsync<T>(Func<Task<T>> export, CancellationToken token)
    {
        // The export service reads the workspace at entry, not when the job is queued.
        ZiwaDocument? batchDocument = IsSmartPrintRangeActive ? Document : null;
        return Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            if (batchDocument is not null && !ReferenceEquals(batchDocument, Document))
            {
                throw new OperationCanceledException(token);
            }

            return export();
        }, token);
    }

    private async Task ExportVectorPdfCoreAsync(CancellationToken ct)
    {
        string? outputPath = await ResolveExportDestinationAsync(
            "ziwa-export.pdf",
            Document.Title,
            "pdf",
            "مستند PDF متجه",
            ct);
        if (outputPath is null)
        {
            return;
        }

        double dpi = CurrentExportDpi;
        DirectPrintJobTicket ticket = BuildCurrentDirectPrintTicket();

        await RunPrintExportOperationAsync(
            "جارٍ تصدير مستند Vector PDF المتجه...",
            "تم إلغاء تصدير PDF",
            async token =>
            {
                ExportArtifactResult result = await RunExportWorkerAsync(
                    () => _exportService.ExportVectorPdfAsync(
                        outputPath,
                        dpi,
                        pageRange: ticket.PageRange,
                        specificPageIndices: ticket.SpecificPageIndices,
                        includeBleed: ticket.IncludeBleed,
                        includeCropMarks: ticket.IncludeCropMarks,
                        includeRegistrationMarks: ticket.IncludeRegistrationMarks,
                        includeCutContour: ticket.IncludeCutContour,
                        cancellationToken: token),
                    token);

                LastExportedFilePath = string.IsNullOrWhiteSpace(result.FilePath) ? outputPath : result.FilePath;
                StatusMessage = $"تم تصدير PDF ({result.ByteLength} بايت)";
                ShowToast("تصدير PDF", StatusMessage, NotificationType.Success);
            },
            ct);
    }

    private async Task ExportCmykTiffCoreAsync(CancellationToken ct)
    {
        if (SelectedCmykProfile == CmykProfileKind.CustomIcc && string.IsNullOrWhiteSpace(CustomIccFilePath))
        {
            StatusMessage = "اختر ملف ICC أولاً";
            ShowToast("تصدير CMYK TIFF", StatusMessage, NotificationType.Warning);
            return;
        }

        string? outputPath = await ResolveExportDestinationAsync(
            "ziwa-export-cmyk.tiff",
            Document.Title,
            "tiff",
            "صورة طباعية CMYK TIFF",
            ct);
        if (outputPath is null)
        {
            return;
        }

        double dpi = CurrentExportDpi;
        CmykProfileKind profileKind = SelectedCmykProfile;
        string? customIccPath = profileKind == CmykProfileKind.CustomIcc ? CustomIccFilePath : null;
        DirectPrintJobTicket ticket = BuildCurrentDirectPrintTicket();

        await RunPrintExportOperationAsync(
            "جارٍ تصيير وتحويل CMYK TIFF...",
            "تم إلغاء تصدير CMYK TIFF",
            async token =>
            {
                ExportArtifactResult result = await RunExportWorkerAsync(
                    () => _exportService.ExportActivePageCmykTiffAsync(
                        outputPath,
                        dpi,
                        profileKind: profileKind,
                        customIccFilePath: customIccPath,
                        includeBleed: ticket.IncludeBleed,
                        includeCropMarks: ticket.IncludeCropMarks,
                        includeRegistrationMarks: ticket.IncludeRegistrationMarks,
                        includeCutContour: ticket.IncludeCutContour,
                        cancellationToken: token),
                    token);

                LastExportedFilePath = string.IsNullOrWhiteSpace(result.FilePath) ? outputPath : result.FilePath;
                StatusMessage = $"تم تصدير CMYK TIFF ({result.PixelWidth}×{result.PixelHeight} px)";
                ShowToast("تصدير CMYK TIFF", StatusMessage, NotificationType.Success);
            },
            ct);
    }

    private bool _isPickingExportDestination;

    private async Task<string?> ResolveExportDestinationAsync(
        string defaultFileName,
        string suggestedBaseName,
        string extension,
        string fileTypeLabel,
        CancellationToken ct)
    {
        if (IsPrintExportBusy || _isPickingExportDestination)
        {
            StatusMessage = "عملية طباعة أو تصدير جارية بالفعل";
            return null;
        }

        if (IsInlineTextEditOpen || !ValidateSmartPrintRange())
        {
            return null;
        }

        SmartPrintRange? batch = _smartPrintRange;
        var target = Document;
        long generation = _session.Generation;
        _isPickingExportDestination = true;
        NotifyPrintAvailability();
        try
        {
            string? path = await ResolveExportDestinationCoreAsync(defaultFileName, suggestedBaseName, extension, fileTypeLabel, ct);
            return !IsInlineTextEditOpen && generation == _session.Generation && ReferenceEquals(target, Document) &&
                ReferenceEquals(batch, _smartPrintRange) && ValidateSmartPrintRange() ? path : null;
        }
        finally
        {
            _isPickingExportDestination = false;
            NotifyPrintAvailability();
        }
    }

    private async Task<string?> ResolveExportDestinationCoreAsync(
        string defaultFileName,
        string suggestedBaseName,
        string extension,
        string fileTypeLabel,
        CancellationToken ct)
    {
        if (_dialogs is { CanPickExportSavePath: true })
        {
            string safeBase = SanitizeExportFileName(suggestedBaseName);
            string? picked = await _dialogs.PickSaveExportAsync(
                $"{safeBase}.{extension}",
                extension,
                fileTypeLabel,
                ct);
            if (string.IsNullOrWhiteSpace(picked))
            {
                StatusMessage = "تم إلغاء التصدير";
                return null;
            }

            return picked;
        }

        string exportDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ZiwaStudio",
            "Exports");
        return Path.Combine(exportDir, defaultFileName);
    }

    private static string SanitizeExportFileName(string title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return "ziwa-design";
        }

        char[] invalid = Path.GetInvalidFileNameChars();
        string cleaned = new string(title.Trim().Select(c => invalid.Contains(c) ? '-' : c).ToArray());
        return string.IsNullOrWhiteSpace(cleaned) ? "ziwa-design" : cleaned;
    }

    private async Task ExportRasterCoreAsync(bool asJpeg, CancellationToken ct)
    {
        string ext = asJpeg ? "jpg" : "png";
        string label = asJpeg ? "صورة JPEG" : "صورة PNG";
        string? outputPath = await ResolveExportDestinationAsync(
            $"ziwa-export.{ext}",
            Document.Title,
            ext,
            label,
            ct);
        if (outputPath is null)
        {
            return;
        }

        double dpi = CurrentExportDpi;
        DirectPrintJobTicket ticket = BuildCurrentDirectPrintTicket();

        await RunPrintExportOperationAsync(
            $"جارٍ تصدير {ext.ToUpperInvariant()} بدقة {dpi:0} DPI...",
            $"تم إلغاء تصدير {ext.ToUpperInvariant()}",
            async token =>
            {
                IReadOnlyList<ExportArtifactResult> results = await RunExportWorkerAsync(
                    () => _exportService.ExportPagesRasterAsync(
                        outputPath,
                        dpi,
                        asJpeg: asJpeg,
                        pageRange: ticket.PageRange,
                        specificPageIndices: ticket.SpecificPageIndices,
                        includeBleed: ticket.IncludeBleed,
                        includeCropMarks: ticket.IncludeCropMarks,
                        includeRegistrationMarks: ticket.IncludeRegistrationMarks,
                        includeCutContour: ticket.IncludeCutContour,
                        cancellationToken: token),
                    token);

                if (results.Count > 0)
                {
                    ExportArtifactResult first = results[0];
                    LastExportedFilePath = string.IsNullOrWhiteSpace(first.FilePath) ? outputPath : first.FilePath;
                    StatusMessage = results.Count == 1
                        ? $"تم تصدير {ext.ToUpperInvariant()} ({first.PixelWidth}×{first.PixelHeight} px @ {first.Dpi:0} DPI)"
                        : $"تم تصدير {results.Count} صفحات ({ext.ToUpperInvariant()} @ {first.Dpi:0} DPI)";
                    ShowToast("التصدير النقطي", StatusMessage, NotificationType.Success);
                }
            },
            ct);
    }

    private void DisposePrintExportResources()
    {
        try
        {
            _printExportOperationCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        _printSheetPreviewBitmap?.Dispose();
        _printSheetPreviewBitmap = null;
    }
}
