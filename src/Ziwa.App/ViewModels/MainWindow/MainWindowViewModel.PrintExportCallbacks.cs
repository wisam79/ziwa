using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Commands;
using Ziwa.Application.Printing;
using Ziwa.Domain.PrePress;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    partial void OnIsPrintDialogOpenChanged(bool value)
    {
        if (value)
        {
            RefreshPrintCalibrationAndPreview();
        }
        else
        {
            ReleasePrintPreviewBitmap();
            ResetSmartPrintRange();
        }
    }

    private bool CanPersistPrintPreferences => !_isApplyingStickyPreferences && !_isSyncingPrintOptions && !IsSmartPrintRangeActive;

    partial void OnSelectedPrinterChanged(PrinterDeviceInfo? value)
    {
        if (CanPersistPrintPreferences)
        {
            bool previousGuard = _isApplyingStickyPreferences;
            _isApplyingStickyPreferences = true;
            try
            {
                ApplySavedOffsetsForPrinter(value?.PrinterName);
            }
            finally
            {
                _isApplyingStickyPreferences = previousGuard;
            }

            if (value is not null && !string.IsNullOrWhiteSpace(value.PrinterName))
            {
                _preferences.Update(p => p with { LastPrinterName = value.PrinterName });
            }
        }

        RefreshPrintCalibrationAndPreview();
    }

    partial void OnSelectedPrintOrientationChanged(PrintOrientationKind value)
    {
        if (!_isSyncingPrintOptions)
        {
            SelectedPrintOrientationOption = ResolveSelectedOption(
                AvailableOrientationOptions,
                o => o.Kind == value);
        }

        RefreshPrintCalibrationAndPreview();
    }

    partial void OnPrintBorderlessChanged(bool value)
    {
        if (CanPersistPrintPreferences)
        {
            _preferences.Update(p => p with { LastPrintBorderless = value });
        }

        RefreshPrintCalibrationAndPreview();
    }
    partial void OnPrintIncludeBleedChanged(bool value) => RefreshPrintCalibrationAndPreview();
    partial void OnPrintIncludeCropMarksChanged(bool value) => RefreshPrintCalibrationAndPreview();
    partial void OnPrintIncludeRegistrationMarksChanged(bool value) => RefreshPrintCalibrationAndPreview();
    partial void OnPrintIncludeCutContourChanged(bool value) => RefreshPrintCalibrationAndPreview();

    partial void OnPrintCutContourOffsetMmChanged(double value)
    {
        if (_isSyncingPrintOptions)
        {
            return;
        }

        if (IsSmartPrintRangeActive)
        {
            PrintCutContourOffsetMm = Document.PrintSettings.CutContourOffsetMm;
            return;
        }

        if (!double.IsFinite(value))
        {
            PrintCutContourOffsetMm = 0.0;
            return;
        }

        double clamped = Math.Clamp(value, 0.0, 15.0);
        if (Math.Abs(clamped - value) > 0.001)
        {
            PrintCutContourOffsetMm = clamped;
            return;
        }

        if (Math.Abs(Document.PrintSettings.CutContourOffsetMm - clamped) > 0.001)
        {
            _session.ApplyCommand("تعديل هامش القطع", doc => doc with
            {
                PrintSettings = doc.PrintSettings with { CutContourOffsetMm = clamped },
            });
        }
    }

    partial void OnSelectedPrintScaleModeChanged(PrintScaleMode value)
    {
        if (!_isSyncingPrintOptions)
        {
            SelectedPrintScaleModeOption = ResolveSelectedOption(
                AvailablePrintScaleModeOptions,
                o => o.Mode == value);
        }

        if (CanPersistPrintPreferences)
        {
            _preferences.Update(p => p with { LastPrintScaleMode = value });
        }

        RefreshPrintCalibrationAndPreview();
    }

    partial void OnSelectedCmykProfileChanged(CmykProfileKind value)
    {
        if (!_isSyncingPrintOptions)
        {
            SelectedCmykProfileOption = ResolveSelectedOption(
                AvailableCmykProfileOptions,
                o => o.Kind == value);
        }

        if (CanPersistPrintPreferences)
        {
            _preferences.Update(p => p with { LastCmykProfile = value });
        }

        OnPropertyChanged(nameof(IsCustomCmykProfileSelected));
    }

    partial void OnCustomIccFilePathChanged(string? value)
    {
        if (CanPersistPrintPreferences)
        {
            _preferences.Update(p => p with { LastCustomIccFilePath = string.IsNullOrWhiteSpace(value) ? null : value });
        }

        OnPropertyChanged(nameof(HasCustomIccFile));
        OnPropertyChanged(nameof(CustomIccFileDisplayName));
    }

    partial void OnPrintOffsetXMmChanged(double value)
    {
        double clamped = NormalizePrintOffset(value);
        if (!double.IsFinite(value) || Math.Abs(clamped - value) > 0.0001)
        {
            PrintOffsetXMm = clamped;
            return;
        }

        NotifyPrintOffsetChanged();
    }

    partial void OnPrintOffsetYMmChanged(double value)
    {
        double clamped = NormalizePrintOffset(value);
        if (!double.IsFinite(value) || Math.Abs(clamped - value) > 0.0001)
        {
            PrintOffsetYMm = clamped;
            return;
        }

        NotifyPrintOffsetChanged();
    }

    private static double NormalizePrintOffset(double value) =>
        double.IsFinite(value)
            ? Math.Clamp(value, PrintCalibrationPlanner.MinOffsetMm, PrintCalibrationPlanner.MaxOffsetMm)
            : 0.0;

    private void NotifyPrintOffsetChanged()
    {
        if (CanPersistPrintPreferences && SelectedPrinter is { PrinterName.Length: > 0 } printer)
        {
            double ox = PrintOffsetXMm;
            double oy = PrintOffsetYMm;
            _preferences.Update(p => p.WithPrinterOffset(printer.PrinterName, ox, oy));
        }

        OnPropertyChanged(nameof(HasNonZeroPrintOffset));
        RefreshPrintCalibrationAndPreview();
    }

    partial void OnPrintCopiesChanged(int value)
    {
        int clamped = Math.Clamp(value, 1, 99);
        if (clamped != value)
        {
            PrintCopies = clamped;
        }
    }

    partial void OnLastSpoolJobIdChanged(int? value) => OnPropertyChanged(nameof(CanCancelLastPrintJob));
    partial void OnLastSpoolPrinterNameChanged(string? value) => OnPropertyChanged(nameof(CanCancelLastPrintJob));
    partial void OnIsPrintExportBusyChanged(bool value) => NotifyPrintAvailability();

    private void NotifyPrintAvailability()
    {
        OnPropertyChanged(nameof(CanExecutePrintOrExport));
        OpenPrintDialogCommand.NotifyCanExecuteChanged();
        ExportSample300DpiCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(CanOpenSmartPrint));
    }

    partial void OnSelectedExportDpiOptionChanged(ExportDpiOption? value)
    {
        if (_isSyncingPrintOptions || value is null)
        {
            return;
        }

        if (IsSmartPrintRangeActive)
        {
            _smartExportDpi = value.Dpi;
            OnPropertyChanged(nameof(EffectiveDpiText));
            UpdateExportOutputDimensionsBadge();
            return;
        }

        if (CanPersistPrintPreferences)
        {
            _preferences.Update(p => p with { LastExportDpi = value.Dpi });
        }

        if (Math.Abs(Document.PrintSettings.ExportDpi - value.Dpi) > 0.5)
        {
            _session.ApplyCommand("تغيير دقة التصدير والطباعة", doc => doc with
            {
                PrintSettings = doc.PrintSettings with { ExportDpi = value.Dpi },
            });
            StatusMessage = $"دقة التصدير: {value.Dpi:0} DPI";
        }
    }

    partial void OnSelectedPrintOrientationOptionChanged(PrintOrientationOption? value)
    {
        if (!_isSyncingPrintOptions && value is not null && SelectedPrintOrientation != value.Kind)
        {
            SelectedPrintOrientation = value.Kind;
        }
    }

    partial void OnSelectedCmykProfileOptionChanged(CmykProfileOption? value)
    {
        if (!_isSyncingPrintOptions && value is not null && SelectedCmykProfile != value.Kind)
        {
            SelectedCmykProfile = value.Kind;
        }
    }

    partial void OnSelectedPrintScaleModeOptionChanged(PrintScaleModeOption? value)
    {
        if (!_isSyncingPrintOptions && value is not null && SelectedPrintScaleMode != value.Mode)
        {
            SelectedPrintScaleMode = value.Mode;
        }
    }

    [RelayCommand(CanExecute = nameof(CanExecutePrintOrExport))]
    private void OpenPrintDialog()
    {
        if (!CanExecutePrintOrExport || IsSmartPrintRangeActive)
        {
            return;
        }

        RefreshPrinters();
        PrintAllPages = Document.Pages.Length > 1;
        RefreshPrintCalibrationAndPreview();
        IsPrintDialogOpen = true;
    }

    [RelayCommand] private void ClosePrintDialog() => IsPrintDialogOpen = false;

    [RelayCommand]
    private void SelectVirtualPreviewPrinter()
    {
        if (AvailablePrinters.Count == 0)
        {
            RefreshPrinters();
        }

        SelectedPrinter = AvailablePrinters.FirstOrDefault(p => p.IsVirtualPreview)
            ?? AvailablePrinters.FirstOrDefault();
        RefreshPrintCalibrationAndPreview();
    }

    [RelayCommand]
    private void ResetPrintOffsets()
    {
        PrintOffsetXMm = 0.0;
        PrintOffsetYMm = 0.0;
    }

    [RelayCommand]
    private void FitPrintToPrintableArea()
    {
        if (IsSmartPrintRangeActive)
        {
            return;
        }

        SelectedPrintScaleMode = PrintScaleMode.FitToPrintableArea;
        RefreshPrintCalibrationAndPreview();
        StatusMessage = HasHardwareMarginClipWarning
            ? "تعذرت الملاءمة — قلّل إزاحة المعايرة أو أعد ضبطها"
            : "فُعّلت ملاءمة المنطقة القابلة للطباعة";
    }

    [RelayCommand]
    private void OpenLastExportFolder()
    {
        if (string.IsNullOrWhiteSpace(LastExportedFilePath))
        {
            return;
        }

        if (_fileExplorer?.RevealFile(LastExportedFilePath) == true)
        {
            StatusMessage = "فُتح مجلد الملف المصدّر";
        }
    }

    [RelayCommand]
    private async Task PickCustomIccProfileAsync(CancellationToken ct)
    {
        if (_dialogs is null)
        {
            return;
        }

        SmartPrintRange? batch = _smartPrintRange;
        string? picked = await _dialogs.PickOpenIccProfileAsync(ct);
        if (ReferenceEquals(batch, _smartPrintRange) && !string.IsNullOrWhiteSpace(picked))
        {
            CustomIccFilePath = picked;
            StatusMessage = $"ملف ICC: {Path.GetFileName(picked)}";
        }
    }

    [RelayCommand] private void ClearCustomIccProfile() => CustomIccFilePath = null;

    [RelayCommand]
    private void CancelActivePrintExportOperation()
    {
        if (_printExportOperationCts is { } cts)
        {
            PrintExportBusyStatusText = "جارٍ إلغاء العملية...";
            cts.Cancel();
        }
    }

    [RelayCommand]
    private void ReviewPreflightWarnings()
    {
        IsPrintDialogOpen = false;
        OpenInspector();
        if (PreflightIssues.Count > 0)
        {
            SelectPreflightIssue(PreflightIssues[0]);
        }

        ShowInspectorWarnings();
    }

    [RelayCommand] private Task ExecuteDirectPrintAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("print.direct"), ct);

    [RelayCommand]
    private void CancelLastPrintJob()
    {
        if (_printSpooler is null || LastSpoolJobId is not { } jobId || string.IsNullOrWhiteSpace(LastSpoolPrinterName))
        {
            return;
        }

        bool cancelled = _printSpooler.CancelSpoolJob(LastSpoolPrinterName, jobId);
        StatusMessage = cancelled
            ? $"تم إلغاء مهمة الطباعة #{jobId}"
            : $"تعذر إلغاء مهمة الطباعة #{jobId}";

        if (cancelled)
        {
            LastSpoolJobId = null;
        }
    }

    [RelayCommand] private Task ExportVectorPdfAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("file.exportPdf"), ct);
    [RelayCommand] private Task ExportCmykTiffAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("file.exportCmykTiff"), ct);
    [RelayCommand] private Task ExportPngAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("file.exportPng"), ct);
    [RelayCommand] private Task ExportJpegAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("file.exportJpeg"), ct);

    private void RefreshPrinters()
    {
        AvailablePrinters.Clear();

        IReadOnlyList<PrinterDeviceInfo> printers = _printSpooler is not null
            ? _printSpooler.EnumeratePrinters()
            :
            [
                new PrinterDeviceInfo(
                    PrintCalibrationPlanner.VirtualPrinterName,
                    IsDefault: true,
                    IsVirtualPreview: true,
                    StatusTextAr: PrintCalibrationPlanner.VirtualPrinterReadyStatusAr),
            ];

        foreach (PrinterDeviceInfo printer in printers)
        {
            AvailablePrinters.Add(printer);
        }

        string? savedPrinterName = _preferences.Current.LastPrinterName;
        bool previousGuard = _isApplyingStickyPreferences;
        _isApplyingStickyPreferences = true;
        try
        {
            SelectedPrinter = (!string.IsNullOrWhiteSpace(savedPrinterName)
                    ? AvailablePrinters.FirstOrDefault(p => string.Equals(p.PrinterName, savedPrinterName, StringComparison.OrdinalIgnoreCase))
                    : null)
                ?? AvailablePrinters.FirstOrDefault(p => p.IsDefault)
                ?? AvailablePrinters.FirstOrDefault();
            ApplySavedOffsetsForPrinter(SelectedPrinter?.PrinterName);
        }
        finally
        {
            _isApplyingStickyPreferences = previousGuard;
        }
    }
}
