using System.Collections.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Collage;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    // A null target id is a new node: its geometry and content stay out of the session (including previews).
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

    // The inspector's "more" button reuses the canvas right-click menu instead of copying its actions.
    [RelayCommand]
    private void OpenSelectionMenu() => SelectionMenuRequested?.Invoke();

    [ObservableProperty]
    private double? _canvasPointerXMm;

    [ObservableProperty]
    private double? _canvasPointerYMm;

    [ObservableProperty]
    private double? _selectionStartXMm;

    [ObservableProperty]
    private double? _selectionEndXMm;

    [ObservableProperty]
    private double? _selectionStartYMm;

    [ObservableProperty]
    private double? _selectionEndYMm;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSelectToolActive), nameof(IsQuickBarVisible), nameof(InlineTextFlowDirection))]
    private bool _isInlineTextEditOpen;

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
            return Ziwa.Rendering.Typography.HarfBuzzArabicShaper.ResolveBaseDirectionIsRtl(InlineTextEditDraft, mode ?? TextDirectionMode.AutoRtl, area)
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

    public string CanvasPointerCoordsText => CanvasPointerXMm is { } x && CanvasPointerYMm is { } y
        ? $"X: {x:0.#}  Y: {y:0.#} مم"
        : "X: --  Y: -- مم";

    partial void OnCanvasPointerXMmChanged(double? value) => OnPropertyChanged(nameof(CanvasPointerCoordsText));

    partial void OnCanvasPointerYMmChanged(double? value) => OnPropertyChanged(nameof(CanvasPointerCoordsText));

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
            SelectionStartXMm = slot.BoundsMm.X;
            SelectionEndXMm = slot.BoundsMm.Right;
            SelectionStartYMm = slot.BoundsMm.Y;
            SelectionEndYMm = slot.BoundsMm.Bottom;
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

    [RelayCommand]
    private Task FitPageAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("view.fitPage"), ct);

    [RelayCommand]
    private Task DuplicateSelectionAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("edit.duplicate"), ct);

    [RelayCommand]
    private Task SelectAllNodesAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("edit.selectAll"), ct);

    [RelayCommand]
    private Task ClearSelectionAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("edit.deselect"), ct);

    [RelayCommand]
    private Task BringForwardSelectionAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("arrange.bringForward"), ct);

    [RelayCommand]
    private Task SendBackwardSelectionAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("arrange.sendBackward"), ct);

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

    [RelayCommand]
    private void ZoomInCrop() => ApplyCropZoomFactor(1.15);

    [RelayCommand]
    private void ZoomOutCrop() => ApplyCropZoomFactor(1.0 / 1.15);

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

    private void SetTypeScope(OperationTicket? scope)
    {
        if (_typeScope == scope) { return; }
        _typeScope = scope;
        OnPropertyChanged(nameof(IsTypeToolActive));
        OnPropertyChanged(nameof(IsSelectToolActive));
        OnPropertyChanged(nameof(IsQuickBarVisible));
    }

    internal void DisarmTypeTool()
    {
        if (!IsTypeToolActive) { return; }
        SetTypeScope(null);
        StatusMessage = "أداة التحديد والتحريك نشطة";
    }

    internal void OpenPlacedText(RectMm bounds, bool wrap, NodeId? hitId)
    {
        if (_typeScope is not { } scope) { return; }
        DisarmTypeTool();
        if (!IsCurrentPage(scope) || !IsProjectEditable || _session.IsInteracting) { return; }
        if (hitId is { } id)
        {
            _session.EnterTextEditMode(id);
            return;
        }

        var node = new TextNode(NodeId.New(), wrap ? "فقرة" : "نص", bounds, string.Empty,
            "IBM Plex Sans Arabic", 14, 400, ColorRgba.Black, WrapToFrame: wrap);
        OpenDraft(new TextDraft(scope, node, _session.SelectedNodeIds, _session.SelectedCollageSlotId));
    }

    private void OpenDraft(TextDraft draft)
    {
        _textDraft = draft;
        InlineTextEditDraft = draft.Original.Text;
        IsInlineTextEditOpen = true;
        CommitInlineTextEditCommand.NotifyCanExecuteChanged();
        InlineTextEditOpened?.Invoke(draft.Original);
    }

    private bool IsCurrentDraft(TextDraft draft)
    {
        if (!IsCurrentPage(draft.Scope)) { return false; }
        if (draft.Scope.TargetNodeId is not { } id)
        {
            RectMm b = draft.Original.BoundsMm;
            return _session.ActiveTextEditNodeId is null && _session.SelectedCollageSlotId == draft.PreviousSlot &&
                _session.SelectedNodeIds.SequenceEqual(draft.PreviousSelection) &&
                b.Right <= ActivePage.WidthMm + 1e-8 && b.Bottom <= ActivePage.HeightMm + 1e-8;
        }

        // Style edits are independent of content; never restore a stale copy of the formatted node.
        return _session.ActiveTextEditNodeId == id &&
            ActivePage.Nodes.FirstOrDefault(n => n.Id == id) is TextNode { IsVisible: true, IsLocked: false } current &&
            current.Text == draft.Original.Text;
    }

    private void SyncTextToolAndDraft()
    {
        if (_typeScope is { } scope && (!IsCurrentPage(scope) || _session.Revision != _typeArmedRevision ||
            _session.IsInteracting || _session.ActiveTextEditNodeId is not null))
        {
            DisarmTypeTool();
        }

        if (_textDraft is { } draft)
        {
            if (IsCurrentDraft(draft)) { return; }
            CloseDraft();
        }

        if (_session.ActiveTextEditNodeId is { } id &&
            ActivePage.Nodes.FirstOrDefault(n => n.Id == id) is TextNode { IsLocked: false, IsVisible: true } text)
        {
            OpenDraft(new TextDraft(_session.CreateOperationTicket(targetNodeId: id), text));
        }
    }

    private void CloseDraft()
    {
        var id = _textDraft?.Scope.TargetNodeId;
        _textDraft = null;
        IsInlineTextEditOpen = false;
        InlineTextEditDraft = string.Empty;
        CommitInlineTextEditCommand.NotifyCanExecuteChanged();
        if (id is not null && _session.ActiveTextEditNodeId == id) { _session.ExitTextEditMode(); }
    }

    [RelayCommand]
    private void EnterSelectedTextEdit()
    {
        if (!IsProjectEditable || SelectedNodes.Count != 1 || SelectedNodes[0] is not TextNode { IsLocked: false, IsVisible: true } text) { return; }
        if (_textDraft?.Scope.TargetNodeId == text.Id)
        {
            InlineTextEditOpened?.Invoke(text);
            return;
        }
        _session.EnterTextEditMode(text.Id);
    }

    private bool CanCommitInlineTextEdit() => _textDraft is { } draft &&
        (draft.Scope.TargetNodeId is not null || !string.IsNullOrWhiteSpace(InlineTextEditDraft));

    [RelayCommand(CanExecute = nameof(CanCommitInlineTextEdit))]
    private void CommitInlineTextEdit()
    {
        if (!CanCommitInlineTextEdit() || _textDraft is not { } draft || !IsProjectEditable) { return; }
        bool current = IsCurrentDraft(draft);
        string content = InlineTextEditDraft;
        CloseDraft();
        if (!current || !IsCurrentPage(draft.Scope)) { return; }
        if (draft.Scope.TargetNodeId is { } id)
        {
            if (content != draft.Original.Text)
            {
                _session.ApplyCommand("تعديل النص", doc => FreeformSceneOperations.UpdateTextNodeContent(doc, id, content));
            }
        }
        else
        {
            var node = draft.Original with { Text = content };
            _session.ApplyCommand("إدراج نص", doc => FreeformSceneOperations.AddNode(doc, node));
            _session.SetSelection([node.Id]);
        }
        StatusMessage = "تم حفظ النص";
        ViewportFocusRequested?.Invoke();
    }

    [RelayCommand]
    private void CancelInlineTextEdit()
    {
        if (_textDraft is null) { return; }
        CloseDraft();
        ViewportFocusRequested?.Invoke();
    }

    [RelayCommand]
    private void ActivateSelectTool()
    {
        if (_session.ActiveCropNodeId is not null || _session.ActiveCropSlotId is not null)
        {
            _session.CommitCropMode();
        }

        DisarmTypeTool();
        if (IsInlineTextEditOpen)
        {
            CancelInlineTextEdit();
        }

        StatusMessage = "أداة التحديد والتحريك نشطة";
    }

    [RelayCommand]
    private Task AddRectangleShapeAsync(CancellationToken ct) =>
        _commandRegistry.TryExecuteAsync(new CommandId("insert.rectangleShape"), ct);

    [RelayCommand]
    private Task AddEllipseShapeAsync(CancellationToken ct) =>
        _commandRegistry.TryExecuteAsync(new CommandId("insert.ellipseShape"), ct);

    [RelayCommand]
    private Task AddLineShapeAsync(CancellationToken ct) =>
        _commandRegistry.TryExecuteAsync(new CommandId("insert.lineShape"), ct);

    private Task InsertDefaultShape(
        ShapeKind kind,
        string nameAr,
        RectMm boundsMm,
        ShapeFill fill,
        StrokeSpec? stroke,
        int polygonSides = 5,
        double innerRatio = 0.5)
    {
        var shape = new ShapeNode(
            Id: NodeId.New(),
            Name: nameAr,
            BoundsMm: boundsMm,
            Kind: kind,
            Fill: fill,
            Stroke: stroke,
            PolygonSides: polygonSides,
            InnerRadiusRatio: innerRatio);
        _session.ApplyCommand($"إدراج {nameAr}", doc => FreeformSceneOperations.AddNode(doc, shape));
        _session.SetSelection([shape.Id]);
        return Task.CompletedTask;
    }
}
