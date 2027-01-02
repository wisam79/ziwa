using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SkiaSharp;
using Ziwa.Application.Commands;
using Ziwa.Application.Printing;
using Ziwa.Domain.PrePress;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private bool _isSyncingPrintOptions;
    private SKBitmap? _printSheetPreviewBitmap;
    private CancellationTokenSource? _printExportOperationCts;
    private long _printExportOperationAttemptId;

    public ObservableCollection<PrinterDeviceInfo> AvailablePrinters { get; } = [];

    public IReadOnlyList<PrintOrientationKind> AvailableOrientations { get; } = Enum.GetValues<PrintOrientationKind>();
    public IReadOnlyList<CmykProfileKind> AvailableCmykProfiles { get; } = Enum.GetValues<CmykProfileKind>();

    public IReadOnlyList<ExportDpiOption> AvailableExportDpiOptions { get; } =
    [
        new(150.0, "150 DPI (مسودة سريعة)"),
        new(300.0, "300 DPI (طباعة استوديو قياسية)"),
        new(600.0, "600 DPI (دقة فائقة / أختام)"),
    ];

    public IReadOnlyList<PrintOrientationOption> AvailableOrientationOptions { get; } =
    [
        new(PrintOrientationKind.Portrait, "عمودي (Portrait)"),
        new(PrintOrientationKind.Landscape, "أفقي (Landscape)"),
    ];

    public IReadOnlyList<CmykProfileOption> AvailableCmykProfileOptions { get; } =
    [
        new(CmykProfileKind.CoatedFogra39, "Coated FOGRA39 (أوروبا/عام)"),
        new(CmykProfileKind.USWebCoatedSwop, "US Web Coated SWOP v2"),
        new(CmykProfileKind.CustomIcc, "ملف ICC مخصص"),
    ];

    public IReadOnlyList<PrintScaleModeOption> AvailablePrintScaleModeOptions { get; } =
    [
        new(PrintScaleMode.ActualSize1To1, "الحجم الفعلي (1:1)"),
        new(PrintScaleMode.FitToPrintableArea, "ملاءمة المنطقة القابلة للطباعة"),
    ];

    [ObservableProperty] private bool _isPrintDialogOpen;
    [ObservableProperty] private PrinterDeviceInfo? _selectedPrinter;
    [ObservableProperty] private PrintOrientationKind _selectedPrintOrientation = PrintOrientationKind.Portrait;
    [ObservableProperty] private int _printCopies = 1;
    [ObservableProperty] private bool _printBorderless;
    [ObservableProperty] private bool _printIncludeBleed;
    [ObservableProperty] private bool _printIncludeCropMarks;
    [ObservableProperty] private bool _printIncludeRegistrationMarks;
    [ObservableProperty] private bool _printIncludeCutContour;
    [ObservableProperty] private double _printCutContourOffsetMm;
    [ObservableProperty] private bool _printAllPages = true;
    [ObservableProperty] private CmykProfileKind _selectedCmykProfile = CmykProfileKind.CoatedFogra39;
    [ObservableProperty] private PrintScaleMode _selectedPrintScaleMode = PrintScaleMode.ActualSize1To1;
    [ObservableProperty] private double _printOffsetXMm;
    [ObservableProperty] private double _printOffsetYMm;
    [ObservableProperty] private string? _customIccFilePath;
    [ObservableProperty] private string _printCalibrationSummaryText = string.Empty;
    [ObservableProperty] private string _exportOutputDimensionsBadgeText = string.Empty;
    [ObservableProperty] private bool _hasHardwareMarginClipWarning;
    [ObservableProperty] private int? _lastSpoolJobId;
    [ObservableProperty] private string? _lastSpoolPrinterName;
    [ObservableProperty] private bool _isPrintExportBusy;
    [ObservableProperty] private string _printExportBusyStatusText = string.Empty;
    [ObservableProperty] private ExportDpiOption? _selectedExportDpiOption;
    [ObservableProperty] private PrintOrientationOption? _selectedPrintOrientationOption;
    [ObservableProperty] private CmykProfileOption? _selectedCmykProfileOption;
    [ObservableProperty] private PrintScaleModeOption? _selectedPrintScaleModeOption;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastExportedFile))]
    private string? _lastExportedFilePath;

    public bool HasLastExportedFile => !string.IsNullOrWhiteSpace(LastExportedFilePath);

    public SKBitmap? PrintSheetPreviewBitmap => _printSheetPreviewBitmap;
    public string EffectiveDpiText => $"{CurrentExportDpi:0} DPI";
    public string PrintPreviewPageIndicatorText =>
        $"صفحة {Document.ActivePageIndex - FirstPreviewIndex + 1} من {LastPreviewIndex - FirstPreviewIndex + 1}";
    public bool CanCancelLastPrintJob => LastSpoolJobId is > 0 && !string.IsNullOrWhiteSpace(LastSpoolPrinterName);
    public bool CanExecutePrintOrExport => !IsInlineTextEditOpen && !IsPrintExportBusy && !_isPickingExportDestination;
    public bool HasNonZeroPrintOffset => Math.Abs(PrintOffsetXMm) > 0.01 || Math.Abs(PrintOffsetYMm) > 0.01;
    public bool IsCustomCmykProfileSelected => SelectedCmykProfile == CmykProfileKind.CustomIcc;
    public bool HasCustomIccFile => !string.IsNullOrWhiteSpace(CustomIccFilePath);
    public string CustomIccFileDisplayName => string.IsNullOrWhiteSpace(CustomIccFilePath)
        ? "لم يُحدَّد ملف ICC بعد"
        : Path.GetFileName(CustomIccFilePath);

    private void RegisterPrintExportCommands()
    {
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("print.openDialog"),
            "طباعة وتجهيز مطبعي",
            "Ctrl+P",
            "طباعة",
            () => CanExecutePrintOrExport,
            _ =>
            {
                OpenPrintDialog();
                return Task.CompletedTask;
            }));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("print.direct"),
            "طباعة مباشرة الآن",
            string.Empty,
            "طباعة",
            () => CanExecutePrintOrExport,
            ct => ExecuteDirectPrintCoreAsync(ct)));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("file.exportPdf"),
            "تصدير Vector PDF",
            string.Empty,
            "ملف",
            () => CanExecutePrintOrExport,
            ct => ExportVectorPdfCoreAsync(ct)));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("file.exportCmykTiff"),
            "تصدير CMYK TIFF",
            string.Empty,
            "ملف",
            () => CanExecutePrintOrExport,
            ct => ExportCmykTiffCoreAsync(ct)));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("file.exportPng"),
            "تصدير PNG عالي الدقة",
            string.Empty,
            "ملف",
            () => CanExecutePrintOrExport,
            ct => ExportRasterCoreAsync(asJpeg: false, ct)));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("file.exportJpeg"),
            "تصدير JPEG عالي الدقة",
            string.Empty,
            "ملف",
            () => CanExecutePrintOrExport,
            ct => ExportRasterCoreAsync(asJpeg: true, ct)));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("file.openLastExportFolder"),
            "فتح مجلد آخر تصدير",
            string.Empty,
            "ملف",
            () => HasLastExportedFile,
            _ =>
            {
                OpenLastExportFolder();
                return Task.CompletedTask;
            }));
    }

    private void SyncPrintExportOptions()
    {
        _isSyncingPrintOptions = true;
        try
        {
            PrintCutContourOffsetMm = Document.PrintSettings.CutContourOffsetMm;
            double docDpi = CurrentExportDpi;
            SelectedExportDpiOption = AvailableExportDpiOptions
                .OrderBy(o => Math.Abs(o.Dpi - docDpi))
                .FirstOrDefault();

            SelectedPrintOrientationOption = ResolveSelectedOption(
                AvailableOrientationOptions,
                o => o.Kind == SelectedPrintOrientation);

            SelectedCmykProfileOption = ResolveSelectedOption(
                AvailableCmykProfileOptions,
                o => o.Kind == SelectedCmykProfile);

            SelectedPrintScaleModeOption = ResolveSelectedOption(
                AvailablePrintScaleModeOptions,
                o => o.Mode == SelectedPrintScaleMode);
        }
        finally
        {
            _isSyncingPrintOptions = false;
        }

        OnPropertyChanged(nameof(EffectiveDpiText));
        NotifyPrintPreviewNavigation();
        UpdateExportOutputDimensionsBadge();
    }

    private static T ResolveSelectedOption<T>(IReadOnlyList<T> options, Func<T, bool> predicate)
        where T : class =>
        options.FirstOrDefault(predicate) ?? options[0];
}
