using System.Collections.Immutable;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Interaction;

public static partial class FreeformSceneOperations
{
    private static int ResolvePageIndex(ZiwaDocument doc, PageId? targetPageId)
    {
        if (targetPageId is not { IsEmpty: false } pid)
        {
            return doc.ActivePageIndex;
        }

        for (int i = 0; i < doc.Pages.Length; i++)
        {
            if (doc.Pages[i].Id == pid)
            {
                return i;
            }
        }

        return -1;
    }

    private static ZiwaDocument ReplaceNodeOnPage(ZiwaDocument doc, int pageIndex, NodeId nodeId, SceneNode replacement)
    {
        PageModel page = doc.Pages[pageIndex];
        ImmutableArray<SceneNode> nextNodes = page.Nodes
            .Select(n => n.Id == nodeId ? replacement : n)
            .ToImmutableArray();
        PageModel nextPage = page with { Nodes = nextNodes };
        ImmutableArray<PageModel> nextPages = doc.Pages.SetItem(pageIndex, nextPage);
        return doc with { Pages = nextPages, UpdatedAtUtc = DateTimeOffset.UtcNow };
    }

    private static ZiwaDocument ReplaceNode(ZiwaDocument doc, NodeId nodeId, SceneNode replacement)
    {
        ImmutableArray<SceneNode> next = doc.ActivePage.Nodes
            .Select(n => n.Id == nodeId ? replacement : n)
            .ToImmutableArray();
        return ReplaceActivePageNodes(doc, next);
    }

    private static ZiwaDocument ReplaceActivePageNodes(ZiwaDocument doc, ImmutableArray<SceneNode> nextNodes)
    {
        PageModel nextPage = doc.ActivePage with { Nodes = nextNodes };
        ImmutableArray<PageModel> nextPages = doc.Pages.SetItem(doc.ActivePageIndex, nextPage);
        return doc with { Pages = nextPages, UpdatedAtUtc = DateTimeOffset.UtcNow };
    }

    private static SceneNode TranslateNodeRecursive(SceneNode node, double dxMm, double dyMm)
    {
        RectMm moved = node.BoundsMm with { X = node.BoundsMm.X + dxMm, Y = node.BoundsMm.Y + dyMm };
        if (node is GroupNode group)
        {
            ImmutableArray<SceneNode> movedChildren = group.Children
                .Select(c => TranslateNodeRecursive(c, dxMm, dyMm))
                .ToImmutableArray();
            return group with { BoundsMm = moved, Children = movedChildren };
        }

        return node with { BoundsMm = moved };
    }

    private static SceneNode ResizeSingleNodeRecursive(SceneNode node, RectMm newBounds)
    {
        if (node is GroupNode group && group.BoundsMm.Width > 0 && group.BoundsMm.Height > 0)
        {
            double sx = newBounds.Width / group.BoundsMm.Width;
            double sy = newBounds.Height / group.BoundsMm.Height;
            ImmutableArray<SceneNode> scaledChildren = group.Children.Select(c =>
            {
                var childBounds = new RectMm(
                    newBounds.X + ((c.BoundsMm.X - group.BoundsMm.X) * sx),
                    newBounds.Y + ((c.BoundsMm.Y - group.BoundsMm.Y) * sy),
                    Math.Max(1.0, c.BoundsMm.Width * sx),
                    Math.Max(1.0, c.BoundsMm.Height * sy));
                return ResizeSingleNodeRecursive(c, childBounds);
            }).ToImmutableArray();
            return group with { BoundsMm = newBounds, Children = scaledChildren };
        }

        return node with { BoundsMm = newBounds };
    }

    private static SceneNode ReleaseChildFromGroup(GroupNode group, SceneNode child)
    {
        if (Math.Abs(group.RotationDeg) < 0.0001)
        {
            return child;
        }

        (double cx, double cy) = HitTestEngine.RotatePoint(
            child.BoundsMm.CenterX,
            child.BoundsMm.CenterY,
            group.BoundsMm.CenterX,
            group.BoundsMm.CenterY,
            group.RotationDeg);

        return child with
        {
            BoundsMm = child.BoundsMm with
            {
                X = cx - (child.BoundsMm.Width * 0.5),
                Y = cy - (child.BoundsMm.Height * 0.5),
            },
            RotationDeg = child.RotationDeg + group.RotationDeg,
        };
    }

    private static SceneNode CloneNodeWithNewIds(SceneNode node, double offsetMm, bool isRoot)
    {
        RectMm shiftedBounds = node.BoundsMm with
        {
            X = node.BoundsMm.X + offsetMm,
            Y = node.BoundsMm.Y + offsetMm,
        };
        string clonedName = isRoot && !node.Name.EndsWith(" (نسخة)", StringComparison.Ordinal)
            ? $"{node.Name} (نسخة)"
            : node.Name;

        SceneNode baseClone = node with
        {
            Id = NodeId.New(),
            Name = clonedName,
            BoundsMm = shiftedBounds,
        };

        if (baseClone is GroupNode group)
        {
            ImmutableArray<SceneNode> clonedChildren = group.Children
                .Select(c => CloneNodeWithNewIds(c, offsetMm, isRoot: false))
                .ToImmutableArray();
            return group with { Children = clonedChildren };
        }

        return baseClone;
    }
}
