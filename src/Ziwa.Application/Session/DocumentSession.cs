using System.Collections.Immutable;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Validation;

namespace Ziwa.Application.Session;

public sealed partial class DocumentSession
{
    private readonly UndoRedoStack _history;
    private string? _pendingInteractionDescription;

    public DocumentSession(ZiwaDocument initialDocument, TimeSpan? coalesceWindow = null)
    {
        ValidateOrThrow(initialDocument);
        CommittedDocument = initialDocument;
        _history = new UndoRedoStack(coalesceWindow);
    }

    public event Action? SessionChanged;

    /// <summary>
    /// High-frequency notification fired during interactive drags/resizes/rotates/crop-pan
    /// so the canvas and live readouts repaint at 60–120fps without rebuilding heavy UI lists or preflight.
    /// </summary>
    public event Action? TransientPreviewChanged;

    public ZiwaDocument CommittedDocument { get; private set; }
    public ZiwaDocument? InteractionPreview { get; private set; }
    public ZiwaDocument EffectiveDocument => InteractionPreview ?? CommittedDocument;

    public ImmutableArray<NodeId> SelectedNodeIds { get; private set; } = [];
    public SlotId? SelectedCollageSlotId { get; private set; }
    public NodeId? ActiveCropNodeId { get; private set; }
    public SlotId? ActiveCropSlotId { get; private set; }
    public NodeId? ActiveTextEditNodeId { get; private set; }
    public NodeId? EditingStickerNodeId { get; private set; }

    public bool IsInteracting => InteractionPreview is not null;
    public bool CanUndo => _history.CanUndo;
    public bool CanRedo => _history.CanRedo;
    public string? NextUndoDescription => _history.NextUndoDescription;
    public string? NextRedoDescription => _history.NextRedoDescription;
    public int UndoCount => _history.UndoCount;
    public int RedoCount => _history.RedoCount;
    public long Generation { get; private set; }
    public long Revision { get; private set; }

    public void SetSelection(ImmutableArray<NodeId> nodeIds)
    {
        HashSet<NodeId> validIds = GetSelectableNodeIds();

        ImmutableArray<NodeId> filtered = nodeIds.Where(validIds.Contains).Distinct().ToImmutableArray();
        if (SelectedNodeIds.SequenceEqual(filtered) && SelectedCollageSlotId is null)
        {
            return;
        }

        bool clearsActiveCrop = ActiveCropSlotId is not null ||
            (ActiveCropNodeId is { } activeCropId && !filtered.Contains(activeCropId));
        if (clearsActiveCrop)
        {
            SettleActiveCropBeforeTransition(notify: false);
        }

        SelectedNodeIds = filtered;
        SelectedCollageSlotId = null;
        ActiveCropSlotId = null;
        if (ActiveCropNodeId is { } cropId && !filtered.Contains(cropId))
        {
            ActiveCropNodeId = null;
        }

        if (ActiveTextEditNodeId is { } textId && !filtered.Contains(textId))
        {
            ActiveTextEditNodeId = null;
        }

        if (EditingStickerNodeId is { } stickerId && !filtered.Contains(stickerId))
        {
            EditingStickerNodeId = null;
        }

        SessionChanged?.Invoke();
    }

    public void SelectCollageSlot(SlotId? slotId)
    {
        if (slotId is { } id)
        {
            bool exists = EffectiveDocument.ActivePage.CollageLayout?.Slots.Any(s => s.Id == id) == true;
            if (!exists)
            {
                return;
            }
        }

        if (SelectedCollageSlotId == slotId && SelectedNodeIds.IsDefaultOrEmpty)
        {
            return;
        }

        if (ActiveCropNodeId is not null || (ActiveCropSlotId is not null && ActiveCropSlotId != slotId))
        {
            SettleActiveCropBeforeTransition(notify: false);
        }

        SelectedNodeIds = [];
        ActiveCropNodeId = null;
        if (ActiveCropSlotId != slotId)
        {
            ActiveCropSlotId = null;
        }

        ActiveTextEditNodeId = null;
        EditingStickerNodeId = null;
        SelectedCollageSlotId = slotId;
        SessionChanged?.Invoke();
    }

