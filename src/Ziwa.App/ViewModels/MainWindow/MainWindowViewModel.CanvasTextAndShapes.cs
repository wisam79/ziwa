using CommunityToolkit.Mvvm.Input;
using Ziwa.Application.Commands;
using Ziwa.Application.Interaction;
using Ziwa.Application.Session;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private void SetTypeScope(OperationTicket? scope)
    {
        if (_typeScope == scope) { return; }
        _typeScope = scope;
        OnPropertyChanged(nameof(IsTypeToolActive));
        OnPropertyChanged(nameof(IsSelectToolActive));
        OnPropertyChanged(nameof(IsQuickBarVisible));
        OnPropertyChanged(nameof(IsEmptyFreeformPageActionBarVisible));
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
        EnsureSystemFontsLoaded();
        _textDraft = draft;
        _draftRuns = draft.Original.StyleRuns;
        InlineTextEditDraft = draft.Original.Text;
        InlineTextSelectionStart = 0;
        InlineTextSelectionLength = 0;
        IsInlineTextEditOpen = true;
        RefreshDraftPreview();
        CommitInlineTextEditCommand.NotifyCanExecuteChanged();
        NotifyContextualUxProperties();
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
            current.Text == draft.Original.Text && current.StyleRuns.AsSpan().SequenceEqual(draft.Original.StyleRuns.AsSpan());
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
            if (IsCurrentDraft(draft))
            {
                RefreshDraftPreview();
                return;
            }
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
        _draftRuns = default;
        _inputSelection = null;
        _draftUndo.Clear();
        _draftRedo.Clear();
        InlineTextSelectionStart = 0;
        InlineTextSelectionLength = 0;
        IsInlineTextEditOpen = false;
        InlineTextEditDraft = string.Empty;
        RefreshDraftPreview();
        CommitInlineTextEditCommand.NotifyCanExecuteChanged();
        NotifyContextualUxProperties();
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
        if (IsProjectEditable) { CommitInlineTextEditCore(requestFocus: true); }
    }

    // ProjectWorkspace already owns the operation gate and has disabled interactive editing.
    private void CommitPendingInlineTextEdit() => CommitInlineTextEditCore(requestFocus: false);

    private void CommitInlineTextEditCore(bool requestFocus)
    {
        if (!CanCommitInlineTextEdit() || _textDraft is not { } draft) { return; }
        bool current = IsCurrentDraft(draft);
        string content = InlineTextEditDraft;
        var runs = _draftRuns;
        CloseDraft();
        if (!current || !IsCurrentPage(draft.Scope)) { return; }
        if (draft.Scope.TargetNodeId is { } id)
        {
            _session.ApplyCommand("تعديل النص", doc => FreeformSceneOperations.CommitTextDraft(doc, id, content, runs));
        }
        else
        {
            var node = draft.Original with { Text = content, StyleRuns = runs };
            _session.ApplyCommand("إدراج نص", doc => FreeformSceneOperations.AddNode(doc, node));
            _session.SetSelection([node.Id]);
        }
        if (requestFocus)
        {
            StatusMessage = "تم حفظ النص";
            ViewportFocusRequested?.Invoke();
        }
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

    [RelayCommand] private Task AddRectangleShapeAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("insert.rectangleShape"), ct);
    [RelayCommand] private Task AddEllipseShapeAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("insert.ellipseShape"), ct);
    [RelayCommand] private Task AddLineShapeAsync(CancellationToken ct) => _commandRegistry.TryExecuteAsync(new CommandId("insert.lineShape"), ct);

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
