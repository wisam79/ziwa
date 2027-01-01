using System.Collections.Immutable;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Printing;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private sealed record SmartPrintRange(
        long Generation,
        DocumentId DocumentId,
        ImmutableArray<PageModel> Pages,
        ImmutableArray<int> Indices,
        SmartPrintPaper Paper,
        PrinterDeviceInfo? Printer,
        DirectPrintJobTicket RegularOptions,
        CmykProfileKind Profile,
        string? IccPath)
    {
        // Selecting another sheet preserves the immutable page array. Replacing, moving,
        // deleting or editing sheets must never silently retarget positional indices.
        public bool Matches(long generation, ZiwaDocument document) =>
            Generation == generation && DocumentId == document.Id && Pages == document.Pages &&
            document.ActivePageIndex >= Indices[0] && document.ActivePageIndex <= Indices[^1];
    }

    private SmartPrintRange? _smartPrintRange;
    private double? _smartExportDpi;
    private double CurrentExportDpi => _smartExportDpi ?? Document.PrintSettings.ExportDpi;
    public bool IsSmartPrintRangeActive => _smartPrintRange is not null;
    public string SmartPrintRangeText => _smartPrintRange is { } batch
        ? $"أوراق الدفعة فقط ({batch.Indices.Length}) · الحجم الفعلي ‎1:1‎ · TIFF للورقة الحالية فقط"
        : string.Empty;

    private int FirstPreviewIndex => _smartPrintRange?.Indices[0] ?? 0;
    private int LastPreviewIndex => _smartPrintRange?.Indices[^1] ?? Document.Pages.Length - 1;
    public bool CanPreviewPreviousPage => Document.ActivePageIndex > FirstPreviewIndex;
    public bool CanPreviewNextPage => Document.ActivePageIndex < LastPreviewIndex;

    [RelayCommand]
    private void PreviewPreviousPage()
    {
        if (CanPreviewPreviousPage && ValidateSmartPrintRange())
        {
            SelectPreviousPage();
        }
    }

    [RelayCommand]
    private void PreviewNextPage()
    {
        if (CanPreviewNextPage && ValidateSmartPrintRange())
        {
            SelectNextPage();
        }
    }

    private void NotifyPrintPreviewNavigation()
    {
        OnPropertyChanged(nameof(PrintPreviewPageIndicatorText));
        OnPropertyChanged(nameof(CanPreviewPreviousPage));
        OnPropertyChanged(nameof(CanPreviewNextPage));
    }

    private void OpenSmartPrintRange(int firstPageIndex, int count, SmartPrintPaper paper)
    {
        if (!CanExecutePrintOrExport || IsSmartPrintRangeActive)
        {
            return;
        }

        ZiwaDocument document = Document;
        if (count <= 0 || firstPageIndex < 0 || firstPageIndex > document.Pages.Length - count ||
            document.ActivePageIndex != firstPageIndex || document.Id.IsEmpty ||
            document.Pages.Any(page => page.Id.IsEmpty) ||
            document.Pages.Select(page => page.Id).Distinct().Count() != document.Pages.Length)
        {
            IsPrintDialogOpen = false;
            StatusMessage = "تعذّر تحديد أوراق الدفعة. أعد تجهيز الطباعة الذكية.";
            return;
        }

        string printerName = SelectedPrinter?.PrinterName ?? PrintCalibrationPlanner.VirtualPrinterName;
        _smartPrintRange = new SmartPrintRange(_session.Generation, document.Id, document.Pages,
            [.. Enumerable.Range(firstPageIndex, count)], paper, SelectedPrinter, BuildCurrentDirectPrintTicket(printerName),
            SelectedCmykProfile, CustomIccFilePath);
        PrintCopies = 1;
        NotifySmartPrintRangeChanged();
        if (IsPrintDialogOpen)
        {
            RefreshPrintCalibrationAndPreview();
        }
        else
        {
            IsPrintDialogOpen = true;
        }
    }

    private void NotifySmartPrintRangeChanged()
    {
        OnPropertyChanged(nameof(IsSmartPrintRangeActive));
        OnPropertyChanged(nameof(CanOpenSmartPrint));
        OnPropertyChanged(nameof(SmartPrintRangeText));
        NotifyPrintPreviewNavigation();
    }

    private bool ValidateSmartPrintRange()
    {
        if (_smartPrintRange is null || _smartPrintRange.Matches(_session.Generation, Document))
        {
            return true;
        }

        IsPrintDialogOpen = false;
        StatusMessage = "تغيّرت أوراق الدفعة. أعد تجهيز الطباعة الذكية.";
        return false;
    }

    // Keep the already calibrated printer and sheet geometry fixed. Copies are a
    // job-level choice, independent of the quantities laid out on the sheets.
    private void SyncSmartPrintGeometry(SmartPrintRange batch, bool restore)
    {
        DirectPrintJobTicket options = batch.RegularOptions;
        _isSyncingPrintOptions = true;
        try
        {
            SelectedPrinter = batch.Printer;
            SelectedPrintOrientation = restore ? options.Orientation : batch.Paper.Orientation;
            SelectedPrintOrientationOption = ResolveSelectedOption(AvailableOrientationOptions, o => o.Kind == SelectedPrintOrientation);
            PrintBorderless = options.Borderless;
            PrintOffsetXMm = options.OffsetXMm;
            PrintOffsetYMm = options.OffsetYMm;
            PrintAllPages = restore && options.PageRange == ExportPageRangeKind.AllPages;
            PrintIncludeBleed = restore && options.IncludeBleed;
            PrintIncludeCropMarks = restore && options.IncludeCropMarks;
            PrintIncludeRegistrationMarks = restore && options.IncludeRegistrationMarks;
            PrintIncludeCutContour = restore && options.IncludeCutContour;
            SelectedPrintScaleMode = restore ? options.ScaleMode : PrintScaleMode.ActualSize1To1;
            SelectedPrintScaleModeOption = ResolveSelectedOption(AvailablePrintScaleModeOptions, o => o.Mode == SelectedPrintScaleMode);
            if (restore)
            {
                PrintCopies = options.Copies;
                SelectedCmykProfile = batch.Profile;
                CustomIccFilePath = batch.IccPath;
            }
        }
        finally
        {
            _isSyncingPrintOptions = false;
        }
    }

    private void ResetSmartPrintRange()
    {
        if (_smartPrintRange is not { } batch)
        {
            return;
        }

        CancelActivePrintExportOperation();
        _smartPrintRange = null;
        _smartExportDpi = null;
        SyncSmartPrintGeometry(batch, restore: true);
        SyncPrintExportOptions();
        NotifySmartPrintRangeChanged();
    }
}
