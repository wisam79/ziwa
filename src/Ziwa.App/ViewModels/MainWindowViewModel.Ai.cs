using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Ai;
using Ziwa.Application.Collage;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Ai;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Ai;
using Ziwa.Rendering.Assets;

namespace Ziwa.App.ViewModels;

public sealed record MaskPreviewModeOption(MaskPreviewMode Mode, string TitleAr);

public sealed record IdPhotoFramingPresetOption(IdPhotoFramingPreset Preset, string TitleAr);

public sealed partial class MainWindowViewModel
{
    private OfflineAiCoordinator? _aiCoordinator;
    private CloudAiCoordinator? _cloudAiCoordinator;
    private IImageAssetImporter? _imageImporter;
    private AssetStore? _assetStore;
    private IProjectDialogs? _dialogs;

    private PreparedMaskEditorContext? _preparedMaskContext;
    private EditableAlphaMask? _activeMaskSession;
    private SKBitmap? _maskEditorOriginalBitmap;
    private SKBitmap? _maskEditorCutoutBitmap;

    [ObservableProperty]
    private bool _isMaskEditorOpen;

    [ObservableProperty]
    private string _maskEditorTargetTitle = string.Empty;

    [ObservableProperty]
    private MaskBrushMode _selectedMaskBrushMode = MaskBrushMode.Erase;

    [ObservableProperty]
    private MaskPreviewMode _selectedMaskPreviewMode = MaskPreviewMode.AfterCheckerboard;

    [ObservableProperty]
    private MaskPreviewModeOption _selectedMaskPreviewModeOption = new(MaskPreviewMode.AfterCheckerboard, "بعد العزل (خلفية شفافة)");

    [ObservableProperty]
    private double _maskBrushRadiusPx = 28.0;

    [ObservableProperty]
    private double _maskBrushSoftness = 0.55;

    [ObservableProperty]
    private double _maskSplitRatio = 0.50;

    [ObservableProperty]
    private IdPhotoFramingPresetOption _selectedFramingPresetOption = new(IdPhotoFramingPreset.AutoByAspect, IdPhotoFramingCatalog.GetDisplayTitleAr(IdPhotoFramingPreset.AutoByAspect));

    public IReadOnlyList<MaskPreviewModeOption> AvailableMaskPreviewModes { get; } =
    [
        new(MaskPreviewMode.AfterCheckerboard, "بعد العزل (خلفية شفافة)"),
        new(MaskPreviewMode.SplitBeforeAfter, "مقارنة منقسمة (قبل / بعد)"),
        new(MaskPreviewMode.RubyOverlay, "تظليل أحمر للمناطق المعزولة"),
        new(MaskPreviewMode.BeforeOriginal, "الصورة الأصلية (قبل)"),
    ];

    public IReadOnlyList<IdPhotoFramingPresetOption> AvailableFramingPresets { get; } =
        IdPhotoFramingCatalog.All
            .Select(p => new IdPhotoFramingPresetOption(p, IdPhotoFramingCatalog.GetDisplayTitleAr(p)))
            .ToArray();

    public EditableAlphaMask? ActiveMaskSession => _activeMaskSession;
    public SKBitmap? MaskEditorOriginalBitmap => _maskEditorOriginalBitmap;
    public SKBitmap? MaskEditorCutoutBitmap => _maskEditorCutoutBitmap;

    public bool IsAiBusy => _aiCoordinator?.IsBusy == true;
    public bool IsAiIdle => !IsAiBusy;
    public string AiBusyStatusText => _aiCoordinator?.BusyStatusAr ?? string.Empty;

    public bool IsCloudAiBusy => _cloudAiCoordinator?.IsBusy == true;
    public bool IsAnyAiBusy => IsAiBusy || IsCloudAiBusy;
    public bool IsAllAiIdle => !IsAnyAiBusy;
    public string CloudAiBusyStatusText => _cloudAiCoordinator?.BusyStatusAr ?? string.Empty;
    public string CloudQuotaBadgeText => _cloudAiCoordinator?.QuotaBadgeTextAr ?? "تسجيل الدخول مطلوب للترميم السحابي";

    public bool IsCollageSlotWithImageSelected =>
        IsCollageSlotSelected && SelectedCollageSlot?.AssignedAssetId is { IsEmpty: false };

