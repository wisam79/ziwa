using System.Collections.Immutable;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Session;

public sealed partial class DocumentSession
{
    public void BeginInteraction(string descriptionAr)
    {
        if (IsInteracting)
        {
            return;
        }

        _pendingInteractionDescription = descriptionAr;
        InteractionPreview = CommittedDocument;
        SessionChanged?.Invoke();
    }

    public void UpdateTransientPreview(Func<ZiwaDocument, ZiwaDocument> previewMutator)
    {
        ArgumentNullException.ThrowIfNull(previewMutator);

        ZiwaDocument baseDoc = InteractionPreview ?? CommittedDocument;
        ZiwaDocument next = previewMutator(baseDoc);
        ValidateActivePageOrThrow(next);
        InteractionPreview = next;
        TransientPreviewChanged?.Invoke();
    }

    public bool CommitInteraction()
    {
        if (InteractionPreview is null)
        {
            if (ActiveCropNodeId is not null || ActiveCropSlotId is not null)
            {
                ActiveCropNodeId = null;
                ActiveCropSlotId = null;
                SessionChanged?.Invoke();
            }

            return false;
        }

        ZiwaDocument after = InteractionPreview;
        ZiwaDocument before = CommittedDocument;
        ValidateOrThrow(after);
        InteractionPreview = null;
        ActiveCropNodeId = null;
        ActiveCropSlotId = null;
        string description = _pendingInteractionDescription ?? "تعديل تفاعلي";
        _pendingInteractionDescription = null;

        if (!ReferenceEquals(before, after) && !Equals(before, after))
        {
            _history.Push(description, before, after);
            CommittedDocument = after;
            Revision++;
            PruneSelection();
            SessionChanged?.Invoke();
            return true;
        }

        SessionChanged?.Invoke();
        return false;
    }

    public void CancelInteraction()
    {
        if (InteractionPreview is null && ActiveCropNodeId is null && ActiveCropSlotId is null)
        {
            return;
        }

        InteractionPreview = null;
        ActiveCropNodeId = null;
        ActiveCropSlotId = null;
        _pendingInteractionDescription = null;
        SessionChanged?.Invoke();
    }

    public bool ApplyCommand(
        string descriptionAr,
        Func<ZiwaDocument, ZiwaDocument> mutator,
        string? coalesceKey = null,
        DateTimeOffset? timestampUtc = null)
    {
        ArgumentNullException.ThrowIfNull(mutator);

        if (IsInteracting)
        {
            CancelInteraction();
        }

        ZiwaDocument before = CommittedDocument;
        ZiwaDocument after = mutator(before);
        ValidateOrThrow(after);

        if (ReferenceEquals(before, after) || Equals(before, after))
        {
            return false;
        }

        _history.Push(descriptionAr, before, after, coalesceKey, timestampUtc);
        CommittedDocument = after;
        Revision++;
        PruneSelection();
        SessionChanged?.Invoke();
        return true;
    }

    public void ReplaceDocument(ZiwaDocument newDocument)
    {
        ValidateOrThrow(newDocument);
        InteractionPreview = null;
        _pendingInteractionDescription = null;
        CommittedDocument = newDocument;
        Generation++;
        Revision++;
        SelectedNodeIds = [];
        SelectedCollageSlotId = null;
        ActiveCropNodeId = null;
        ActiveCropSlotId = null;
        ActiveTextEditNodeId = null;
        EditingStickerNodeId = null;
        _history.Clear();
        SessionChanged?.Invoke();
    }

    public bool Undo()
    {
        if (IsInteracting)
        {
            CancelInteraction();
        }

        if (!_history.TryUndo(out UndoSnapshotEntry? entry) || entry is null)
        {
            return false;
        }

        CommittedDocument = entry.Before;
        Revision++;
        PruneSelection();
        SessionChanged?.Invoke();
        return true;
    }

    public bool Redo()
    {
        if (IsInteracting)
        {
            CancelInteraction();
        }

        if (!_history.TryRedo(out UndoSnapshotEntry? entry) || entry is null)
        {
            return false;
        }

        CommittedDocument = entry.After;
        Revision++;
        PruneSelection();
        SessionChanged?.Invoke();
        return true;
    }

    public OperationTicket CreateOperationTicket(
        NodeId? targetNodeId = null,
        CancellationToken token = default,
        SlotId? targetSlotId = null,
        PageId? targetPageId = null,
        AssetId? expectedSourceAssetId = null,
        bool requireExactRevision = false)
    {
        return new OperationTicket(
            Guid.NewGuid(),
            CommittedDocument.Id,
            targetNodeId,
            token,
            targetSlotId,
            targetPageId ?? CommittedDocument.ActivePage.Id,
            Generation,
            expectedSourceAssetId,
            requireExactRevision ? Revision : null);
    }

    public bool TryApplyAsyncResult(
        OperationTicket ticket,
        string descriptionAr,
        Func<ZiwaDocument, ZiwaDocument> mutator)
    {
        ArgumentNullException.ThrowIfNull(mutator);

        if (ticket.Token.IsCancellationRequested || CommittedDocument.Id != ticket.DocumentId)
        {
            return false;
        }

        if (ticket.ExpectedGeneration is long expectedGen && Generation != expectedGen)
        {
            return false;
        }

        if (ticket.ExpectedRevision is long expectedRev && Revision != expectedRev)
        {
            return false;
        }

        PageModel? targetPage = ticket.TargetPageId is { IsEmpty: false } pageId
            ? CommittedDocument.Pages.FirstOrDefault(p => p.Id == pageId)
            : CommittedDocument.ActivePage;

        if (targetPage is null)
        {
            return false;
        }

        if (ticket.TargetNodeId is { } targetId)
        {
            SceneNode? target = FindNodeRecursive(targetPage.Nodes, targetId);
            if (target is null || target.IsLocked)
            {
                return false;
            }

            if (ticket.ExpectedSourceAssetId is { IsEmpty: false } expNodeAsset && target is ImageNode img &&
                img.OriginalAssetId != expNodeAsset && img.CurrentAssetId != expNodeAsset)
            {
                return false;
            }
        }

        if (ticket.TargetSlotId is { } slotId)
        {
            var slot = targetPage.CollageLayout?.Slots.FirstOrDefault(s => s.Id == slotId);
            if (slot is null || slot.AssignedAssetId is not { IsEmpty: false })
            {
                return false;
            }

            if (ticket.ExpectedSourceAssetId is { IsEmpty: false } expSlotAsset &&
                slot.OriginalAssetId != expSlotAsset && slot.AssignedAssetId != expSlotAsset)
            {
                return false;
            }
        }

        return ApplyCommand(descriptionAr, mutator);
    }

    private static SceneNode? FindNodeRecursive(ImmutableArray<SceneNode> nodes, NodeId targetId)
    {
        foreach (SceneNode node in nodes)
        {
            if (node.Id == targetId)
            {
                return node;
            }

            if (node is GroupNode group)
            {
                SceneNode? nested = FindNodeRecursive(group.Children, targetId);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        return null;
    }
}
