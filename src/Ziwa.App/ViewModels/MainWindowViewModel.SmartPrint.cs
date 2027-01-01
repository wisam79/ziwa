using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using Ziwa.Application.Commands;
using Ziwa.Application.Printing;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;
using Ziwa.Rendering.PrePress;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private OperationTicket? _smartSource;
    private CancellationTokenSource? _smartPlanning;
    private SmartPrintPaper? _smartOriginalPaper;
    private SmartPrintPaper? _smartAlternatePaper;
    private SmartPrintSaving? _smartSaving;
    private PageModel? _smartDraftPage;
    private int _smartSheetIndex;
    private bool _changingSmartRows;
    private SKBitmap? _smartPreviewBitmap;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanOpenSmartPrint), nameof(CanApplySmartPrint))]
    private bool _isSmartPrintOpen;

    [ObservableProperty] private double _smartMarginMm;
    [ObservableProperty] private double _smartGapMm;
    [ObservableProperty] private bool _smartAllowRotation;
    [ObservableProperty] private bool _smartTrimMarks;
    [ObservableProperty] private string _smartPaperText = string.Empty;
    [ObservableProperty] private string _smartErrorText = string.Empty;
    [ObservableProperty] private bool _hasSmartSelection;
    [ObservableProperty] private IReadOnlyList<SmartPrintLayout> _smartAlternatives = [];
    [ObservableProperty] private SmartPrintLayout? _selectedSmartLayout;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplySmartPrint), nameof(CanPreviousSmartSheet), nameof(CanNextSmartSheet), nameof(SmartSavingText))]
    private bool _isSmartPlanning;

    public ObservableCollection<SmartPrintRow> SmartPrintRows { get; } = [];
    public SKBitmap? SmartPreviewBitmap => _smartPreviewBitmap;
    public bool HasSmartPhotos => SmartPrintRows.Count != 0;
    public bool CanOpenSmartPrint => !IsSmartPrintOpen && !IsSmartPrintRangeActive && IsProjectEditable &&
        CanExecutePrintOrExport && IsFreeformMode && !IsInlineTextEditOpen && !_session.IsInteracting &&
        (CanImportSmartPhotos || ActivePage.Nodes.Any(n => n is ImageNode { IsVisible: true, Opacity: > 0 }));
    public bool CanApplySmartPrint => IsSmartPrintOpen && IsProjectEditable && !IsSmartPlanning && !IsSmartImporting &&
        SelectedSmartLayout?.Paper is not null && _smartDraftPage is not null && SmartPreviewBitmap is not null &&
        SmartErrorText.Length == 0 && SmartSourceIsCurrent;
    public string SmartSavingText => _smartSaving is { } saving && SelectedSmartLayout is { } selected && !IsSmartPlanning
        ? $"الفاصل من {SmartGapMm:0.##} إلى {saving.GapMm:0.##} مم · الأوراق من {selected.Sheets.Length} إلى {saving.SheetCount}"
        : string.Empty;
    public bool CanPreviousSmartSheet => !IsSmartPlanning && SelectedSmartLayout is not null && _smartSheetIndex > 0;
    public bool CanNextSmartSheet => !IsSmartPlanning && SelectedSmartLayout is { } layout && _smartSheetIndex + 1 < layout.Sheets.Length;
    public string SmartPageText => SelectedSmartLayout is { } layout ? $"{_smartSheetIndex + 1} / {layout.Sheets.Length}" : string.Empty;
    public string SmartSummaryText => SelectedSmartLayout is { } layout
        ? $"{layout.Sheets.Sum(s => s.Length)} نسخة · استغلال {layout.UtilizationPercent:0.#}% · هدر {100 - layout.UtilizationPercent:0.#}%"
        : string.Empty;

    private bool SmartSourceIsCurrent => _smartSource is { } source && source.ExpectedGeneration == _session.Generation &&
        source.ExpectedRevision == _session.Revision && source.TargetPageId == ActivePage.Id && !_session.IsInteracting;

    private void RegisterSmartPrintCommand() => _commandRegistry.Register(new CommandDefinition(
        new CommandId("print.smartLayout"), "التوزيع الذكي للصور", string.Empty, "طباعة",
        () => CanOpenSmartPrint, StartSmartPrintAsync));

    [RelayCommand]
    private Task OpenSmartPrintAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("print.smartLayout"), ct);

    private async Task StartSmartPrintAsync(CancellationToken ct)
    {
        if (!CanOpenSmartPrint) { return; }
        ct.ThrowIfCancellationRequested();
        PageModel page = ActivePage;
        string printer = SelectedPrinter?.PrinterName ?? PrintCalibrationPlanner.VirtualPrinterName;
        var direction = page.WidthMm == page.HeightMm ? SelectedPrintOrientation :
            page.WidthMm > page.HeightMm ? PrintOrientationKind.Landscape : PrintOrientationKind.Portrait;
        _smartOriginalPaper = CalibrateSmartPaper(page, printer, direction);
        _smartAlternatePaper = null;
        if (page.WidthMm != page.HeightMm)
        {
            var opposite = direction == PrintOrientationKind.Portrait ? PrintOrientationKind.Landscape : PrintOrientationKind.Portrait;
            _smartAlternatePaper = CalibrateSmartPaper(page with { WidthMm = page.HeightMm, HeightMm = page.WidthMm }, printer, opposite);
        }
        if (_smartOriginalPaper is null && _smartAlternatePaper is null)
        {
            StatusMessage = "تعذّرت معايرة الورق. اختر طابعة أخرى أو الطابعة الافتراضية.";
            return;
        }
        SmartPaperText = $"{PageSizeMmText} · 1:1 · {printer}";
        var defaults = _preferences.Current.SmartPrint ?? new SmartPrintSettings();
        SmartMarginMm = defaults.MarginMm;
        SmartGapMm = defaults.GapMm;
        SmartAllowRotation = defaults.AllowRotation;
        SmartTrimMarks = defaults.TrimMarks;
        InitializeSmartOptions();
        _smartSource = _session.CreateOperationTicket(requireExactRevision: true);
        var selected = _session.SelectedNodeIds.ToHashSet();
        foreach (ImageNode image in page.Nodes.OfType<ImageNode>().Where(n => n.IsVisible && n.Opacity > 0))
        {
            AddSmartRow(new SmartPrintRow(image, included: true) { IsSelectedSource = selected.Contains(image.Id) });
        }

        HasSmartSelection = SmartPrintRows.Any(r => r.IsSelectedSource);
        IsSmartPrintOpen = true;
        InitializeSmartImports();
        if (HasSmartPhotos) { await PlanSmartPrintAsync(debounce: false, ct); }
    }

    private SmartPrintPaper? CalibrateSmartPaper(PageModel page, string printer, PrintOrientationKind orientation)
    {
        try
        {
            var capabilities = ResolvePrintCapabilities(printer, orientation);
            var ticket = new DirectPrintJobTicket(printer, DocumentTitle, orientation,
                Borderless: PrintBorderless, OffsetXMm: PrintOffsetXMm, OffsetYMm: PrintOffsetYMm);
            var calibration = PrintCalibrationPlanner.ComputeCalibrationPlan(page, capabilities, ticket);
            RectMm area = SmartPrintSheets.PrintableArea(page, calibration);
            return new SmartPrintPaper(page.WidthMm, page.HeightMm, area, orientation);
        }
        catch (Exception ex)
        {
            // Never advertise a layout calibrated against a different printer's fallback margins.
            _appLogger?.LogError("SmartPrint", $"Unavailable paper orientation: {orientation}", ex);
            return null;
        }
    }

    private void AddSmartRow(SmartPrintRow row)
    {
        SmartPrintRows.Add(row);
        row.PropertyChanged += OnSmartRowChanged;
        if (SmartPrintRows.Count == 1) { OnPropertyChanged(nameof(HasSmartPhotos)); }
    }

    [RelayCommand]
    private void CloseSmartPrint()
    {
        _smartSource = null;
        var pending = _smartPlanning;
        _smartPlanning = null;
        pending?.Cancel();
        IsSmartPrintOpen = false;
        IsSmartPlanning = false;
        DisposeSmartImports();
        foreach (SmartPrintRow row in SmartPrintRows) { row.PropertyChanged -= OnSmartRowChanged; }
        SmartPrintRows.Clear();
        OnPropertyChanged(nameof(HasSmartPhotos));
        _smartDraftPage = null;
        _smartOriginalPaper = null;
        _smartAlternatePaper = null;
        _smartSaving = null;
        SelectedSmartLayout = null;
        SmartAlternatives = [];
        SmartErrorText = string.Empty;
        SetSmartPreview(null);
    }

    private void OnSmartPrintSourceChanged()
    {
        OnPropertyChanged(nameof(CanOpenSmartPrint));
        if (IsSmartPrintOpen && !SmartSourceIsCurrent)
        {
            CloseSmartPrint();
            StatusMessage = "تغيّرت الصفحة — أُغلق التوزيع دون تطبيق";
        }
    }

    [RelayCommand] private void SmartSelectAll() => IncludeSmartRows(selectedOnly: false);
    [RelayCommand] private void SmartSelectSelection() => IncludeSmartRows(selectedOnly: true);

    private void IncludeSmartRows(bool selectedOnly)
    {
        if (selectedOnly && !HasSmartSelection) { return; }
        _changingSmartRows = true;
        try
        {
            foreach (SmartPrintRow row in SmartPrintRows) { row.Included = !selectedOnly || row.IsSelectedSource; }
        }
        finally { _changingSmartRows = false; }
        QueueSmartPlan();
    }

    private void OnSmartRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SmartPrintRow.Included) or nameof(SmartPrintRow.Pinned) or
            nameof(SmartPrintRow.WidthMm) or nameof(SmartPrintRow.HeightMm) or nameof(SmartPrintRow.Copies))
        {
            QueueSmartPlan();
        }
    }

    partial void OnSmartGapMmChanged(double value) => QueueSmartPlan();
    partial void OnSmartMarginMmChanged(double value) => QueueSmartPlan();
    partial void OnSmartAllowRotationChanged(bool value) => QueueSmartPlan();
    partial void OnSmartTrimMarksChanged(bool value) => QueueSmartPlan();

    [RelayCommand]
    private void ApplySmartSaving()
    {
        if (CanApplySmartPrint && _smartSaving is { } saving)
        {
            SmartGapMm = saving.GapMm;
        }
    }

    private void QueueSmartPlan()
    {
        if (IsSmartPrintOpen && !_changingSmartRows && HasSmartPhotos) { _ = PlanSmartPrintAsync(debounce: true); }
    }

    private SmartPrintSettings SmartSettings() => new(SmartMarginMm, SmartGapMm, SmartAllowRotation, SmartTrimMarks);

    private async Task PlanSmartPrintAsync(bool debounce, CancellationToken ct = default)
    {
        var pending = _smartPlanning;
        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _smartPlanning = attempt;
        pending?.Cancel();
        _smartSaving = null;
        _smartDraftPage = null;
        IsSmartPlanning = true;
        SmartErrorText = string.Empty;
        SelectedSmartLayout = null;
        SmartAlternatives = [];
        try
        {
            if (debounce) { await Task.Delay(140, attempt.Token); }
            attempt.Token.ThrowIfCancellationRequested();
            if (!SmartSourceIsCurrent || !HasSmartPhotos) { return; }
            var items = new List<SmartPrintItem>();
            var sources = new List<SceneNode>();
            foreach (SmartPrintRow row in SmartPrintRows.Where(r => r.Included))
            {
                if (row.Copies is < 1 or > SmartPrintPlanner.MaxCopies || row.Copies != Math.Truncate(row.Copies))
                {
                    throw new ArgumentException($"عدد النسخ يجب أن يكون عددًا صحيحًا من 1 إلى {SmartPrintPlanner.MaxCopies}.");
                }
                items.Add(new(row.Source.Id, row.WidthMm, row.HeightMm, (int)row.Copies, row.Pinned));
                sources.Add(row.Source);
            }

            // The same immutable snapshot drives the comparison, rendered preview and final pages.
            PageModel page = ActivePage with { Nodes = [.. sources] };
            int remaining = SchemaValidator.MaxPages - Document.Pages.Length;
            SmartPrintSettings settings = SmartSettings();
            if (_smartOriginalPaper is null && items.Any(i => i.Pinned))
            {
                throw new InvalidOperationException("تعذّرت معايرة اتجاه الورقة الأصلي للصور المثبّتة.");
            }
            SmartPrintPaper current = _smartOriginalPaper ?? _smartAlternatePaper!;
            SmartPrintPaper? alternate = _smartOriginalPaper is null ? null : _smartAlternatePaper;
            var comparison = await Task.Run(() => SmartPrintComparison.Plan(
                page, items, current, alternate, settings, remaining, attempt.Token), attempt.Token);
            if (attempt.IsCancellationRequested || !SmartSourceIsCurrent || _smartPlanning != attempt) { return; }
            _smartDraftPage = page;
            _smartSaving = comparison.Saving;
            SmartAlternatives = comparison.Layouts;
            SelectedSmartLayout = comparison.Layouts[0];
        }
        catch (OperationCanceledException) when (attempt.IsCancellationRequested)
        {
            if (_smartPlanning == attempt) { CloseSmartPrint(); }
        }
        catch (Exception ex)
        {
            if (_smartPlanning != attempt) { return; }
            SetSmartPreview(null);
            SmartErrorText = ex is ArgumentException or InvalidOperationException ? ex.Message : "تعذّر إعداد التوزيع";
        }
        finally
        {
            if (_smartPlanning == attempt)
            {
                _smartPlanning = null;
                IsSmartPlanning = false;
            }
        }
    }

    partial void OnSelectedSmartLayoutChanged(SmartPrintLayout? value)
    {
        _smartSheetIndex = 0;
        OnPropertyChanged(nameof(SmartSummaryText));
        OnPropertyChanged(nameof(SmartCostText));
        OnPropertyChanged(nameof(SmartSavingText));
        if (value?.Paper is { } paper)
        {
            string printer = SelectedPrinter?.PrinterName ?? PrintCalibrationPlanner.VirtualPrinterName;
            SmartPaperText = $"\u200E{paper.WidthMm:0.##} × {paper.HeightMm:0.##} mm · 1:1\u200E · {printer}";
        }
        UpdateSmartPreview();
    }

    [RelayCommand]
    private void SmartPreviousSheet()
    {
        if (!CanPreviousSmartSheet) { return; }
        _smartSheetIndex--;
        UpdateSmartPreview();
    }

    [RelayCommand]
    private void SmartNextSheet()
    {
        if (!CanNextSmartSheet) { return; }
        _smartSheetIndex++;
        UpdateSmartPreview();
    }

    private void UpdateSmartPreview()
    {
        OnPropertyChanged(nameof(SmartPageText));
        OnPropertyChanged(nameof(CanPreviousSmartSheet));
        OnPropertyChanged(nameof(CanNextSmartSheet));
        if (SelectedSmartLayout is not { Paper: { } paper } layout || _smartDraftPage is null || !SmartSourceIsCurrent) { return; }
        try
        {
            PageModel page = SmartPrintSheets.CreatePage(_smartDraftPage, layout, _smartSheetIndex, SmartTrimMarks);
            RectMm area = paper.PrintableArea;
            var spec = new PrintSheetPreviewSpec(page.WidthMm, page.HeightMm, area.X, area.Y, area.Width, area.Height,
                0, 0, page.WidthMm, page.HeightMm, Borderless: false, IncludeBleed: false, IncludeCropMarks: false,
                IncludeRegistrationMarks: false, IncludeCutContour: false, ClipsAtHardwareMargins: false, PreviewDpi: 96);
            SetSmartPreview(PrintSheetPreviewRenderer.RenderSheetPreviewBitmap(SmartPreviewRenderer, page, spec, maxEdgePx: 720));
            SmartErrorText = string.Empty;
        }
        catch (Exception ex)
        {
            _appLogger?.LogError("SmartPrint", "Could not render sheet preview.", ex);
            SetSmartPreview(null);
            SmartErrorText = "تعذّر رسم معاينة الورقة";
        }
        OnPropertyChanged(nameof(CanApplySmartPrint));
    }

    private void SetSmartPreview(SKBitmap? bitmap)
    {
        SKBitmap? previous = _smartPreviewBitmap;
        _smartPreviewBitmap = bitmap;
        OnPropertyChanged(nameof(SmartPreviewBitmap));
        DisposeBitmapAfterCompositorPass(previous);
    }

    [RelayCommand] private void ApplySmartPrint() => CommitSmartPrint(preparePrint: false);
    [RelayCommand] private void PrepareSmartPrint() => CommitSmartPrint(preparePrint: true);

    private void CommitSmartPrint(bool preparePrint)
    {
        if (!CanApplySmartPrint || SelectedSmartLayout is not { Paper: { } paper } layout ||
            _smartSource is not { } ticket || _smartDraftPage is not { } draft) { return; }
        SmartPrintSettings settings = SmartSettings();
        int firstIndex = Document.ActivePageIndex + 1;
        ZiwaDocument production;
        try
        {
            production = SmartPrintSheets.Insert(Document, layout, settings.TrimMarks, draft);
            if (!SchemaValidator.ValidateDocument(production).IsValid)
            {
                SmartErrorText = "تعذّر اعتماد الأوراق. تحقّق من المقاسات وعدد النسخ.";
                return;
            }
            PromoteSmartImports(layout);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            _appLogger?.LogError("SmartPrint", "Could not prepare production sheets.", ex);
            SmartErrorText = "تعذّر تجهيز الصور. راجع الدفعة وأعد المحاولة.";
            return;
        }
        IsPrintDialogOpen = false;
        CloseSmartPrint();
        if (!_session.TryApplyAsyncResult(ticket, "التوزيع الذكي للصور", _ => production))
        {
            StatusMessage = "تغيّرت الصفحة — لم يُطبّق التوزيع";
            return;
        }

        _preferences.Update(p => p with { SmartPrint = settings });
        PersistSmartOptions();
        StatusMessage = $"أُضيفت أوراق الطباعة: {layout.Sheets.Length} — بقيت الصفحة الأصلية دون تغيير";
        if (preparePrint) { OpenSmartPrintRange(firstIndex, layout.Sheets.Length, paper); }
    }
}
