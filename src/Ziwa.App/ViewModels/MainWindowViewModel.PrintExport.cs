using System.Collections.ObjectModel;
using Avalonia.Controls.Notifications;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Commands;
using Ziwa.Application.Printing;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Rendering.PrePress;

namespace Ziwa.App.ViewModels;

public sealed record ExportDpiOption(double Dpi, string TitleAr);

public sealed record PrintOrientationOption(PrintOrientationKind Kind, string TitleAr);

public sealed record CmykProfileOption(CmykProfileKind Kind, string TitleAr);

public sealed record PrintScaleModeOption(PrintScaleMode Mode, string TitleAr);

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

    [ObservableProperty]
    private bool _isPrintDialogOpen;

    [ObservableProperty]
    private PrinterDeviceInfo? _selectedPrinter;

    [ObservableProperty]
    private PrintOrientationKind _selectedPrintOrientation = PrintOrientationKind.Portrait;

    [ObservableProperty]
    private int _printCopies = 1;

    [ObservableProperty]
    private bool _printBorderless;

    [ObservableProperty]
    private bool _printIncludeBleed;

    [ObservableProperty]
    private bool _printIncludeCropMarks;

    [ObservableProperty]
    private bool _printIncludeRegistrationMarks;

    [ObservableProperty]
    private bool _printIncludeCutContour;

    [ObservableProperty]
    private bool _printAllPages = true;

    [ObservableProperty]
    private CmykProfileKind _selectedCmykProfile = CmykProfileKind.CoatedFogra39;

    [ObservableProperty]
    private PrintScaleMode _selectedPrintScaleMode = PrintScaleMode.ActualSize1To1;

    [ObservableProperty]
    private double _printOffsetXMm;

    [ObservableProperty]
    private double _printOffsetYMm;

    [ObservableProperty]
    private string? _customIccFilePath;

    [ObservableProperty]
    private string _printCalibrationSummaryText = string.Empty;

    [ObservableProperty]
    private string _exportOutputDimensionsBadgeText = string.Empty;

    [ObservableProperty]
    private bool _hasHardwareMarginClipWarning;

    [ObservableProperty]
    private int? _lastSpoolJobId;

    [ObservableProperty]
    private string? _lastSpoolPrinterName;

    [ObservableProperty]
    private bool _isPrintExportBusy;

    [ObservableProperty]
    private string _printExportBusyStatusText = string.Empty;

    [ObservableProperty]
    private ExportDpiOption? _selectedExportDpiOption;

    [ObservableProperty]
    private PrintOrientationOption? _selectedPrintOrientationOption;

    [ObservableProperty]
    private CmykProfileOption? _selectedCmykProfileOption;

    [ObservableProperty]
    private PrintScaleModeOption? _selectedPrintScaleModeOption;

    public SKBitmap? PrintSheetPreviewBitmap => _printSheetPreviewBitmap;

    public string EffectiveDpiText => $"{Document.PrintSettings.ExportDpi:0} DPI";

    public string PrintPreviewPageIndicatorText => $"صفحة {Document.ActivePageIndex + 1} من {Document.Pages.Length}";

    public bool CanCancelLastPrintJob => LastSpoolJobId is > 0 && !string.IsNullOrWhiteSpace(LastSpoolPrinterName);

    public bool CanExecutePrintOrExport => !IsPrintExportBusy;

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
            () => true,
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
            () => true,
            ct => ExecuteDirectPrintCoreAsync(ct)));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("file.exportPdf"),
            "تصدير Vector PDF",
            string.Empty,
            "ملف",
            () => true,
            ct => ExportVectorPdfCoreAsync(ct)));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("file.exportCmykTiff"),
            "تصدير CMYK TIFF",
            string.Empty,
            "ملف",
            () => true,
            ct => ExportCmykTiffCoreAsync(ct)));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("file.exportPng"),
            "تصدير PNG عالي الدقة",
            string.Empty,
            "ملف",
            () => true,
            ct => ExportRasterCoreAsync(asJpeg: false, ct)));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("file.exportJpeg"),
            "تصدير JPEG عالي الدقة",
            string.Empty,
            "ملف",
            () => true,
            ct => ExportRasterCoreAsync(asJpeg: true, ct)));
    }

    private void SyncPrintExportOptions()
    {
        _isSyncingPrintOptions = true;
        try
        {
            double docDpi = Document.PrintSettings.ExportDpi;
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
        OnPropertyChanged(nameof(PrintPreviewPageIndicatorText));
        UpdateExportOutputDimensionsBadge();
    }

    private static T ResolveSelectedOption<T>(IReadOnlyList<T> options, Func<T, bool> predicate)
        where T : class =>
        options.FirstOrDefault(predicate) ?? options[0];

    partial void OnIsPrintDialogOpenChanged(bool value)
    {
        if (value)
        {
            RefreshPrintCalibrationAndPreview();
        }
        else
        {
            ReleasePrintPreviewBitmap();
        }
    }

    partial void OnSelectedPrinterChanged(PrinterDeviceInfo? value) => RefreshPrintCalibrationAndPreview();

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

    partial void OnPrintBorderlessChanged(bool value) => RefreshPrintCalibrationAndPreview();

    partial void OnPrintIncludeBleedChanged(bool value) => RefreshPrintCalibrationAndPreview();

    partial void OnPrintIncludeCropMarksChanged(bool value) => RefreshPrintCalibrationAndPreview();

    partial void OnPrintIncludeRegistrationMarksChanged(bool value) => RefreshPrintCalibrationAndPreview();

    partial void OnPrintIncludeCutContourChanged(bool value) => RefreshPrintCalibrationAndPreview();

    partial void OnSelectedPrintScaleModeChanged(PrintScaleMode value)
    {
        if (!_isSyncingPrintOptions)
        {
            SelectedPrintScaleModeOption = ResolveSelectedOption(
                AvailablePrintScaleModeOptions,
                o => o.Mode == value);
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

        OnPropertyChanged(nameof(IsCustomCmykProfileSelected));
    }

    partial void OnCustomIccFilePathChanged(string? value)
    {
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

    partial void OnIsPrintExportBusyChanged(bool value) => OnPropertyChanged(nameof(CanExecutePrintOrExport));

    partial void OnSelectedExportDpiOptionChanged(ExportDpiOption? value)
    {
        if (_isSyncingPrintOptions || value is null)
        {
            return;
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

    [RelayCommand]
    private void OpenPrintDialog()
    {
        RefreshPrinters();
        PrintAllPages = Document.Pages.Length > 1;
        RefreshPrintCalibrationAndPreview();
        IsPrintDialogOpen = true;
    }

    [RelayCommand]
    private void ClosePrintDialog()
    {
        IsPrintDialogOpen = false;
    }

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
    private async Task PickCustomIccProfileAsync(CancellationToken ct)
    {
        if (_dialogs is null)
        {
            return;
        }

        string? picked = await _dialogs.PickOpenIccProfileAsync(ct);
        if (!string.IsNullOrWhiteSpace(picked))
        {
            CustomIccFilePath = picked;
            StatusMessage = $"ملف ICC: {Path.GetFileName(picked)}";
        }
    }

    [RelayCommand]
    private void ClearCustomIccProfile()
    {
        CustomIccFilePath = null;
    }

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

    [RelayCommand]
    private Task ExecuteDirectPrintAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("print.direct"), ct);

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

    [RelayCommand]
    private Task ExportVectorPdfAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("file.exportPdf"), ct);

    [RelayCommand]
    private Task ExportCmykTiffAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("file.exportCmykTiff"), ct);

    [RelayCommand]
    private Task ExportPngAsync(CancellationToken ct) =>
        _commandRegistry.TryExecuteAsync(new CommandId("file.exportPng"), ct);

    [RelayCommand]
    private Task ExportJpegAsync(CancellationToken ct) =>
        _commandRegistry.TryExecuteAsync(new CommandId("file.exportJpeg"), ct);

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

        SelectedPrinter = AvailablePrinters.FirstOrDefault(p => p.IsDefault)
            ?? AvailablePrinters.FirstOrDefault();
    }

    private DirectPrintJobTicket BuildCurrentDirectPrintTicket(string printerName) =>
        new(
            PrinterName: printerName,
            DocumentTitle: Document.Title,
            Orientation: SelectedPrintOrientation,
            Copies: Math.Clamp(PrintCopies, 1, 99),
            Borderless: PrintBorderless,
            IncludeBleed: PrintIncludeBleed,
            IncludeCropMarks: PrintIncludeCropMarks,
            PageRange: PrintAllPages ? ExportPageRangeKind.AllPages : ExportPageRangeKind.ActivePageOnly,
            IncludeRegistrationMarks: PrintIncludeRegistrationMarks,
            IncludeCutContour: PrintIncludeCutContour,
            OffsetXMm: PrintOffsetXMm,
            OffsetYMm: PrintOffsetYMm,
            ScaleMode: SelectedPrintScaleMode);

    private void UpdateExportOutputDimensionsBadge()
    {
        ExportOutputDimensions dims = PrintCalibrationPlanner.ComputeOutputDimensions(
            ActivePage,
            Document.PrintSettings.ExportDpi,
            PrintIncludeBleed,
            PrintIncludeCropMarks,
            PrintIncludeRegistrationMarks);

        ExportOutputDimensionsBadgeText =
            $"{dims.WidthPx}×{dims.HeightPx} px · {dims.TotalWidthMm:0.#}×{dims.TotalHeightMm:0.#} mm @ {dims.Dpi:0} DPI";
    }

    private void RefreshPrintCalibrationAndPreview()
    {
        UpdateExportOutputDimensionsBadge();

        string printerName = SelectedPrinter?.PrinterName ?? PrintCalibrationPlanner.VirtualPrinterName;
        HardwarePrintCapabilities capabilities = ResolvePrintCapabilities(printerName);
        DirectPrintJobTicket ticket = BuildCurrentDirectPrintTicket(printerName);
        PhysicalPrintCalibrationPlan plan = PrintCalibrationPlanner.ComputeCalibrationPlan(ActivePage, capabilities, ticket);
        HasHardwareMarginClipWarning = plan.ClipsAtHardwareMargins;
        PrintCalibrationSummaryText = FormatCalibrationSummary(plan, capabilities, ticket);
        UpdatePrintSheetPreview(plan, ticket);
    }

    private HardwarePrintCapabilities ResolvePrintCapabilities(string printerName)
    {
        try
        {
            return _printSpooler is not null
                ? _printSpooler.QueryCapabilities(printerName, SelectedPrintOrientation)
                : PrintCalibrationPlanner.CreateVirtualA4Capabilities(printerName, SelectedPrintOrientation, PrintBorderless);
        }
        catch (Exception ex)
        {
            HardwarePrintCapabilities fallback = PrintCalibrationPlanner.CreateVirtualA4Capabilities(
                printerName,
                SelectedPrintOrientation,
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
        // Insulate every numeric run with LRM so × , and parentheses keep their
        // left-to-right order inside the Arabic paragraph.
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
            $"{Ltr($"{capabilities.DpiX}×{capabilities.DpiY}")} DPI";
    }

    private void UpdatePrintSheetPreview(PhysicalPrintCalibrationPlan plan, DirectPrintJobTicket ticket)
    {
        if (!IsPrintDialogOpen)
        {
            return;
        }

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
            Borderless: ticket.Borderless,
            IncludeBleed: ticket.IncludeBleed,
            IncludeCropMarks: ticket.IncludeCropMarks,
            IncludeRegistrationMarks: ticket.IncludeRegistrationMarks,
            IncludeCutContour: ticket.IncludeCutContour,
            ClipsAtHardwareMargins: plan.ClipsAtHardwareMargins,
            PreviewDpi: 150.0);

        SKBitmap nextBmp = PrintSheetPreviewRenderer.RenderSheetPreviewBitmap(SceneRenderer, ActivePage, spec, maxEdgePx: 720);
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
        if (IsPrintExportBusy)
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

        ExportPageRangeKind range = PrintAllPages ? ExportPageRangeKind.AllPages : ExportPageRangeKind.ActivePageOnly;
        double dpi = Document.PrintSettings.ExportDpi;
        bool includeBleed = PrintIncludeBleed;
        bool includeCropMarks = PrintIncludeCropMarks;
        bool includeRegistrationMarks = PrintIncludeRegistrationMarks;
        bool includeCutContour = PrintIncludeCutContour;

        await RunPrintExportOperationAsync(
            "جارٍ تصدير مستند Vector PDF المتجه...",
            "تم إلغاء تصدير PDF",
            async token =>
            {
                ExportArtifactResult result = await Task.Run(
                    () => _exportService.ExportVectorPdfAsync(
                        outputPath,
                        dpi,
                        pageRange: range,
                        includeBleed: includeBleed,
                        includeCropMarks: includeCropMarks,
                        includeRegistrationMarks: includeRegistrationMarks,
                        includeCutContour: includeCutContour,
                        cancellationToken: token),
                    token);

                StatusMessage = $"تم تصدير Vector PDF ذرياً ({result.ByteLength} بايت): {result.FilePath}";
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

        double dpi = Document.PrintSettings.ExportDpi;
        CmykProfileKind profileKind = SelectedCmykProfile;
        string? customIccPath = profileKind == CmykProfileKind.CustomIcc ? CustomIccFilePath : null;
        bool includeBleed = PrintIncludeBleed;
        bool includeCropMarks = PrintIncludeCropMarks;
        bool includeRegistrationMarks = PrintIncludeRegistrationMarks;
        bool includeCutContour = PrintIncludeCutContour;

        await RunPrintExportOperationAsync(
            "جارٍ تصيير وتحويل CMYK TIFF...",
            "تم إلغاء تصدير CMYK TIFF",
            async token =>
            {
                ExportArtifactResult result = await Task.Run(
                    () => _exportService.ExportActivePageCmykTiffAsync(
                        outputPath,
                        dpi,
                        profileKind: profileKind,
                        customIccFilePath: customIccPath,
                        includeBleed: includeBleed,
                        includeCropMarks: includeCropMarks,
                        includeRegistrationMarks: includeRegistrationMarks,
                        includeCutContour: includeCutContour,
                        cancellationToken: token),
                    token);

                StatusMessage = $"تم تصدير CMYK TIFF ذرياً ({result.PixelWidth}×{result.PixelHeight} px): {result.FilePath}";
                ShowToast("تصدير CMYK TIFF", StatusMessage, NotificationType.Success);
            },
            ct);
    }

    private async Task<string?> ResolveExportDestinationAsync(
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

        ExportPageRangeKind range = PrintAllPages ? ExportPageRangeKind.AllPages : ExportPageRangeKind.ActivePageOnly;
        double dpi = Document.PrintSettings.ExportDpi;
        bool includeBleed = PrintIncludeBleed;
        bool includeCropMarks = PrintIncludeCropMarks;
        bool includeRegistrationMarks = PrintIncludeRegistrationMarks;
        bool includeCutContour = PrintIncludeCutContour;

        await RunPrintExportOperationAsync(
            $"جارٍ تصدير {ext.ToUpperInvariant()} بدقة {dpi:0} DPI...",
            $"تم إلغاء تصدير {ext.ToUpperInvariant()}",
            async token =>
            {
                IReadOnlyList<ExportArtifactResult> results = await Task.Run(
                    () => _exportService.ExportPagesRasterAsync(
                        outputPath,
                        dpi,
                        asJpeg: asJpeg,
                        pageRange: range,
                        includeBleed: includeBleed,
                        includeCropMarks: includeCropMarks,
                        includeRegistrationMarks: includeRegistrationMarks,
                        includeCutContour: includeCutContour,
                        cancellationToken: token),
                    token);

                if (results.Count > 0)
                {
                    ExportArtifactResult first = results[0];
                    StatusMessage = results.Count == 1
                        ? $"تم تصدير {ext.ToUpperInvariant()} ذرياً ({first.PixelWidth}×{first.PixelHeight} px @ {first.Dpi:0} DPI)"
                        : $"تم تصدير {results.Count} صفحات بصيغة {ext.ToUpperInvariant()} @ {first.Dpi:0} DPI";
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
