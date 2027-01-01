using Avalonia.Controls.Notifications;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkiaSharp;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Ai;
using Ziwa.Application.Commands;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Ai;
using Ziwa.Rendering.Ai;
using Ziwa.Rendering.Assets;

namespace Ziwa.App.ViewModels;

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

    [ObservableProperty] private bool _isMaskEditorOpen;
    [ObservableProperty] private int _maskEditorRevision;
    [ObservableProperty] private string _maskEditorTargetTitle = string.Empty;
    [ObservableProperty] private MaskBrushMode _selectedMaskBrushMode = MaskBrushMode.Erase;
    [ObservableProperty] private MaskPreviewMode _selectedMaskPreviewMode = MaskPreviewMode.AfterCheckerboard;
    [ObservableProperty] private MaskPreviewModeOption _selectedMaskPreviewModeOption = new(MaskPreviewMode.AfterCheckerboard, "بعد العزل (خلفية شفافة)");
    [ObservableProperty] private double _maskBrushRadiusPx = 28.0;
    [ObservableProperty] private double _maskBrushSoftness = 0.55;
    [ObservableProperty] private double _maskSplitRatio = 0.50;
    [ObservableProperty] private IdPhotoFramingPresetOption _selectedFramingPresetOption = new(IdPhotoFramingPreset.AutoByAspect, IdPhotoFramingCatalog.GetDisplayTitleAr(IdPhotoFramingPreset.AutoByAspect));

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
            ? "اسحب للإخفاء"
            : "اسحب للاستعادة";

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
            "عزل الخلفية محلياً",
            "Ctrl+Shift+B",
            "ذكاء اصطناعي",
            () => _aiCoordinator is not null && IsPhotoAiTargetVisible && IsAllAiIdle,
            RemoveBackgroundCoreAsync));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("ai.editMask"),
            "تعديل قناع العزل",
            string.Empty,
            "ذكاء اصطناعي",
            () => _aiCoordinator is not null && _assetStore is not null && IsPhotoAiTargetVisible && IsAllAiIdle,
            OpenMaskEditorCoreAsync));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("ai.autoFrameFace"),
            "تأطير وجه الهوية",
            "Ctrl+Shift+F",
            "ذكاء اصطناعي",
            () => _aiCoordinator is not null && IsPhotoAiTargetVisible && IsAllAiIdle,
            AutoFrameFaceCoreAsync));

        _commandRegistry.Register(new CommandDefinition(
            new CommandId("ai.cloudEnhance"),
            "ترميم سحابي 2×",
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

    partial void OnMaskBrushRadiusPxChanged(double value) => OnPropertyChanged(nameof(MaskBrushRadiusText));
    partial void OnMaskBrushSoftnessChanged(double value) => OnPropertyChanged(nameof(MaskBrushSoftnessText));

    partial void OnSelectedFramingPresetOptionChanged(IdPhotoFramingPresetOption value)
    {
        if (!_isApplyingStickyPreferences && value is not null)
        {
            _preferences.Update(p => p with { LastFramingPreset = value.Preset });
        }
    }

    public void NotifyMaskEditorModified()
    {
        OnPropertyChanged(nameof(CanUndoMaskStroke));
        OnPropertyChanged(nameof(CanRedoMaskStroke));
    }

    [RelayCommand] private Task ImportImageAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("insert.image"), ct);
    [RelayCommand] private Task RemoveBackgroundAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("ai.removeBackground"), ct);
    [RelayCommand] private Task OpenMaskEditorAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("ai.editMask"), ct);
    [RelayCommand] private Task AutoFrameFaceAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("ai.autoFrameFace"), ct);
    [RelayCommand] private Task EnhancePhotoCloudAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("ai.cloudEnhance"), ct);

    [RelayCommand]
    private void CancelAiOperation()
    {
        _aiCoordinator?.CancelActiveOperation();
        StatusMessage = "جارٍ إلغاء الذكاء الاصطناعي...";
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
        StatusMessage = "جارٍ إلغاء الذكاء الاصطناعي...";
    }

    [RelayCommand] private void SetEraseMaskBrush() => SelectedMaskBrushMode = MaskBrushMode.Erase;
    [RelayCommand] private void SetRestoreMaskBrush() => SelectedMaskBrushMode = MaskBrushMode.Restore;

    [RelayCommand]
    private void UndoMaskStroke()
    {
        if (_activeMaskSession is null || _maskEditorOriginalBitmap is null || _maskEditorCutoutBitmap is null)
        {
            return;
        }

        if (_activeMaskSession.Undo() is { } dirty && !dirty.IsEmpty)
        {
            AlphaMaskCompositor.ApplyAlphaToBitmapInPlace(_maskEditorCutoutBitmap, _maskEditorOriginalBitmap, _activeMaskSession.AlphaSpan, dirty);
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
            AlphaMaskCompositor.ApplyAlphaToBitmapInPlace(_maskEditorCutoutBitmap, _maskEditorOriginalBitmap, _activeMaskSession.AlphaSpan, dirty);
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
            AlphaMaskCompositor.ApplyAlphaToBitmapInPlace(_maskEditorCutoutBitmap, _maskEditorOriginalBitmap, _activeMaskSession.AlphaSpan, dirty);
            RefreshMaskEditorBindings();
            StatusMessage = "استُعيد قناع العزل";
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
            AlphaMaskCompositor.ApplyAlphaToBitmapInPlace(_maskEditorCutoutBitmap, _maskEditorOriginalBitmap, _activeMaskSession.AlphaSpan, dirty);
            RefreshMaskEditorBindings();
            StatusMessage = "عُكست مناطق القناع";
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
            ShowToast("محرر القناع", outcome.MessageAr, NotificationType.Success);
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
}
