using Avalonia.Controls.Notifications;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Scanner;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Scanner;
using Ziwa.Rendering.Ai;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    [RelayCommand] private void SplitScanCardHorizontal() => SplitSelectedScanCard(IdCardSplitAxis.HorizontalTopBottom);
    [RelayCommand] private void SplitScanCardVertical() => SplitSelectedScanCard(IdCardSplitAxis.VerticalLeftRight);

    [RelayCommand]
    private void AddManualScanRegion()
    {
        if (_scannerSourceFullWidthPx <= 0 || _scannerSourceFullHeightPx <= 0)
        {
            return;
        }

        DocumentQuadPx quad = DocumentQuadPx.CreateInsetDefault(_scannerSourceFullWidthPx, _scannerSourceFullHeightPx, marginRatio: 0.14);
        DocumentScanFilterKind filter = SelectedScanFilterOption?.Filter ?? DocumentScanFilterKind.MagicColor;
        ScannerRegions.Add(new DetectedDocumentRegion(
            Guid.NewGuid(),
            $"بطاقة / مستند #{ScannerRegions.Count + 1}",
            quad,
            Confidence: 1.0,
            Filter: filter));
        SelectedScannerRegionIndex = ScannerRegions.Count - 1;
        OnPropertyChanged(nameof(ScannerRegions));
        OnPropertyChanged(nameof(CanRemoveScanRegion));
        RefreshScannerRectifiedPreview();
    }

    [RelayCommand]
    private void RemoveSelectedScanRegion()
    {
        if (!CanRemoveScanRegion)
        {
            return;
        }

        int idx = SelectedScannerRegionIndex;
        ScannerRegions.RemoveAt(idx);
        SelectedScannerRegionIndex = Math.Clamp(idx, 0, ScannerRegions.Count - 1);
        OnPropertyChanged(nameof(ScannerRegions));
        OnPropertyChanged(nameof(CanRemoveScanRegion));
        RefreshScannerRectifiedPreview();
    }

    [RelayCommand]
    private void ApplyScanFilterToAllRegions()
    {
        DocumentScanFilterKind filter = SelectedScanFilterOption?.Filter ?? DocumentScanFilterKind.MagicColor;
        for (int i = 0; i < ScannerRegions.Count; i++)
        {
            ReplaceScannerRegion(i, ScannerRegions[i] with { Filter = filter });
        }

        OnPropertyChanged(nameof(ScannerRegions));
        RefreshScannerRectifiedPreview();
        ScannerStatusText = $"عُمّم فلتر «{DocumentScanFilterCatalog.GetTitleAr(filter)}»";
    }

    [RelayCommand(CanExecute = nameof(CanInsertScannedRegions))]
    private async Task InsertScannedToFreeformAsync(CancellationToken ct)
    {
        if (_scannerCoordinator is null || !CanInsertScannedRegions)
        {
            return;
        }

        IReadOnlyList<ScanExtractionRequestItem> items = BuildExtractionRequests();
        ScannerInsertionOutcome outcome = await _scannerCoordinator.ExtractAndInsertToFreeformAsync(_scannerSourceAssetId, items, ct);
        ScannerStatusText = outcome.MessageAr;
        StatusMessage = outcome.MessageAr;
        if (outcome.Succeeded)
        {
            ShowToast("الماسح الذكي", outcome.MessageAr, NotificationType.Success);
            CloseDocumentScanner();
        }
    }

    [RelayCommand(CanExecute = nameof(CanInsertScannedRegions))]
    private async Task InsertScannedToCollageAsync(CancellationToken ct)
    {
        if (_scannerCoordinator is null || !CanInsertScannedRegions)
        {
            return;
        }

        IReadOnlyList<ScanExtractionRequestItem> items = BuildExtractionRequests();
        ScannerInsertionOutcome outcome = await _scannerCoordinator.ExtractAndInsertToCollageAsync(
            _scannerSourceAssetId,
            items,
            _session.SelectedCollageSlotId,
            ct);
        ScannerStatusText = outcome.MessageAr;
        StatusMessage = outcome.MessageAr;
        if (outcome.Succeeded)
        {
            ShowToast("الماسح الذكي", outcome.MessageAr, NotificationType.Success);
            CloseDocumentScanner();
        }
    }

    [RelayCommand]
    private void CancelScannerOperation()
    {
        _scannerCoordinator?.CancelActiveOperation();
        ScannerStatusText = "جارٍ الإلغاء...";
    }

    [RelayCommand]
    private void CloseDocumentScanner()
    {
        if (IsScannerProcessing)
        {
            return;
        }

        IsDocumentScannerOpen = false;
        SetScannerSource(AssetId.Empty, null);
    }

    private void SetScannerSource(AssetId assetId, SKBitmap? source)
    {
        SKBitmap? oldSource = _scannerSourceBitmap;
        _scannerSourceAssetId = assetId;
        _scannerSourceFullWidthPx = 0;
        _scannerSourceFullHeightPx = 0;
        _scannerSourceBitmap = source;
        ScannerRegions.Clear();
        SelectedScannerRegionIndex = -1;
        RefreshScannerRectifiedPreview();
        OnPropertyChanged(nameof(ScannerSourceFullWidthPx));
        OnPropertyChanged(nameof(ScannerSourceFullHeightPx));
        OnPropertyChanged(nameof(ScannerSourceBitmap));
        OnPropertyChanged(nameof(CanRemoveScanRegion));
        DisposeBitmapAfterCompositorPass(oldSource);
    }

    private async Task OpenDocumentScannerCoreAsync(CancellationToken ct)
    {
        AssetId? candidate = TryGetSelectedOriginalOrFirstImageAsset();
        if (candidate is { IsEmpty: false } assetId)
        {
            await OpenScannerWithAssetAsync(assetId, ct);
            return;
        }

        await LoadScannerImageFromFileAsync(ct);
    }

    public async Task OpenScannerWithAssetAsync(AssetId assetId, CancellationToken ct = default)
    {
        if (_scannerCoordinator is null || _assetStore is null || assetId.IsEmpty || IsScannerProcessing)
        {
            return;
        }

        if (!_assetStore.TryGetEncodedBytes(assetId, out byte[]? encodedBytes) || encodedBytes is null)
        {
            StatusMessage = "تعذر العثور على الصورة";
            return;
        }

        SetScannerSource(assetId, AlphaMaskCompositor.DecodeNormalizedBytesToBitmap(encodedBytes, maxEdgePx: 1400));

        IsDocumentScannerOpen = true;
        ScanDetectionMode mode = SelectedScanDetectionModeOption?.Mode ?? ScanDetectionMode.AutoSingleOrMulti;
        await RunDetectionForCurrentAssetAsync(mode, ct);
    }

    private async Task RunDetectionForCurrentAssetAsync(ScanDetectionMode mode, CancellationToken ct)
    {
        if (_scannerCoordinator is null || _scannerSourceAssetId.IsEmpty)
        {
            return;
        }

        SKBitmap? source = _scannerSourceBitmap;
        ScannerDetectionOutcome outcome = await _scannerCoordinator.DetectAsync(_scannerSourceAssetId, mode, ct);
        if (!ReferenceEquals(source, _scannerSourceBitmap))
        {
            return;
        }

        if (!outcome.Succeeded || outcome.Detection is not { } detection)
        {
            ScannerStatusText = outcome.MessageAr;
            StatusMessage = outcome.MessageAr;
            return;
        }

        _scannerSourceFullWidthPx = detection.ImageWidthPx;
        _scannerSourceFullHeightPx = detection.ImageHeightPx;
        OnPropertyChanged(nameof(ScannerSourceFullWidthPx));
        OnPropertyChanged(nameof(ScannerSourceFullHeightPx));
        DocumentScanFilterKind filter = DefaultScanFilter.Filter;
        SelectedScannerRegionIndex = -1;
        ScannerRegions.Clear();
        foreach (DetectedDocumentRegion region in detection.Regions)
        {
            ScannerRegions.Add(region with { Filter = filter });
        }

        SelectedScannerRegionIndex = ScannerRegions.Count > 0 ? 0 : -1;
        OnPropertyChanged(nameof(ScannerRegions));
        OnPropertyChanged(nameof(CanRemoveScanRegion));
        RefreshScannerRectifiedPreview();
        ScannerStatusText = outcome.MessageAr;
        StatusMessage = outcome.MessageAr;
    }

    private void SplitSelectedScanCard(IdCardSplitAxis axis)
    {
        if (!IsScannerToolsEnabled || SelectedScannerRegionIndex < 0 || SelectedScannerRegionIndex >= ScannerRegions.Count)
        {
            return;
        }

        DetectedDocumentRegion target = ScannerRegions[SelectedScannerRegionIndex];
        (DocumentQuadPx first, DocumentQuadPx second) = target.Quad.SplitForIdCard(axis);
        string firstLabel = axis == IdCardSplitAxis.HorizontalTopBottom ? "بطاقة الهوية (أعلى)" : "بطاقة الهوية (أ)";
        string secondLabel = axis == IdCardSplitAxis.HorizontalTopBottom ? "بطاقة الهوية (أسفل)" : "بطاقة الهوية (ب)";

        int idx = SelectedScannerRegionIndex;
        ReplaceScannerRegion(idx, new DetectedDocumentRegion(Guid.NewGuid(), firstLabel, first, target.Confidence, target.Filter));
        ScannerRegions.Insert(idx + 1, new DetectedDocumentRegion(Guid.NewGuid(), secondLabel, second, target.Confidence, target.Filter));
        SelectedScannerRegionIndex = idx;
        OnPropertyChanged(nameof(ScannerRegions));
        OnPropertyChanged(nameof(CanRemoveScanRegion));
        RefreshScannerRectifiedPreview();
        ScannerStatusText = "قُسّمت البطاقة لإطارين";
    }

    private IReadOnlyList<ScanExtractionRequestItem> BuildExtractionRequests()
    {
        if (ScannerRegions.Count == 0)
        {
            return [];
        }

        if (InsertAllScannedRegions)
        {
            return ScannerRegions
                .Select(r => new ScanExtractionRequestItem(r.Id, r.LabelAr, r.Quad, r.Filter, r.RotationQuarterTurns))
                .ToArray();
        }

        DetectedDocumentRegion selected = ScannerRegions[SelectedScannerRegionIndex];
        return [new ScanExtractionRequestItem(selected.Id, selected.LabelAr, selected.Quad, selected.Filter, selected.RotationQuarterTurns)];
    }

    private AssetId? TryGetSelectedOriginalOrFirstImageAsset()
    {
        if (IsCollageSlotWithImageSelected && SelectedCollageSlot is { } slot)
        {
            return slot.OriginalAssetId ?? slot.AssignedAssetId;
        }

        if (SelectedNodes.Count == 1 && SelectedNodes[0] is ImageNode img)
        {
            return img.OriginalAssetId;
        }

        return ActivePage.Nodes.OfType<ImageNode>().FirstOrDefault()?.OriginalAssetId;
    }

    private void OnScannerCoordinatorStateChanged()
    {
        void Raise()
        {
            OnPropertyChanged(nameof(IsScannerProcessing));
            OnPropertyChanged(nameof(IsScannerToolsEnabled));
            NotifyScannerInsertCommands();
            if (_scannerCoordinator is { IsProcessing: true } coord)
            {
                ScannerStatusText = coord.ProcessingStatusAr;
            }
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            Raise();
        }
        else
        {
            Dispatcher.UIThread.Post(Raise);
        }
    }

    private static void DisposeBitmapAfterCompositorPass(SKBitmap? bitmap)
    {
        if (bitmap is null)
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => bitmap.Dispose(), DispatcherPriority.Background);
        }
        else
        {
            bitmap.Dispose();
        }
    }

    private void DisposeScannerResources()
    {
        if (_scannerCoordinator is not null)
        {
            _scannerCoordinator.StateChanged -= OnScannerCoordinatorStateChanged;
        }

        SKBitmap? oldSource = _scannerSourceBitmap;
        SKBitmap? oldPreview = _scannerRectifiedPreviewBitmap;
        _scannerSourceBitmap = null;
        _scannerRectifiedPreviewBitmap = null;
        oldSource?.Dispose();
        oldPreview?.Dispose();
    }
}