    public bool IsPhotoAiTargetVisible => (IsImageSelected || IsCollageSlotWithImageSelected) && !IsStickerSelected;
    public bool CanRestoreOriginalTarget => IsImageSelected || IsImageFillShapeSelected || IsCollageSlotWithImageSelected;

    public bool IsEraseBrushActive => SelectedMaskBrushMode == MaskBrushMode.Erase;
    public bool IsRestoreBrushActive => SelectedMaskBrushMode == MaskBrushMode.Restore;
    public bool CanUndoMaskStroke => _activeMaskSession?.CanUndo == true;
    public bool CanRedoMaskStroke => _activeMaskSession?.CanRedo == true;
    public bool IsSplitMaskPreview => SelectedMaskPreviewMode == MaskPreviewMode.SplitBeforeAfter;
    public string MaskBrushRadiusText => $"حجم الفرشاة: {MaskBrushRadiusPx:0} px";
    public string MaskBrushSoftnessText => $"نعومة الحافة: {MaskBrushSoftness * 100.0:0}%";
    public string MaskEditorBrushSummary =>
        SelectedMaskBrushMode == MaskBrushMode.Erase
            ? "اسحب لإخفاء أجزاء من الصورة."
            : "اسحب لاستعادة أجزاء من الصورة الأصلية.";

    private void InitializeAiIntegration(
        OfflineAiCoordinator? aiCoordinator,
        IImageAssetImporter? imageImporter,
        AssetStore? assetStore,
        IProjectDialogs? dialogs,
        CloudAiCoordinator? cloudAiCoordinator)
    {
        _aiCoordinator = aiCoordinator;
        _cloudAiCoordinator = cloudAiCoordinator;
        _imageImporter = imageImporter;
        _assetStore = assetStore;
        _dialogs = dialogs;

        if (_aiCoordinator is not null)
        {
            _aiCoordinator.StateChanged += OnAiCoordinatorStateChanged;
        }

        if (_cloudAiCoordinator is not null)
        {
            _cloudAiCoordinator.StateChanged += OnAiCoordinatorStateChanged;
        }

        RegisterAiCommands();
    }

