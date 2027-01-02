using System.Collections.Immutable;
using Avalonia.Threading;
using SkiaSharp;
using Ziwa.Application.Ai;
using Ziwa.Application.Collage;
using Ziwa.Application.Interaction;
using Ziwa.Application.Persistence;
using Ziwa.Application.Session;
using Ziwa.Domain.Ai;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Ai;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private bool CanFinishImageImport(OperationTicket scope)
    {
        if (!IsCurrentPage(scope)) { return false; }
        if (scope.Token.IsCancellationRequested)
        {
            StatusMessage = "تم إلغاء استيراد الصور";
            return false;
        }

        if (scope.ExpectedRevision != _session.Revision || _session.IsInteracting ||
            (scope.TargetSlotId is { } slot && slot != _session.SelectedCollageSlotId) ||
            (scope.TargetNodeId is { } node && (_session.SelectedNodeIds is not [var selected] || selected != node)))
        {
            StatusMessage = "لم تُدرج الصور لأن الصفحة أو التحديد تغيّر";
            return false;
        }

        return true;
    }

    private async Task ImportImageCoreAsync(CancellationToken ct)
    {
        if (_imageImporter is null || _dialogs is null)
        {
            StatusMessage = "الاستيراد غير مهيأ";
            return;
        }

        var scope = _session.CreateOperationTicket(token: ct,
            targetSlotId: IsCollageSlotSelected ? _session.SelectedCollageSlotId : null, requireExactRevision: true);
        IReadOnlyList<string> filePaths = await _dialogs.PickOpenImagesAsync(ct);
        if (filePaths.Count == 0 || !CanFinishImageImport(scope))
        {
            return;
        }

        try
        {
            var imported = new List<(AssetId Id, string Name)>(filePaths.Count);
            foreach (string path in filePaths)
            {
                AssetId id = await _imageImporter.ImportImageFileAsync(path, ct);
                if (!CanFinishImageImport(scope)) { return; }
                imported.Add((id, Path.GetFileNameWithoutExtension(path)));
            }

            if (ActivePage.CollageLayout is not null)
            {
                _session.ApplyCommand(scope.TargetSlotId is null ? "إضافة صور الكولاج" : "صورة الخانة", doc =>
                {
                    IEnumerable<AssetId> pending = imported.Select(x => x.Id);
                    if (scope.TargetSlotId is { } sid)
                    {
                        doc = CollageOperations.AssignAssetToSlot(doc, sid, imported[0].Id);
                        if (imported.Count == 1) { return doc; }
                        pending = pending.Skip(1);
                    }

                    ZiwaDocument enqueued = CollageOperations.EnqueuePendingAssets(doc, pending);
                    return CollageOperations.AutoDistributePendingToSlots(enqueued);
                });
                StatusMessage = imported.Count == 1
                    ? "أُضيفت صورة الكولاج"
                    : $"أُضيفت {imported.Count} صور كولاج";
                return;
            }

            var createdIds = new List<NodeId>(imported.Count);
            _session.ApplyCommand(imported.Count == 1 ? "إدراج صورة" : $"إدراج {imported.Count} صور", doc =>
            {
                ZiwaDocument current = doc;
                PageModel page = current.ActivePage;
                for (int i = 0; i < imported.Count; i++)
                {
                    (AssetId importedId, string name) = imported[i];
                    AssetPixelDimensions? dims = _assetRegistrar?.TryGetAssetDimensions(importedId);
                    RectMm bounds = CanvasImagePlacementPlanner.ComputeProportionalPlacementBounds(
                        page,
                        dims?.WidthPx ?? 0,
                        dims?.HeightPx ?? 0,
                        anchorMm: null,
                        batchIndex: i,
                        batchCount: imported.Count);
                    var node = new ImageNode(
                        Id: NodeId.New(),
                        Name: string.IsNullOrWhiteSpace(name) ? "صورة" : name,
                        BoundsMm: bounds,
                        CurrentAssetId: importedId,
                        OriginalAssetId: importedId,
                        Crop: CropSpec.Identity);
                    current = FreeformSceneOperations.AddNode(current, node);
                    createdIds.Add(node.Id);
                }

                return current;
            });

            if (createdIds.Count > 0)
            {
                _session.SetSelection([.. createdIds]);
            }

            StatusMessage = imported.Count == 1
                ? "أُدرجت الصورة"
                : $"أُدرجت {imported.Count} صور";
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "تم إلغاء استيراد الصورة";
        }
        catch (Exception ex)
        {
            StatusMessage = $"تعذر استيراد الصورة: {ex.Message}";
        }
    }

    private async Task ReplaceSelectedPhotoCoreAsync(CancellationToken ct)
    {
        if (_imageImporter is null || _dialogs is null || !CanReplaceSelectedPhoto)
        {
            return;
        }

        SlotId? slot = IsCollageSlotSelected ? _session.SelectedCollageSlotId : null;
        SceneNode? target = slot is null ? SelectedNodes.SingleOrDefault() : null;
        if (slot is null && target is not { IsLocked: false }) { return; }
        var scope = _session.CreateOperationTicket(target?.Id, ct, slot, requireExactRevision: true);
        string? filePath = await _dialogs.PickOpenImageAsync(ct);
        if (string.IsNullOrWhiteSpace(filePath) || !CanFinishImageImport(scope))
        {
            return;
        }

        try
        {
            AssetId importedId = await _imageImporter.ImportImageFileAsync(filePath, ct);
            if (!CanFinishImageImport(scope)) { return; }
            if (slot is { } sid)
            {
                _session.ApplyCommand("استبدال صورة الخانة", doc => CollageOperations.AssignAssetToSlot(doc, sid, importedId));
                StatusMessage = "تم استبدال صورة الخانة";
            }
            else if (target is ImageNode or ShapeNode { Fill: ImageShapeFill })
            {
                string? nextName = target is ImageNode ? Path.GetFileNameWithoutExtension(filePath) : null;
                _session.ApplyCommand(
                    "استبدال الصورة",
                    doc => FreeformSceneOperations.ReplaceImageAsset(doc, target.Id, importedId, nextName));
                StatusMessage = "استُبدلت الصورة";
            }
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "تم إلغاء استبدال الصورة";
        }
        catch (Exception ex)
        {
            StatusMessage = $"تعذر استبدال الصورة: {ex.Message}";
        }
    }

    private async Task PasteFromClipboardCoreAsync(CancellationToken ct)
    {
        ClipboardPasteData? external = _dialogs is { HasClipboardAccess: true }
            ? await _dialogs.TryReadClipboardPasteDataAsync(ct)
            : null;

        if (external?.RasterPngBytes is { Length: > 0 } pngBytes && _assetStore is not null)
        {
            try
            {
                AssetId pastedAssetId = _assetStore.RegisterAsset(pngBytes);
                if (IsCollageSlotSelected && _session.SelectedCollageSlotId is { } sid)
                {
                    _session.ApplyCommand("لصق صورة الخانة", doc => CollageOperations.AssignAssetToSlot(doc, sid, pastedAssetId));
                    StatusMessage = "لُصقت صورة الخانة";
                    return;
                }

                if (ActivePage.CollageLayout is not null)
                {
                    _session.ApplyCommand("لصق صورة الكولاج", doc =>
                    {
                        ZiwaDocument enqueued = CollageOperations.EnqueuePendingAssets(doc, [pastedAssetId]);
                        return CollageOperations.AutoDistributePendingToSlots(enqueued);
                    });
                    StatusMessage = "لُصقت صورة الكولاج";
                    return;
                }

                AssetPixelDimensions? dims = _assetRegistrar?.TryGetAssetDimensions(pastedAssetId);
                RectMm bounds = CanvasImagePlacementPlanner.ComputeProportionalPlacementBounds(
                    ActivePage,
                    dims?.WidthPx ?? 0,
                    dims?.HeightPx ?? 0);
                var node = new ImageNode(
                    Id: NodeId.New(),
                    Name: "صورة من الحافظة",
                    BoundsMm: bounds,
                    CurrentAssetId: pastedAssetId,
                    OriginalAssetId: pastedAssetId,
                    Crop: CropSpec.Identity);
                _session.ApplyCommand("لصق صورة من الحافظة", doc => FreeformSceneOperations.AddNode(doc, node));
                _session.SetSelection([node.Id]);
                StatusMessage = "لُصقت الصورة";
                return;
            }
            catch (Exception ex)
            {
                StatusMessage = $"تعذر اللصق: {ex.Message}";
                return;
            }
        }

        if (external?.FilePaths is { Count: > 0 } filePaths)
        {
            await HandleDroppedPathsAsync(filePaths, ct: ct);
            return;
        }

        if (IsCollageSlotSelected &&
            _session.SelectedCollageSlotId is { } targetSlotId &&
            string.IsNullOrWhiteSpace(external?.InternalJsonPayload) &&
            _copiedCollageSlot is { } slotCopy)
        {
            _session.ApplyCommand("لصق في خانة الكولاج", doc => CollageOperations.CopySlotToSlot(doc, slotCopy, targetSlotId));
            StatusMessage = $"لُصقت الخانة #{(SelectedCollageSlot?.Index ?? 0) + 1}";
            return;
        }

        string? payload = !string.IsNullOrWhiteSpace(external?.InternalJsonPayload)
            ? external.InternalJsonPayload
            : _internalClipboard;

        Func<AssetId, bool> assetExists = id => _assetStore is null ||
            (id.Value.StartsWith("svg-", StringComparison.Ordinal)
                ? _assetStore.TryGetSanitizedSvg(id, out _)
                : _assetStore.TryGetMetadata(id, out _));

        if (ClipboardPayloadSerializer.TryDeserializeAndClone(payload, out ImmutableArray<SceneNode> clones, assetExists: assetExists))
        {
            _session.ApplyCommand("لصق عناصر", doc =>
            {
                ZiwaDocument current = doc;
                foreach (SceneNode clone in clones)
                {
                    current = FreeformSceneOperations.AddNode(current, clone);
                }

                return current;
            });
            _session.SetSelection([.. clones.Select(c => c.Id)]);
            StatusMessage = $"تم لصق {clones.Length} عنصر بأمان";
        }
        else if (!string.IsNullOrWhiteSpace(payload) &&
                 ClipboardPayloadSerializer.TryDeserializeAndClone(payload, out _))
        {
            StatusMessage = "تعذر اللصق — بعض صور العنصر غير موجودة في المشروع الحالي";
        }
    }

    private async Task RemoveBackgroundCoreAsync(CancellationToken ct)
    {
        if (_aiCoordinator is not null)
        {
            AiOperationOutcome outcome = await _aiCoordinator.RemoveBackgroundForSelectionAsync(ct);
            StatusMessage = outcome.MessageAr;
        }
    }

    private async Task OpenMaskEditorCoreAsync(CancellationToken ct)
    {
        if (_aiCoordinator is null || _assetStore is null)
        {
            return;
        }

        PreparedMaskEditorContext? prepared = await _aiCoordinator.PrepareMaskEditorForSelectionAsync(ct);
        if (prepared is null)
        {
            return;
        }

        if (!_assetStore.TryGetEncodedBytes(prepared.Prepared.OriginalAssetId, out byte[]? originalBytes) || originalBytes is null)
        {
            StatusMessage = "تعذر تحميل الأصل";
            return;
        }

        SKBitmap originalBmp = AlphaMaskCompositor.DecodeNormalizedBytesToBitmap(originalBytes);
        var editable = new EditableAlphaMask(
            prepared.Prepared.WidthPx,
            prepared.Prepared.HeightPx,
            prepared.Prepared.CurrentAlphaMask,
            prepared.Prepared.AutoAiAlphaMask);
        SKBitmap cutoutBmp = AlphaMaskCompositor.BuildCutoutPreviewBitmap(originalBmp, editable.AlphaSpan);

        CloseMaskEditor();
        _preparedMaskContext = prepared;
        _maskEditorOriginalBitmap = originalBmp;
        _maskEditorCutoutBitmap = cutoutBmp;
        _activeMaskSession = editable;
        MaskEditorTargetTitle = prepared.TargetDisplayName;
        SelectedMaskBrushMode = MaskBrushMode.Erase;
        SelectedMaskPreviewMode = MaskPreviewMode.AfterCheckerboard;
        MaskSplitRatio = 0.50;
        RefreshMaskEditorBindings();
        IsMaskEditorOpen = true;
        StatusMessage = "محرر القناع جاهز";
    }

    private async Task AutoFrameFaceCoreAsync(CancellationToken ct)
    {
        if (_aiCoordinator is not null)
        {
            IdPhotoFramingPreset preset = SelectedFramingPresetOption?.Preset ?? IdPhotoFramingPreset.AutoByAspect;
            AiOperationOutcome outcome = await _aiCoordinator.AutoFrameFaceForSelectionAsync(preset, ct);
            StatusMessage = outcome.MessageAr;
        }
    }

    private async Task EnhancePhotoCloudCoreAsync(CancellationToken ct)
    {
        if (_cloudAiCoordinator is not null)
        {
            AiOperationOutcome outcome = await _cloudAiCoordinator.EnhanceSelectedPhotoAsync(fidelity: 0.7, ct);
            StatusMessage = outcome.MessageAr;
        }
    }

    private void OnAiCoordinatorStateChanged()
    {
        void Raise()
        {
            OnPropertyChanged(nameof(IsAiBusy));
            OnPropertyChanged(nameof(IsAiIdle));
            OnPropertyChanged(nameof(AiBusyStatusText));
            OnPropertyChanged(nameof(IsCloudAiBusy));
            OnPropertyChanged(nameof(IsAnyAiBusy));
            OnPropertyChanged(nameof(IsAllAiIdle));
            OnPropertyChanged(nameof(CloudAiBusyStatusText));
            OnPropertyChanged(nameof(CloudQuotaBadgeText));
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

    private void RefreshMaskEditorBindings()
    {
        MaskEditorRevision++;
        OnPropertyChanged(nameof(ActiveMaskSession));
        OnPropertyChanged(nameof(MaskEditorOriginalBitmap));
        OnPropertyChanged(nameof(MaskEditorCutoutBitmap));
        OnPropertyChanged(nameof(CanUndoMaskStroke));
        OnPropertyChanged(nameof(CanRedoMaskStroke));
    }

    private void DisposeAiResources()
    {
        if (_aiCoordinator is not null)
        {
            _aiCoordinator.StateChanged -= OnAiCoordinatorStateChanged;
        }

        if (_cloudAiCoordinator is not null)
        {
            _cloudAiCoordinator.StateChanged -= OnAiCoordinatorStateChanged;
        }

        IsMaskEditorOpen = false;
        _preparedMaskContext = null;
        _activeMaskSession = null;
        SKBitmap? oldOriginal = _maskEditorOriginalBitmap;
        SKBitmap? oldCutout = _maskEditorCutoutBitmap;
        _maskEditorOriginalBitmap = null;
        _maskEditorCutoutBitmap = null;
        oldOriginal?.Dispose();
        oldCutout?.Dispose();
    }
}