    public void OpenStickerEditor(NodeId? stickerNodeId)
    {
        if (stickerNodeId is { } id)
        {
            SceneNode? node = EffectiveDocument.ActivePage.Nodes.FirstOrDefault(n => n.Id == id);
            if (node is not StickerNode || node.IsLocked || !node.IsVisible)
            {
                return;
            }

            SettleActiveCropBeforeTransition(notify: false);
            SelectedNodeIds = [id];
            SelectedCollageSlotId = null;
            ActiveCropNodeId = null;
            ActiveCropSlotId = null;
            ActiveTextEditNodeId = null;
            EditingStickerNodeId = id;
            SessionChanged?.Invoke();
            return;
        }

        if (EditingStickerNodeId is not null)
        {
            EditingStickerNodeId = null;
            SessionChanged?.Invoke();
        }
    }

    public void ClearSelection()
    {
        if (SelectedNodeIds.IsDefaultOrEmpty &&
            SelectedCollageSlotId is null &&
            ActiveCropNodeId is null &&
            ActiveCropSlotId is null &&
            ActiveTextEditNodeId is null &&
            EditingStickerNodeId is null)
        {
            return;
        }

        SettleActiveCropBeforeTransition(notify: false);
        SelectedNodeIds = [];
        SelectedCollageSlotId = null;
        ActiveCropNodeId = null;
        ActiveCropSlotId = null;
        ActiveTextEditNodeId = null;
        EditingStickerNodeId = null;
        SessionChanged?.Invoke();
    }

    public void EnterCropMode(NodeId imageNodeId)
    {
        SceneNode? node = EffectiveDocument.ActivePage.Nodes.FirstOrDefault(n => n.Id == imageNodeId);
        if (node is null || node.IsLocked || !node.IsVisible)
        {
            return;
        }

        if (node is not (ImageNode or ShapeNode { Fill: ImageShapeFill }))
        {
            return;
        }

        if (ActiveCropNodeId != imageNodeId || ActiveCropSlotId is not null)
        {
            SettleActiveCropBeforeTransition(notify: false);
        }

        SelectedNodeIds = [imageNodeId];
        SelectedCollageSlotId = null;
        ActiveCropNodeId = imageNodeId;
        ActiveCropSlotId = null;
        ActiveTextEditNodeId = null;
        EditingStickerNodeId = null;
        BeginInteraction("قص الصورة الموضعي");
    }

    public void EnterSlotCropMode(SlotId slotId)
    {
        Domain.Collage.CollageSlot? slot = EffectiveDocument.ActivePage.CollageLayout?.Slots
            .FirstOrDefault(s => s.Id == slotId);
        if (slot is null || slot.AssignedAssetId is not { IsEmpty: false })
        {
            return;
        }

        if (ActiveCropNodeId is not null || ActiveCropSlotId != slotId)
        {
            SettleActiveCropBeforeTransition(notify: false);
        }

        SelectedNodeIds = [];
        SelectedCollageSlotId = slotId;
        ActiveCropNodeId = null;
        ActiveCropSlotId = slotId;
        ActiveTextEditNodeId = null;
        EditingStickerNodeId = null;
        BeginInteraction("قص وتأطير خانة الكولاج");
    }

    public bool CommitCropMode()
    {
        if (ActiveCropNodeId is null && ActiveCropSlotId is null)
        {
            return false;
        }

        ActiveCropNodeId = null;
        ActiveCropSlotId = null;
        return CommitInteraction();
    }