    private void RegisterAiCommands()
    {
        _commandRegistry.Register(new CommandDefinition(
            new CommandId("insert.image"),
            "إدراج صورة من الجهاز…",
            "Ctrl+Shift+I",
            "إدراج",
            () => _imageImporter is not null && _dialogs is not null,
            ImportImageCoreAsync));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("ai.removeBackground"),
            "عزل الخلفية تلقائياً (أوفلاين)",
            "Ctrl+Shift+B",
            "ذكاء اصطناعي",
            () => _aiCoordinator is not null && IsPhotoAiTargetVisible && IsAllAiIdle,
            RemoveBackgroundCoreAsync));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("ai.editMask"),
            "تعديل قناع العزل بالفرشاة (قبل/بعد)",
            string.Empty,
            "ذكاء اصطناعي",
            () => _aiCoordinator is not null && _assetStore is not null && IsPhotoAiTargetVisible && IsAllAiIdle,
            OpenMaskEditorCoreAsync));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("ai.autoFrameFace"),
            "تأطير الوجه التلقائي لصور الهوية",
            "Ctrl+Shift+F",
            "ذكاء اصطناعي",
            () => _aiCoordinator is not null && IsPhotoAiTargetVisible && IsAllAiIdle,
            AutoFrameFaceCoreAsync));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("ai.cloudEnhance"),
            "ترميم الوجوه ومضاعفة الدقة 2x (سحابي)",
            "Ctrl+Shift+U",
            "ذكاء اصطناعي",
            () => _cloudAiCoordinator is not null && IsPhotoAiTargetVisible && IsAllAiIdle,
            EnhancePhotoCloudCoreAsync));
    }

    partial void OnSelectedMaskPreviewModeOptionChanged(MaskPreviewModeOption value)
    {
        if (value is not null && SelectedMaskPreviewMode != value.Mode)
        {
            SelectedMaskPreviewMode = value.Mode;
        }
    }

    partial void OnSelectedMaskPreviewModeChanged(MaskPreviewMode value)
    {
        OnPropertyChanged(nameof(IsSplitMaskPreview));
        MaskPreviewModeOption? matching = AvailableMaskPreviewModes.FirstOrDefault(o => o.Mode == value);
        if (matching is not null && !Equals(SelectedMaskPreviewModeOption, matching))
        {
            SelectedMaskPreviewModeOption = matching;
        }
    }

    partial void OnSelectedMaskBrushModeChanged(MaskBrushMode value)
    {
        OnPropertyChanged(nameof(MaskEditorBrushSummary));
        OnPropertyChanged(nameof(IsEraseBrushActive));
        OnPropertyChanged(nameof(IsRestoreBrushActive));
    }

    partial void OnMaskBrushRadiusPxChanged(double value) =>
        OnPropertyChanged(nameof(MaskBrushRadiusText));

    partial void OnMaskBrushSoftnessChanged(double value) =>
        OnPropertyChanged(nameof(MaskBrushSoftnessText));

    public void NotifyMaskEditorModified()
    {
        OnPropertyChanged(nameof(CanUndoMaskStroke));
        OnPropertyChanged(nameof(CanRedoMaskStroke));
    }

    [RelayCommand]
    private Task ImportImageAsync(CancellationToken ct) =>
        _commandRegistry.TryExecuteAsync(new CommandId("insert.image"), ct);

    [RelayCommand]
    private Task RemoveBackgroundAsync(CancellationToken ct) =>
        _commandRegistry.TryExecuteAsync(new CommandId("ai.removeBackground"), ct);

    [RelayCommand]
    private Task OpenMaskEditorAsync(CancellationToken ct) =>
        _commandRegistry.TryExecuteAsync(new CommandId("ai.editMask"), ct);

    [RelayCommand]
    private Task AutoFrameFaceAsync(CancellationToken ct) =>
        _commandRegistry.TryExecuteAsync(new CommandId("ai.autoFrameFace"), ct);

    [RelayCommand]
    private Task EnhancePhotoCloudAsync(CancellationToken ct) =>
        _commandRegistry.TryExecuteAsync(new CommandId("ai.cloudEnhance"), ct);

    [RelayCommand]
    private void CancelAiOperation()
    {
        _aiCoordinator?.CancelActiveOperation();
        StatusMessage = "جارٍ إلغاء عملية الذكاء الاصطناعي...";
    }

    [RelayCommand]
    private void CancelCloudAiOperation()
    {
        _cloudAiCoordinator?.CancelActiveOperation();
        StatusMessage = "جارٍ إلغاء الترميم السحابي...";
    }

    [RelayCommand]
    private void CancelActiveAiOperation()
    {
        _aiCoordinator?.CancelActiveOperation();
        _cloudAiCoordinator?.CancelActiveOperation();
        StatusMessage = "جارٍ إلغاء عملية الذكاء الاصطناعي...";
    }

    [RelayCommand]
    private void SetEraseMaskBrush() => SelectedMaskBrushMode = MaskBrushMode.Erase;

    [RelayCommand]
    private void SetRestoreMaskBrush() => SelectedMaskBrushMode = MaskBrushMode.Restore;

    [RelayCommand]
    private void UndoMaskStroke()
    {
        if (_activeMaskSession is null || _maskEditorOriginalBitmap is null || _maskEditorCutoutBitmap is null)
        {
            return;
        }

        if (_activeMaskSession.Undo() is { } dirty && !dirty.IsEmpty)
        {
            AlphaMaskCompositor.ApplyAlphaToBitmapInPlace(
                _maskEditorCutoutBitmap,
                _maskEditorOriginalBitmap,
                _activeMaskSession.AlphaSpan,
                dirty);
            RefreshMaskEditorBindings();
        }
    }

    [RelayCommand]
    private void RedoMaskStroke()
    {
        if (_activeMaskSession is null || _maskEditorOriginalBitmap is null || _maskEditorCutoutBitmap is null)
        {
            return;
        }

        if (_activeMaskSession.Redo() is { } dirty && !dirty.IsEmpty)
        {
            AlphaMaskCompositor.ApplyAlphaToBitmapInPlace(
                _maskEditorCutoutBitmap,
                _maskEditorOriginalBitmap,
                _activeMaskSession.AlphaSpan,
                dirty);
            RefreshMaskEditorBindings();
        }
    }

    [RelayCommand]
    private void ResetMaskToAuto()
    {
        if (_activeMaskSession is null || _maskEditorOriginalBitmap is null || _maskEditorCutoutBitmap is null)
        {
            return;
        }

        if (_activeMaskSession.ResetToInitialAiMask() is { } dirty && !dirty.IsEmpty)
        {
            AlphaMaskCompositor.ApplyAlphaToBitmapInPlace(
                _maskEditorCutoutBitmap,
                _maskEditorOriginalBitmap,
                _activeMaskSession.AlphaSpan,
                dirty);
            RefreshMaskEditorBindings();
            StatusMessage = "تمت إعادة القناع إلى نتيجة العزل التلقائي";
        }
    }

    [RelayCommand]
    private void InvertMask()
    {
        if (_activeMaskSession is null || _maskEditorOriginalBitmap is null || _maskEditorCutoutBitmap is null)
        {
            return;
        }

        if (_activeMaskSession.InvertAll() is { } dirty && !dirty.IsEmpty)
        {
            AlphaMaskCompositor.ApplyAlphaToBitmapInPlace(
                _maskEditorCutoutBitmap,
                _maskEditorOriginalBitmap,
                _activeMaskSession.AlphaSpan,
                dirty);
            RefreshMaskEditorBindings();
            StatusMessage = "تم عكس مناطق الإظهار والإخفاء في القناع";
        }
    }

    [RelayCommand]
    private async Task ApplyMaskEditorAsync(CancellationToken ct)
    {
        if (_aiCoordinator is null || _preparedMaskContext is null || _activeMaskSession is null)
        {
            CloseMaskEditor();
            return;
        }

        byte[] alphaCopy = _activeMaskSession.GetAlphaCopy();
        int width = _activeMaskSession.Width;
        int height = _activeMaskSession.Height;
        PreparedMaskEditorContext ctx = _preparedMaskContext;

        CloseMaskEditor();
        AiOperationOutcome outcome = await _aiCoordinator.CommitEditedMaskAsync(
            ctx.Ticket,
            ctx.Prepared.OriginalAssetId,
            width,
            height,
            alphaCopy,
            ct);
        StatusMessage = outcome.MessageAr;
        if (outcome.Succeeded)
        {
            ShowToast("محرر القناع", outcome.MessageAr, global::Avalonia.Controls.Notifications.NotificationType.Success);
        }
    }

    [RelayCommand]
    private void CloseMaskEditor()
    {
        IsMaskEditorOpen = false;
        _preparedMaskContext = null;
        _activeMaskSession = null;
        SKBitmap? oldOriginal = _maskEditorOriginalBitmap;
        SKBitmap? oldCutout = _maskEditorCutoutBitmap;
        _maskEditorOriginalBitmap = null;
        _maskEditorCutoutBitmap = null;
        RefreshMaskEditorBindings();
        DisposeBitmapAfterCompositorPass(oldOriginal);
        DisposeBitmapAfterCompositorPass(oldCutout);
    }

    private async Task ImportImageCoreAsync(CancellationToken ct)
    {
        if (_imageImporter is null || _dialogs is null)
        {
            StatusMessage = "خدمة استيراد الصور غير مهيأة";
            return;
        }

        if (IsCollageSlotSelected && _session.SelectedCollageSlotId is { } sid)
        {
            string? singlePath = await _dialogs.PickOpenImageAsync(ct);
            if (string.IsNullOrWhiteSpace(singlePath))
            {
                return;
            }

            try
            {
                AssetId importedId = await _imageImporter.ImportImageFileAsync(singlePath, ct);
                _session.ApplyCommand("تعيين صورة في خانة الكولاج", doc => CollageOperations.AssignAssetToSlot(doc, sid, importedId));
                StatusMessage = "تم إدراج الصورة في خانة الكولاج";
            }
            catch (OperationCanceledException)
            {
                StatusMessage = "تم إلغاء استيراد الصورة";
            }
            catch (Exception ex)
            {
                StatusMessage = $"تعذر استيراد الصورة: {ex.Message}";
            }

            return;
        }

        IReadOnlyList<string> filePaths = await _dialogs.PickOpenImagesAsync(ct);
        if (filePaths.Count == 0)
        {
            return;
        }

        try
        {
            var imported = new List<(AssetId Id, string Name)>(filePaths.Count);
            foreach (string path in filePaths)
            {
                AssetId id = await _imageImporter.ImportImageFileAsync(path, ct);
                imported.Add((id, Path.GetFileNameWithoutExtension(path)));
            }

            if (ActivePage.CollageLayout is not null)
            {
                _session.ApplyCommand("إضافة صور إلى شيت الكولاج", doc =>
                {
                    ZiwaDocument enqueued = CollageOperations.EnqueuePendingAssets(doc, imported.Select(x => x.Id));
                    return CollageOperations.AutoDistributePendingToSlots(enqueued);
                });
                StatusMessage = imported.Count == 1
                    ? "تمت إضافة الصورة إلى شيت الكولاج"
                    : $"تمت إضافة {imported.Count} صور إلى شيت الكولاج";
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
                ? "تم إدراج الصورة في الورقة مع حفظ الأصل"
                : $"تم إدراج {imported.Count} صور في الورقة";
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

        string? filePath = await _dialogs.PickOpenImageAsync(ct);
        if (string.IsNullOrWhiteSpace(filePath))
        {
            return;
        }

        try
        {
            AssetId importedId = await _imageImporter.ImportImageFileAsync(filePath, ct);
            if (IsCollageSlotSelected && _session.SelectedCollageSlotId is { } sid)
            {
                _session.ApplyCommand("استبدال صورة الخانة", doc => CollageOperations.AssignAssetToSlot(doc, sid, importedId));
                StatusMessage = "تم استبدال صورة الخانة";
            }
            else if (SelectedNodes.Count == 1 &&
                     SelectedNodes[0] is { } target &&
                     target is ImageNode or ShapeNode { Fill: ImageShapeFill })
            {
                string? nextName = target is ImageNode ? Path.GetFileNameWithoutExtension(filePath) : null;
                _session.ApplyCommand(
                    "استبدال الصورة",
                    doc => FreeformSceneOperations.ReplaceImageAsset(doc, target.Id, importedId, nextName));
                StatusMessage = "تم استبدال الصورة في موضعها مع الحفاظ على الإطار";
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
                    _session.ApplyCommand("لصق صورة في خانة الكولاج", doc => CollageOperations.AssignAssetToSlot(doc, sid, pastedAssetId));
                    StatusMessage = "تم لصق الصورة من الحافظة في الخانة";
                    return;
                }

                if (ActivePage.CollageLayout is not null)
                {
                    _session.ApplyCommand("لصق صورة في شيت الكولاج", doc =>
                    {
                        ZiwaDocument enqueued = CollageOperations.EnqueuePendingAssets(doc, [pastedAssetId]);
                        return CollageOperations.AutoDistributePendingToSlots(enqueued);
                    });
                    StatusMessage = "تم لصق الصورة من الحافظة في الكولاج";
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
                StatusMessage = "تم لصق الصورة من الحافظة على الورقة";
                return;
            }
            catch (Exception ex)
            {
                StatusMessage = $"تعذر لصق الصورة من الحافظة: {ex.Message}";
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
            StatusMessage = $"تم لصق محتوى الخانة المنسوخة في الخانة #{(SelectedCollageSlot?.Index ?? 0) + 1}";
            return;
        }

        string? payload = !string.IsNullOrWhiteSpace(external?.InternalJsonPayload)
            ? external.InternalJsonPayload
            : _internalClipboard;

        if (ClipboardPayloadSerializer.TryDeserializeAndClone(payload, out System.Collections.Immutable.ImmutableArray<SceneNode> clones))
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
    }

    private async Task RemoveBackgroundCoreAsync(CancellationToken ct)
    {
        if (_aiCoordinator is null)
        {
            return;
        }

        AiOperationOutcome outcome = await _aiCoordinator.RemoveBackgroundForSelectionAsync(ct);
        StatusMessage = outcome.MessageAr;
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
            StatusMessage = "تعذر تحميل الصورة الأصلية لفتح محرر القناع";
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
        StatusMessage = "محرر القناع جاهز — استخدم فرشاة المسح والاستعادة ثم اعتمد التعديل";
    }

    private async Task AutoFrameFaceCoreAsync(CancellationToken ct)
    {
        if (_aiCoordinator is null)
        {
            return;
        }

        IdPhotoFramingPreset preset = SelectedFramingPresetOption?.Preset ?? IdPhotoFramingPreset.AutoByAspect;
        AiOperationOutcome outcome = await _aiCoordinator.AutoFrameFaceForSelectionAsync(preset, ct);
        StatusMessage = outcome.MessageAr;
    }

    private async Task EnhancePhotoCloudCoreAsync(CancellationToken ct)
    {
        if (_cloudAiCoordinator is null)
        {
            return;
        }

        AiOperationOutcome outcome = await _cloudAiCoordinator.EnhanceSelectedPhotoAsync(fidelity: 0.7, ct);
        StatusMessage = outcome.MessageAr;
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
