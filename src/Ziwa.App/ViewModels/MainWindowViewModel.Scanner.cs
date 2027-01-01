using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using Ziwa.Application.Commands;
using Ziwa.Application.Scanner;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Scanner;
using Ziwa.Infrastructure.Scanner;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private DocumentScannerCoordinator? _scannerCoordinator;
    private AssetId _scannerSourceAssetId;
    private int _scannerSourceFullWidthPx;
    private int _scannerSourceFullHeightPx;
    private SKBitmap? _scannerSourceBitmap;
    private SKBitmap? _scannerRectifiedPreviewBitmap;
    private bool _replacingScannerRegion;
    private bool _syncingRegionFilter;

    private DocumentScanFilterOption DefaultScanFilter =>
        AvailableScanFilterOptions.FirstOrDefault(option => option.Filter == _preferences.Current.LastScanFilter)
        ?? AvailableScanFilterOptions.First(option => option.Filter == DocumentScanFilterKind.MagicColor);

    [ObservableProperty] private bool _isDocumentScannerOpen;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InsertScannedToFreeformCommand), nameof(InsertScannedToCollageCommand))]
    private int _selectedScannerRegionIndex = -1;

    [ObservableProperty]
    private DocumentScanFilterOption _selectedScanFilterOption = new(
        DocumentScanFilterKind.MagicColor,
        DocumentScanFilterCatalog.GetTitleAr(DocumentScanFilterKind.MagicColor));

    [ObservableProperty]
    private DocumentScanModeOption _selectedScanDetectionModeOption = new(
        ScanDetectionMode.AutoSingleOrMulti,
        DocumentScanModeCatalog.GetTitleAr(ScanDetectionMode.AutoSingleOrMulti));

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(InsertScannedToFreeformCommand), nameof(InsertScannedToCollageCommand))]
    private bool _insertAllScannedRegions = true;

    [ObservableProperty] private string _scannerStatusText = "اختر صورة ممسوحة";
    [ObservableProperty] private string _scannerPreviewSummaryText = string.Empty;

    public ObservableCollection<DetectedDocumentRegion> ScannerRegions { get; } = [];

    public IReadOnlyList<DocumentScanFilterOption> AvailableScanFilterOptions { get; } =
        DocumentScanFilterCatalog.All
            .Select(f => new DocumentScanFilterOption(f, DocumentScanFilterCatalog.GetTitleAr(f)))
            .ToArray();

    public IReadOnlyList<DocumentScanModeOption> AvailableScanDetectionModeOptions { get; } =
        DocumentScanModeCatalog.All
            .Select(m => new DocumentScanModeOption(m, DocumentScanModeCatalog.GetTitleAr(m)))
            .ToArray();

    public SKBitmap? ScannerSourceBitmap => _scannerSourceBitmap;
    public int ScannerSourceFullWidthPx => _scannerSourceFullWidthPx;
    public int ScannerSourceFullHeightPx => _scannerSourceFullHeightPx;
    public SKBitmap? ScannerRectifiedPreviewBitmap => _scannerRectifiedPreviewBitmap;

    public bool IsScannerProcessing => _scannerCoordinator?.IsProcessing == true;
    public bool IsScannerToolsEnabled => !IsScannerProcessing;
    private bool HasSelectedScanRegion => SelectedScannerRegionIndex >= 0 && SelectedScannerRegionIndex < ScannerRegions.Count;
    public bool CanRemoveScanRegion => ScannerRegions.Count > 1 && HasSelectedScanRegion;
    private bool CanInsertScannedRegions => IsScannerToolsEnabled && !_scannerSourceAssetId.IsEmpty &&
        ScannerRegions.Count > 0 && (InsertAllScannedRegions || HasSelectedScanRegion);

    private void NotifyScannerInsertCommands()
    {
        InsertScannedToFreeformCommand.NotifyCanExecuteChanged();
        InsertScannedToCollageCommand.NotifyCanExecuteChanged();
    }

    private void InitializeScannerIntegration(DocumentScannerCoordinator? scannerCoordinator)
    {
        _scannerCoordinator = scannerCoordinator;
        ScannerRegions.CollectionChanged += (_, _) => NotifyScannerInsertCommands();
        if (_scannerCoordinator is not null)
        {
            _scannerCoordinator.StateChanged += OnScannerCoordinatorStateChanged;
        }

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("scanner.open"),
            "الماسح الذكي للمستندات والبطاقات",
            "Ctrl+Shift+D",
            "ماسح ضوئي",
            () => _scannerCoordinator is not null && _assetStore is not null && IsScannerToolsEnabled,
            OpenDocumentScannerCoreAsync));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("scanner.openFromFile"),
            "فتح صورة في الماسح الضوئي…",
            string.Empty,
            "ماسح ضوئي",
            () => _scannerCoordinator is not null && _imageImporter is not null && _dialogs is not null && IsScannerToolsEnabled,
            LoadScannerImageFromFileAsync));
    }

    private void ReplaceScannerRegion(int index, DetectedDocumentRegion updated)
    {
        int selected = SelectedScannerRegionIndex;
        _replacingScannerRegion = true;
        try
        {
            ScannerRegions[index] = updated;
            SelectedScannerRegionIndex = selected;
        }
        finally
        {
            _replacingScannerRegion = false;
        }
    }

    partial void OnSelectedScannerRegionIndexChanged(int value)
    {
        if (_replacingScannerRegion)
        {
            return;
        }

        if (value >= 0 && value < ScannerRegions.Count)
        {
            DocumentScanFilterKind filter = ScannerRegions[value].Filter;
            DocumentScanFilterOption? match = AvailableScanFilterOptions.FirstOrDefault(o => o.Filter == filter);
            if (match is not null && !Equals(SelectedScanFilterOption, match))
            {
                _syncingRegionFilter = true;
                try
                {
                    SelectedScanFilterOption = match;
                }
                finally
                {
                    _syncingRegionFilter = false;
                }
            }
        }

        RefreshScannerRectifiedPreview();
        OnPropertyChanged(nameof(CanRemoveScanRegion));
    }

    partial void OnSelectedScanFilterOptionChanged(DocumentScanFilterOption value)
    {
        if (value is null || _syncingRegionFilter || _isApplyingStickyPreferences)
        {
            return;
        }

        if (!_replacingScannerRegion)
        {
            _preferences.Update(p => p with { LastScanFilter = value.Filter });
        }

        if (SelectedScannerRegionIndex < 0 || SelectedScannerRegionIndex >= ScannerRegions.Count)
        {
            return;
        }

        DetectedDocumentRegion current = ScannerRegions[SelectedScannerRegionIndex];
        if (current.Filter != value.Filter)
        {
            ReplaceScannerRegion(SelectedScannerRegionIndex, current with { Filter = value.Filter });
            OnPropertyChanged(nameof(ScannerRegions));
            RefreshScannerRectifiedPreview();
        }
    }

    partial void OnSelectedScanDetectionModeOptionChanged(DocumentScanModeOption value)
    {
        if (value is null)
        {
            return;
        }

        if (!_isApplyingStickyPreferences)
        {
            _preferences.Update(p => p with { LastScanDetectionMode = value.Mode });
        }

        if (!IsDocumentScannerOpen || IsScannerProcessing || _scannerSourceAssetId.IsEmpty)
        {
            return;
        }

        _ = RunDetectionForCurrentAssetSafeAsync(value.Mode);
    }

    private async Task RunDetectionForCurrentAssetSafeAsync(ScanDetectionMode mode)
    {
        try
        {
            await RunDetectionForCurrentAssetAsync(mode, CancellationToken.None);
        }
        catch (Exception ex)
        {
            ScannerStatusText = $"تعذر الكشف عن الحواف: {ex.Message}";
        }
    }

    public void UpdateScannerRegionCorner(int regionIndex, int cornerIndex, PointPx newPointPx, bool refreshRectifiedPreview = true)
    {
        if (!IsScannerToolsEnabled ||
            regionIndex < 0 ||
            regionIndex >= ScannerRegions.Count ||
            _scannerSourceFullWidthPx <= 0 ||
            _scannerSourceFullHeightPx <= 0)
        {
            return;
        }

        DetectedDocumentRegion current = ScannerRegions[regionIndex];
        DocumentQuadPx updatedQuad = current.Quad.WithCorner(
            cornerIndex,
            newPointPx,
            _scannerSourceFullWidthPx,
            _scannerSourceFullHeightPx);

        if (!Equals(updatedQuad, current.Quad))
        {
            ReplaceScannerRegion(regionIndex, current with { Quad = updatedQuad });
            OnPropertyChanged(nameof(ScannerRegions));
            if (refreshRectifiedPreview && regionIndex == SelectedScannerRegionIndex)
            {
                RefreshScannerRectifiedPreview();
            }
        }
    }

    public void RefreshScannerRectifiedPreview()
    {
        SKBitmap? oldPreview = _scannerRectifiedPreviewBitmap;
        SKBitmap? nextPreview = null;

        if (_scannerSourceBitmap is { Handle: not 0 } src &&
            SelectedScannerRegionIndex >= 0 &&
            SelectedScannerRegionIndex < ScannerRegions.Count)
        {
            DetectedDocumentRegion region = ScannerRegions[SelectedScannerRegionIndex];
            nextPreview = OpenCvDocumentScanner.RenderLiveRectifiedPreviewBitmap(
                src,
                region.Quad,
                _scannerSourceFullWidthPx,
                _scannerSourceFullHeightPx,
                region.Filter,
                maxPreviewEdgePx: 540,
                rotationQuarterTurns: region.RotationQuarterTurns);

            (int outW, int outH) = region.Quad.ComputeOutputDimensionsPx(maxEdgePx: 4096, rotationQuarterTurns: region.RotationQuarterTurns);
            string rotSuffix = (region.RotationQuarterTurns % 4) != 0 ? $" · {(region.RotationQuarterTurns % 4) * 90}°" : string.Empty;
            ScannerPreviewSummaryText = $"{region.LabelAr} · {outW}×{outH} px · {DocumentScanFilterCatalog.GetTitleAr(region.Filter)}{rotSuffix}";
        }
        else
        {
            ScannerPreviewSummaryText = string.Empty;
        }

        _scannerRectifiedPreviewBitmap = nextPreview;
        OnPropertyChanged(nameof(ScannerRectifiedPreviewBitmap));
        DisposeBitmapAfterCompositorPass(oldPreview);
    }

    [RelayCommand] private Task OpenDocumentScannerAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("scanner.open"), ct);

    [RelayCommand]
    private async Task LoadScannerImageFromFileAsync(CancellationToken ct)
    {
        if (_imageImporter is null || _dialogs is null)
        {
            StatusMessage = "الاستيراد غير مهيأ";
            return;
        }

        string? filePath = await _dialogs.PickOpenImageAsync(ct);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        try
        {
            AssetId assetId = await _imageImporter.ImportImageFileAsync(filePath, ct);
            await OpenScannerWithAssetAsync(assetId, ct);
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "أُلغي فتح الصورة";
        }
        catch (Exception ex)
        {
            StatusMessage = $"تعذر الفتح في الماسح: {ex.Message}";
        }
    }

    [RelayCommand]
    private void ResetSelectedScanRegionToFullImage()
    {
        if (!IsScannerToolsEnabled ||
            SelectedScannerRegionIndex < 0 ||
            SelectedScannerRegionIndex >= ScannerRegions.Count ||
            _scannerSourceFullWidthPx <= 1 ||
            _scannerSourceFullHeightPx <= 1)
        {
            return;
        }

        double maxW = _scannerSourceFullWidthPx - 1.0;
        double maxH = _scannerSourceFullHeightPx - 1.0;
        var fullQuad = new DocumentQuadPx(
            new PointPx(0.0, 0.0),
            new PointPx(maxW, 0.0),
            new PointPx(maxW, maxH),
            new PointPx(0.0, maxH));

        DetectedDocumentRegion current = ScannerRegions[SelectedScannerRegionIndex];
        ReplaceScannerRegion(SelectedScannerRegionIndex, current with { Quad = fullQuad });
        OnPropertyChanged(nameof(ScannerRegions));
        RefreshScannerRectifiedPreview();
        ScannerStatusText = "ضُبط الإطار";
    }

    [RelayCommand]
    private async Task RedetectScanRegionsAsync(CancellationToken ct)
    {
        if (_scannerCoordinator is not null && !_scannerSourceAssetId.IsEmpty)
        {
            ScanDetectionMode mode = SelectedScanDetectionModeOption?.Mode ?? ScanDetectionMode.AutoSingleOrMulti;
            await RunDetectionForCurrentAssetAsync(mode, ct);
        }
    }

    [RelayCommand]
    private void RotateSelectedScanRegion()
    {
        if (!IsScannerToolsEnabled || SelectedScannerRegionIndex < 0 || SelectedScannerRegionIndex >= ScannerRegions.Count)
        {
            return;
        }

        DetectedDocumentRegion current = ScannerRegions[SelectedScannerRegionIndex];
        int nextTurns = (current.RotationQuarterTurns + 1) % 4;
        ReplaceScannerRegion(SelectedScannerRegionIndex, current with { RotationQuarterTurns = nextTurns });
        OnPropertyChanged(nameof(ScannerRegions));
        RefreshScannerRectifiedPreview();
    }
}