    public void ExitCropMode(bool cancel = true)
    {
        if (ActiveCropNodeId is null && ActiveCropSlotId is null)
        {
            return;
        }

        ActiveCropNodeId = null;
        ActiveCropSlotId = null;
        if (cancel)
        {
            CancelInteraction();
        }
        else
        {
            CommitInteraction();
        }
    }

    public void EnterTextEditMode(NodeId textNodeId)
    {
        SceneNode? node = EffectiveDocument.ActivePage.Nodes.FirstOrDefault(n => n.Id == textNodeId);
        if (node is not TextNode || node.IsLocked || !node.IsVisible)
        {
            return;
        }

        SettleActiveCropBeforeTransition(notify: false);
        SelectedNodeIds = [textNodeId];
        SelectedCollageSlotId = null;
        ActiveTextEditNodeId = textNodeId;
        ActiveCropNodeId = null;
        ActiveCropSlotId = null;
        EditingStickerNodeId = null;
        SessionChanged?.Invoke();
    }

    private void SettleActiveCropBeforeTransition(bool notify)
    {
        if (ActiveCropNodeId is null && ActiveCropSlotId is null)
        {
            return;
        }

        ActiveCropNodeId = null;
        ActiveCropSlotId = null;
        if (InteractionPreview is not null)
        {
            if (notify)
            {
                CommitInteraction();
                return;
            }

            ZiwaDocument after = InteractionPreview;
            ZiwaDocument before = CommittedDocument;
            InteractionPreview = null;
            string description = _pendingInteractionDescription ?? "قص الصورة الموضعي";
            _pendingInteractionDescription = null;
            if (!ReferenceEquals(before, after) && !Equals(before, after))
            {
                ValidateOrThrow(after);
                _history.Push(description, before, after);
                CommittedDocument = after;
                Revision++;
                PruneSelection();
            }
        }
    }

    public void ExitTextEditMode()
    {
        if (ActiveTextEditNodeId is null)
        {
            return;
        }

        ActiveTextEditNodeId = null;
        SessionChanged?.Invoke();
    }

    private HashSet<NodeId> GetSelectableNodeIds() => EffectiveDocument.ActivePage.Nodes
        .Where(n => n.IsVisible && !n.IsLocked)
        .Select(n => n.Id)
        .ToHashSet();

    private void PruneSelection()
    {
        HashSet<NodeId> selectableIds = GetSelectableNodeIds();
        SelectedNodeIds = SelectedNodeIds.Where(selectableIds.Contains).ToImmutableArray();
        if (ActiveCropNodeId is { } cropId && !selectableIds.Contains(cropId))
        {
            ActiveCropNodeId = null;
        }

        if (ActiveTextEditNodeId is { } textId && !selectableIds.Contains(textId))
        {
            ActiveTextEditNodeId = null;
        }

        if (EditingStickerNodeId is { } stickerId && !selectableIds.Contains(stickerId))
        {
            EditingStickerNodeId = null;
        }

        if (SelectedCollageSlotId is { } slotId &&
            EffectiveDocument.ActivePage.CollageLayout?.Slots.Any(s => s.Id == slotId) != true)
        {
            SelectedCollageSlotId = null;
        }

        if (ActiveCropSlotId is { } activeSlotId &&
            EffectiveDocument.ActivePage.CollageLayout?.Slots.Any(s => s.Id == activeSlotId && s.AssignedAssetId is { IsEmpty: false }) != true)
        {
            ActiveCropSlotId = null;
        }
    }

    private static void ValidateActivePageOrThrow(ZiwaDocument document) =>
        ThrowIfInvalid(SchemaValidator.ValidateActivePage(document));

    private static void ValidateOrThrow(ZiwaDocument document) =>
        ThrowIfInvalid(SchemaValidator.ValidateDocument(document));

    private static void ThrowIfInvalid(ValidationResult validation)
    {
        if (!validation.IsValid)
        {
            throw new InvalidOperationException(
                $"Document failed schema validation: {string.Join("; ", validation.Errors)}");
        }
    }
}
