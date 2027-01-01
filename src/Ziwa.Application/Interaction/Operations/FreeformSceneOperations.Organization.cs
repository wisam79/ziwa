using System.Collections.Immutable;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Interaction;

public static partial class FreeformSceneOperations
{
    public static ZiwaDocument BringForward(ZiwaDocument doc, ImmutableArray<NodeId> selectedIds) =>
        ReorderNodes(doc, selectedIds, ZOrderAction.Forward);

    public static ZiwaDocument SendBackward(ZiwaDocument doc, ImmutableArray<NodeId> selectedIds) =>
        ReorderNodes(doc, selectedIds, ZOrderAction.Backward);

    public static ZiwaDocument BringToFront(ZiwaDocument doc, ImmutableArray<NodeId> selectedIds) =>
        ReorderNodes(doc, selectedIds, ZOrderAction.Front);

    public static ZiwaDocument SendToBack(ZiwaDocument doc, ImmutableArray<NodeId> selectedIds) =>
        ReorderNodes(doc, selectedIds, ZOrderAction.Back);

    public static ZiwaDocument RenameNode(ZiwaDocument doc, NodeId nodeId, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName))
        {
            return doc;
        }

        string sanitized = newName.Trim();
        if (sanitized.Length > 120)
        {
            sanitized = sanitized[..120];
        }

        PageModel page = doc.ActivePage;
        int idx = -1;
        for (int i = 0; i < page.Nodes.Length; i++)
        {
            if (page.Nodes[i].Id == nodeId)
            {
                idx = i;
                break;
            }
        }

        if (idx < 0 || string.Equals(page.Nodes[idx].Name, sanitized, StringComparison.Ordinal))
        {
            return doc;
        }

        SceneNode renamed = page.Nodes[idx] with { Name = sanitized };
        return doc with { Pages = doc.Pages.SetItem(doc.ActivePageIndex, page with { Nodes = page.Nodes.SetItem(idx, renamed) }) };
    }

    public static ZiwaDocument GroupNodes(
        ZiwaDocument doc,
        ImmutableArray<NodeId> selectedIds,
        out NodeId createdGroupId)
    {
        createdGroupId = NodeId.Empty;
        if (selectedIds.IsDefaultOrEmpty || selectedIds.Length < 2)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        HashSet<NodeId> idSet = selectedIds.ToHashSet();
        List<SceneNode> members = [];
        int insertIndex = -1;

        for (int i = 0; i < page.Nodes.Length; i++)
        {
            SceneNode node = page.Nodes[i];
            if (idSet.Contains(node.Id) && !node.IsLocked)
            {
                members.Add(node);
                insertIndex = i;
            }
        }

        if (members.Count < 2)
        {
            return doc;
        }

        SelectionBoundsInfo bounds = HitTestEngine.ComputeSelectionBounds(
            page,
            members.Select(m => m.Id).ToImmutableArray());

        createdGroupId = NodeId.New();
        var group = new GroupNode(
            Id: createdGroupId,
            Name: $"مجموعة ({members.Count})",
            BoundsMm: bounds.BoundsMm,
            Children: [.. members]);

        var next = ImmutableArray.CreateBuilder<SceneNode>();
        bool inserted = false;
        for (int i = 0; i < page.Nodes.Length; i++)
        {
            SceneNode node = page.Nodes[i];
            if (idSet.Contains(node.Id) && !node.IsLocked)
            {
                if (i == insertIndex && !inserted)
                {
                    next.Add(group);
                    inserted = true;
                }

                continue;
            }

            next.Add(node);
        }

        return ReplaceActivePageNodes(doc, next.ToImmutable());
    }

    public static ZiwaDocument UngroupNodes(
        ZiwaDocument doc,
        ImmutableArray<NodeId> selectedIds,
        out ImmutableArray<NodeId> restoredChildIds)
    {
        var restoredBuilder = ImmutableArray.CreateBuilder<NodeId>();
        if (selectedIds.IsDefaultOrEmpty)
        {
            restoredChildIds = [];
            return doc;
        }

        PageModel page = doc.ActivePage;
        HashSet<NodeId> idSet = selectedIds.ToHashSet();
        var next = ImmutableArray.CreateBuilder<SceneNode>();
        bool changed = false;

        foreach (SceneNode node in page.Nodes)
        {
            if (idSet.Contains(node.Id) && !node.IsLocked && node is GroupNode group)
            {
                changed = true;
                foreach (SceneNode child in group.Children)
                {
                    SceneNode released = ReleaseChildFromGroup(group, child);
                    next.Add(released);
                    restoredBuilder.Add(released.Id);
                }
            }
            else
            {
                next.Add(node);
            }
        }

        restoredChildIds = restoredBuilder.ToImmutable();
        return changed ? ReplaceActivePageNodes(doc, next.ToImmutable()) : doc;
    }

    public static ZiwaDocument DeleteNodes(ZiwaDocument doc, IReadOnlySet<NodeId> ids)
    {
        if (ids.Count == 0)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        ImmutableArray<SceneNode> remaining = page.Nodes
            .Where(n => !ids.Contains(n.Id) || n.IsLocked)
            .ToImmutableArray();

        return remaining.Length == page.Nodes.Length ? doc : ReplaceActivePageNodes(doc, remaining);
    }

    public static ZiwaDocument DuplicateSelection(
        ZiwaDocument doc,
        ImmutableArray<NodeId> selectedIds,
        out ImmutableArray<NodeId> createdIds,
        double offsetMm = 8.0)
    {
        if (selectedIds.IsDefaultOrEmpty)
        {
            createdIds = [];
            return doc;
        }

        PageModel page = doc.ActivePage;
        HashSet<NodeId> idSet = selectedIds.ToHashSet();
        var nextNodes = ImmutableArray.CreateBuilder<SceneNode>(page.Nodes.Length + idSet.Count);
        nextNodes.AddRange(page.Nodes);

        var createdBuilder = ImmutableArray.CreateBuilder<NodeId>();
        foreach (SceneNode node in page.Nodes)
        {
            if (!idSet.Contains(node.Id) || node.IsLocked)
            {
                continue;
            }

            SceneNode clone = CloneNodeWithNewIds(node, offsetMm, isRoot: true);
            nextNodes.Add(clone);
            createdBuilder.Add(clone.Id);
        }

        createdIds = createdBuilder.ToImmutable();
        return createdIds.IsEmpty ? doc : ReplaceActivePageNodes(doc, nextNodes.ToImmutable());
    }

    private static ZiwaDocument ReorderNodes(ZiwaDocument doc, ImmutableArray<NodeId> selectedIds, ZOrderAction action)
    {
        if (selectedIds.IsDefaultOrEmpty)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        List<SceneNode> list = page.Nodes.ToList();
        HashSet<NodeId> idSet = selectedIds.ToHashSet();

        switch (action)
        {
            case ZOrderAction.Forward:
                for (int i = list.Count - 2; i >= 0; i--)
                {
                    if (idSet.Contains(list[i].Id) && !idSet.Contains(list[i + 1].Id))
                    {
                        (list[i], list[i + 1]) = (list[i + 1], list[i]);
                    }
                }

                break;

            case ZOrderAction.Backward:
                for (int i = 1; i < list.Count; i++)
                {
                    if (idSet.Contains(list[i].Id) && !idSet.Contains(list[i - 1].Id))
                    {
                        (list[i], list[i - 1]) = (list[i - 1], list[i]);
                    }
                }

                break;

            case ZOrderAction.Front:
                list = [.. list.Where(n => !idSet.Contains(n.Id)), .. list.Where(n => idSet.Contains(n.Id))];
                break;

            case ZOrderAction.Back:
                list = [.. list.Where(n => idSet.Contains(n.Id)), .. list.Where(n => !idSet.Contains(n.Id))];
                break;
        }

        return list.SequenceEqual(page.Nodes) ? doc : ReplaceActivePageNodes(doc, [.. list]);
    }

    private enum ZOrderAction
    {
        Forward,
        Backward,
        Front,
        Back,
    }
}
