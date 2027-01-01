using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Interaction;
using Ziwa.Application.Printing;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering;
using Ziwa.Rendering.Assets;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private const long SmartOriginalByteLimit = 256L * 1024 * 1024;
    private AssetStore? _smartAssets;
    private SceneRenderer? _smartRenderer;
    private CancellationTokenSource? _smartImportLifetime;

    public bool CanImportSmartPhotos => _dialogs is not null && _imageImporter is IImageFileReader && _assetStore is not null;
    private SceneRenderer SmartPreviewRenderer => _smartRenderer ?? SceneRenderer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplySmartPrint))]
    private bool _isSmartImporting;

    [ObservableProperty] private string _smartImportStatus = string.Empty;

    private bool OwnsSmartDialog(OperationTicket source) =>
        IsSmartPrintOpen && ReferenceEquals(source, _smartSource) && SmartSourceIsCurrent;

    private void InitializeSmartImports()
    {
        if (_assetStore is not { } shared || _smartSource is not { } source || !OwnsSmartDialog(source))
            return;

        _smartImportLifetime = new CancellationTokenSource();
        if (CanImportSmartPhotos)
        {
            _smartAssets = shared.CreateStage(SmartOriginalByteLimit);
            _smartRenderer = SceneRenderer.WithAssetProvider(_smartAssets);
        }

        // Decode each page original just once, even if it occurs in several rows.
        var groups = SmartPrintRows.Take(SmartPrintPlanner.MaxCopies).GroupBy(r => r.Source.CurrentAssetId).ToArray();
        _ = LoadSmartThumbnailsAsync(shared, groups, source, _smartImportLifetime.Token);
    }

    private async Task LoadSmartThumbnailsAsync(AssetStore assets, IGrouping<AssetId, SmartPrintRow>[] groups,
        OperationTicket source, CancellationToken token)
    {
        foreach (var group in groups)
        {
            if (token.IsCancellationRequested || !OwnsSmartDialog(source))
                return;

            SKBitmap thumbnail;
            try
            {
                thumbnail = await Task.Run(() => assets.CreateThumbnail(group.Key), token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                if (token.IsCancellationRequested) { return; }
                _appLogger?.LogError("SmartPrint", "Could not load photo thumbnail.", ex);
                continue;
            }

            if (token.IsCancellationRequested || !OwnsSmartDialog(source))
            {
                thumbnail.Dispose();
                return;
            }
            foreach (SmartPrintRow row in group) { row.Thumbnail = thumbnail; }
        }
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ImportSmartPhotosAsync(CancellationToken ct)
    {
        if (ct.IsCancellationRequested || IsSmartImporting || !IsProjectEditable || !CanImportSmartPhotos ||
            _smartSource is not { } source || !OwnsSmartDialog(source) || _smartImportLifetime is not { } lifetime ||
            _smartAssets is not { } stage || _imageImporter is not IImageFileReader reader || _dialogs is not { } dialogs)
        {
            return;
        }

        using var attempt = CancellationTokenSource.CreateLinkedTokenSource(ct, lifetime.Token);
        CancellationToken token = attempt.Token;
        var pending = new List<SmartPrintRow>();
        IsSmartImporting = true;
        SmartImportStatus = string.Empty;
        try
        {
            // Native pickers may finish after the dialog closes, even when passed a token.
            var paths = await dialogs.PickOpenImagesAsync(token).WaitAsync(token);
            if (paths.Count == 0 || token.IsCancellationRequested || !OwnsSmartDialog(source) || !IsProjectEditable)
                return;

            int available = SmartPrintPlanner.MaxCopies - SmartPrintRows.Count(row => row.IsImported);
            PageModel page = ActivePage;
            using (AssetStore batch = stage.CreateStage(SmartOriginalByteLimit))
            {
                // Nothing in this batch is visible to previews or later imports until it finishes.
                await Task.Run(() => ReadSmartBatchAsync(reader, paths, page, batch, pending, available, token), token);
                if (token.IsCancellationRequested || !OwnsSmartDialog(source) || !IsProjectEditable)
                    return;

                int skipped = paths.Count - pending.Count;
                SmartImportStatus = skipped == 0 ? string.Empty : $"تم تخطّي {skipped} من الملفات غير الصالحة أو الزائدة عن الحد";
                if (pending.Count == 0) { return; }
                batch.Promote(pending.Select(row => row.Source.CurrentAssetId));
                foreach (SmartPrintRow row in pending) { AddSmartRow(row); }
                pending.Clear(); // The dialog now owns the thumbnails.
            }

            await PlanSmartPrintAsync(debounce: false);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested && OwnsSmartDialog(source))
            {
                SmartImportStatus = "تعذّر استيراد الصور";
                _appLogger?.LogError("SmartPrint", "Could not import photos.", ex);
            }
        }
        finally
        {
            foreach (SmartPrintRow row in pending) { row.Thumbnail?.Dispose(); }
            if (ReferenceEquals(source, _smartSource)) { IsSmartImporting = false; }
        }
    }

    private static async Task ReadSmartBatchAsync(IImageFileReader reader, IReadOnlyList<string> paths,
        PageModel page, AssetStore batch, List<SmartPrintRow> pending, int available, CancellationToken token)
    {
        foreach (string path in paths.Take(SmartPrintPlanner.MaxCopies))
        {
            token.ThrowIfCancellationRequested();
            if (pending.Count >= available) { break; }
            try
            {
                var file = await reader.ReadImageFileAsync(path, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                AssetId id = batch.RegisterAsset(file.Bytes.Span);
                if (!batch.TryGetMetadata(id, out AssetMetadata? meta) || meta is null) { continue; }
                RectMm bounds = CanvasImagePlacementPlanner.ComputeProportionalPlacementBounds(page, meta.WidthPx, meta.HeightPx);
                var image = new ImageNode(NodeId.New(), string.IsNullOrWhiteSpace(file.Name) ? "صورة" : file.Name,
                    bounds, id, id, CropSpec.Identity);
                token.ThrowIfCancellationRequested();
                pending.Add(new SmartPrintRow(image, included: true)
                {
                    IsImported = true,
                    Thumbnail = batch.CreateThumbnail(id),
                });
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException
                or ArgumentException or NotSupportedException or InvalidOperationException)
            {
                // An unreadable file must not discard other valid photos in the same selection.
            }
        }
    }

    private void PromoteSmartImports(SmartPrintLayout layout)
    {
        if (IsSmartImporting || _smartSource is not { } source || !OwnsSmartDialog(source) || !IsProjectEditable)
            throw new InvalidOperationException("تغيّرت الصفحة — لم يُطبّق التوزيع");

        var chosen = layout.Sheets.SelectMany(sheet => sheet).Select(p => p.SourceId).ToHashSet();
        var originals = SmartPrintRows.Where(row => row.IsImported && chosen.Contains(row.Source.Id))
            .Select(row => row.Source.CurrentAssetId).Distinct().ToArray();
        if (originals.Length == 0) { return; }
        if (_smartAssets is null) { throw new InvalidOperationException("صور التوزيع غير متاحة"); }
        _smartAssets.Promote(originals);
    }

    private void DisposeSmartImports()
    {
        var lifetime = _smartImportLifetime;
        _smartImportLifetime = null;
        lifetime?.Cancel();
        lifetime?.Dispose();
        _smartRenderer?.Dispose();
        _smartRenderer = null;
        _smartAssets?.Dispose();
        _smartAssets = null;
        var thumbnails = new HashSet<SKBitmap>(ReferenceEqualityComparer.Instance);
        foreach (SmartPrintRow row in SmartPrintRows)
        {
            if (row.Thumbnail is not { } thumbnail) { continue; }
            row.Thumbnail = null;
            if (thumbnails.Add(thumbnail)) { DisposeBitmapAfterCompositorPass(thumbnail); }
        }
        SmartImportStatus = string.Empty;
        IsSmartImporting = false;
    }
}
