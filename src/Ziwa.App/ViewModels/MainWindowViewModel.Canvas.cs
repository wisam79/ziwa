using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Collage;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Application.Session;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private sealed record TextDraft(OperationTicket Scope, TextNode Original,
        ImmutableArray<NodeId> PreviousSelection = default, SlotId? PreviousSlot = null);

    private long _typeArmedRevision;
    private OperationTicket? _typeScope;
    private TextDraft? _textDraft;

    public event Action? ViewportFitRequested;
    public event Action? ViewportFitSelectionRequested;
    public event Action? ViewportActualSizeRequested;
    public event Action<double>? ViewportZoomStepRequested;
    public event Action? ViewportFocusRequested;
    public event Action<TextNode>? InlineTextEditOpened;
    public event Action? SelectionMenuRequested;

    [RelayCommand] private void OpenSelectionMenu() => SelectionMenuRequested?.Invoke();

    [ObservableProperty] private double? _canvasPointerXMm;
    [ObservableProperty] private double? _canvasPointerYMm;
    [ObservableProperty] private double? _selectionStartXMm;
    [ObservableProperty] private double? _selectionEndXMm;
    [ObservableProperty] private double? _selectionStartYMm;
    [ObservableProperty] private double? _selectionEndYMm;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSelectToolActive), nameof(IsQuickBarVisible), nameof(InlineTextFlowDirection))]
    private bool _isInlineTextEditOpen;

    partial void OnIsInlineTextEditOpenChanged(bool value) => NotifyPrintAvailability();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InlineTextFlowDirection))]
    [NotifyCanExecuteChangedFor(nameof(CommitInlineTextEditCommand))]
    private string _inlineTextEditDraft = string.Empty;

    public Avalonia.Media.FlowDirection InlineTextFlowDirection
    {
        get
        {
            bool existing = _textDraft?.Scope.TargetNodeId is not null;
            var mode = existing ? SelectedTextDirectionOption?.Mode : _textDraft?.Original.Direction;
            bool area = existing ? SelectedTextWrapToFrame && !HasSelectedTextCurve : _textDraft?.Original.WrapToFrame == true;
            return Rendering.Typography.HarfBuzzArabicShaper.ResolveBaseDirectionIsRtl(InlineTextEditDraft, mode ?? TextDirectionMode.AutoRtl, area)
                ? Avalonia.Media.FlowDirection.RightToLeft : Avalonia.Media.FlowDirection.LeftToRight;
        }
    }

    public bool IsCropModeActive => _session.ActiveCropNodeId is not null || _session.ActiveCropSlotId is not null;
    public bool IsNotCropModeActive => !IsCropModeActive;
    public bool IsTypeToolActive => _typeScope is not null;
    public bool IsSelectToolActive => !IsCropModeActive && !IsInlineTextEditOpen && !IsTypeToolActive;

    public string UndoToolTipText => _session.NextUndoDescription is { } desc
        ? $"تراجع: {desc} (Ctrl+Z)"
        : "تراجع (Ctrl+Z)";

    public string RedoToolTipText => _session.NextRedoDescription is { } desc
        ? $"إعادة: {desc} (Ctrl+Y)"
        : "إعادة (Ctrl+Y)";

    public bool HasCanvasPointerCoords => CanvasPointerXMm.HasValue && CanvasPointerYMm.HasValue;

    public string CanvasPointerCoordsText => CanvasPointerXMm is { } x && CanvasPointerYMm is { } y
        ? $"X: {x:0.#}  Y: {y:0.#} مم"
        : "X: --  Y: -- مم";

    partial void OnCanvasPointerXMmChanged(double? oldValue, double? newValue) =>
        NotifyPointerCoordsChanged(oldValue, newValue, CanvasPointerYMm);

    partial void OnCanvasPointerYMmChanged(double? oldValue, double? newValue) =>
        NotifyPointerCoordsChanged(oldValue, newValue, CanvasPointerXMm);

    private void NotifyPointerCoordsChanged(double? oldValue, double? newValue, double? otherAxis)
    {
        if (!otherAxis.HasValue) { return; }
        if (oldValue.HasValue != newValue.HasValue) { OnPropertyChanged(nameof(HasCanvasPointerCoords)); }
        OnPropertyChanged(nameof(CanvasPointerCoordsText));
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActiveCropAspectLabel))]
    private double? _activeCropAspectRatio;

    public string ActiveCropAspectLabel => ActiveCropAspectRatio switch
    {
        null => "حر",
        var r when Math.Abs(r.Value - 1.0) < 0.02 => "1:1",
        var r when Math.Abs(r.Value - (4.0 / 3.0)) < 0.02 => "4:3",
        var r when Math.Abs(r.Value - 0.75) < 0.02 => "3:4",
        var r when Math.Abs(r.Value - (16.0 / 9.0)) < 0.03 => "16:9",
        var r when Math.Abs(r.Value - (35.0 / 45.0)) < 0.02 => "35×45",
        _ => "نسبة",
    };

    public string CropZoomPercentText => TryGetActiveCropSpec(out _, out _, out CropSpec crop)
        ? $"{crop.Zoom * 100.0:0}%"
        : "100%";

    private bool TryGetActiveCropSpec(out NodeId? nodeId, out SlotId? slotId, out CropSpec crop)
    {
        if (_session.ActiveCropNodeId is { } id)
        {
            SceneNode? node = ActivePage.Nodes.FirstOrDefault(n => n.Id == id);
            if (node is ImageNode img)
            {
                nodeId = img.Id;
                slotId = null;
                crop = img.Crop;
                return true;
            }

            if (node is ShapeNode { Fill: ImageShapeFill imgFill } shape)
            {
                nodeId = shape.Id;
                slotId = null;
                crop = imgFill.Crop;
                return true;
            }
        }

        if (_session.ActiveCropSlotId is { } sid &&
            ActivePage.CollageLayout?.Slots.FirstOrDefault(s => s.Id == sid) is { AssignedAssetId: { IsEmpty: false } } slot)
        {
            nodeId = null;
            slotId = sid;
            crop = slot.EffectiveCrop;
            return true;
        }

        nodeId = null;
        slotId = null;
        crop = CropSpec.Identity;
        return false;
    }

    private void SyncCanvasInteractionFields()
    {
        UpdateSelectionRulerSpan();
        SyncTextToolAndDraft();

        OnPropertyChanged(nameof(IsCropModeActive));
        OnPropertyChanged(nameof(IsNotCropModeActive));
        OnPropertyChanged(nameof(IsFreeformCropModeActive));
        OnPropertyChanged(nameof(IsSlotCropModeActive));
        OnPropertyChanged(nameof(IsSelectToolActive));
        OnPropertyChanged(nameof(CropZoomPercentText));
        if (!IsCropModeActive && ActiveCropAspectRatio is not null)
        {
            ActiveCropAspectRatio = null;
        }

        OnPropertyChanged(nameof(UndoToolTipText));
        OnPropertyChanged(nameof(RedoToolTipText));
    }

    private void UpdateSelectionRulerSpan()
    {
        if (HasSelection)
        {
            SelectionBoundsInfo selInfo = HitTestEngine.ComputeSelectionBounds(ActivePage, _session.SelectedNodeIds);
            if (selInfo.HasSelection)
            {
                RectMm aabb = HitTestEngine.ComputeRotatedAabb(selInfo.BoundsMm, selInfo.RotationDeg);
                SelectionStartXMm = aabb.X;
                SelectionEndXMm = aabb.Right;
                SelectionStartYMm = aabb.Y;
                SelectionEndYMm = aabb.Bottom;
            }
            else
            {
                ClearSelectionRulerSpan();
            }
        }
        else if (IsCollageSlotSelected && SelectedCollageSlot is { } slot)
        {
            RectMm eff = CollageSlotMath.ComputeEffectiveBoundsMm(slot);
            RectMm aabb = HitTestEngine.ComputeRotatedAabb(eff, slot.FrameRotationDeg);
            SelectionStartXMm = aabb.X;
            SelectionEndXMm = aabb.Right;
            SelectionStartYMm = aabb.Y;
            SelectionEndYMm = aabb.Bottom;
        }
        else
        {
            ClearSelectionRulerSpan();
        }
    }

    private void ClearSelectionRulerSpan()
    {
        SelectionStartXMm = null;
        SelectionEndXMm = null;
        SelectionStartYMm = null;
        SelectionEndYMm = null;
    }

    [RelayCommand] private Task FitPageAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("view.fitPage"), ct);
    [RelayCommand] private Task DuplicateSelectionAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("edit.duplicate"), ct);
    [RelayCommand] private Task SelectAllNodesAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("edit.selectAll"), ct);
    [RelayCommand] private Task ClearSelectionAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("edit.deselect"), ct);
    [RelayCommand] private Task BringForwardSelectionAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("arrange.bringForward"), ct);
    [RelayCommand] private Task SendBackwardSelectionAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("arrange.sendBackward"), ct);

    [RelayCommand]
    private void EnterSelectedCropMode()
    {
        if (IsCollageSlotWithImageSelected && _session.SelectedCollageSlotId is { } slotId)
        {
            _session.EnterSlotCropMode(slotId);
            StatusMessage = "وضع قص الخانة";
            return;
        }

        if (SelectedNodes.Count == 1 &&
            SelectedNodes[0] is { IsLocked: false } target &&
            target is ImageNode or ShapeNode { Fill: ImageShapeFill })
        {
            _session.EnterCropMode(target.Id);
            StatusMessage = "وضع القص الموضعي";
        }
    }

    [RelayCommand] private void ZoomInCrop() => ApplyCropZoomFactor(1.15);
    [RelayCommand] private void ZoomOutCrop() => ApplyCropZoomFactor(1.0 / 1.15);

    private void ApplyCropZoomFactor(double factor)
    {
        if (!TryGetActiveCropSpec(out NodeId? nodeId, out SlotId? slotId, out CropSpec crop))
        {
            return;
        }

        CropSpec next = crop with { Zoom = Math.Clamp(crop.Zoom * factor, 1.0, 20.0) };
        if (nodeId is { } nid)
        {
            _session.UpdateTransientPreview(doc => FreeformSceneOperations.UpdateImageCrop(doc, nid, next));
        }
        else if (slotId is { } sid)
        {
            _session.UpdateTransientPreview(doc => CollageOperations.TransformSlotContent(doc, sid, crop: next));
        }
    }

    [RelayCommand]
    private void ResetCropSpec()
    {
        ActiveCropAspectRatio = null;
        if (!TryGetActiveCropSpec(out NodeId? nodeId, out SlotId? slotId, out _))
        {
            return;
        }

        if (nodeId is { } nid)
        {
            _session.UpdateTransientPreview(doc => FreeformSceneOperations.UpdateImageCrop(doc, nid, CropSpec.Identity));
        }
        else if (slotId is { } sid)
        {
            _session.UpdateTransientPreview(doc => CollageOperations.TransformSlotContent(doc, sid, crop: CropSpec.Identity));
        }
    }

    [RelayCommand]
    private void SetCropAspectRatio(string? ratioKey)
    {
        double? ratio = ratioKey switch
        {
            "1:1" => 1.0,
            "4:3" => 4.0 / 3.0,
            "3:4" => 3.0 / 4.0,
            "16:9" => 16.0 / 9.0,
            "35:45" => 35.0 / 45.0,
            _ => null,
        };

        ActiveCropAspectRatio = ratio;
        if (ratio is { } targetRatio &&
            _session.ActiveCropNodeId is { } nid &&
            ActivePage.Nodes.FirstOrDefault(n => n.Id == nid) is { } cropNode)
        {
            AssetId assetId = cropNode switch
            {
                ImageNode img => img.CurrentAssetId,
                ShapeNode { Fill: ImageShapeFill fill } => fill.CurrentAssetId,
                _ => AssetId.Empty,
            };

            if (!assetId.IsEmpty && _assetRegistrar?.TryGetAssetDimensions(assetId) is { WidthPx: > 0, HeightPx: > 0 } dims)
            {
                _session.UpdateTransientPreview(doc =>
                    FreeformSceneOperations.ApplyImageCropAspectRatio(doc, nid, dims.WidthPx, dims.HeightPx, targetRatio));
            }
        }
    }

    [RelayCommand]
    private void ApplyCropMode()
    {
        if (_session.CommitCropMode())
        {
            StatusMessage = "تم تطبيق القص الموضعي";
        }
        else if (_session.ActiveCropNodeId is not null || _session.ActiveCropSlotId is not null)
        {
            _session.ExitCropMode(cancel: false);
        }
    }

    [RelayCommand]
    private void CancelCropMode()
    {
        if (_session.ActiveCropNodeId is not null || _session.ActiveCropSlotId is not null)
        {
            _session.ExitCropMode(cancel: true);
            StatusMessage = "تم إلغاء تعديل القص";
        }
    }

    private bool IsCurrentPage(OperationTicket scope) =>
        scope.DocumentId == Document.Id && scope.ExpectedGeneration == _session.Generation && scope.TargetPageId == ActivePage.Id;

    [RelayCommand]
    private void ActivateTypeTool()
    {
        if (!IsProjectEditable || IsInlineTextEditOpen) { return; }
        if (IsCropModeActive) { _session.CommitCropMode(); }
        if (_session.IsInteracting) { return; }
        _typeArmedRevision = _session.Revision;
        SetTypeScope(_session.CreateOperationTicket());
        StatusMessage = "إدراج نص: انقر أو اسحب";
        ViewportFocusRequested?.Invoke();
    }
}
