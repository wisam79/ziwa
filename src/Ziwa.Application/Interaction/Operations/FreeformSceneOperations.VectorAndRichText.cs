using System.Collections.Immutable;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Interaction;

public static partial class FreeformSceneOperations
{
    public static ZiwaDocument ReplaceShapesWithCustomPath(
        ZiwaDocument doc,
        ImmutableArray<NodeId> sourceIds,
        ShapeNode resultShape)
    {
        if (sourceIds.IsDefaultOrEmpty)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        HashSet<NodeId> removeSet = sourceIds.ToHashSet();
        int insertIndex = -1;
        var nextNodes = ImmutableArray.CreateBuilder<SceneNode>(page.Nodes.Length);

        for (int i = 0; i < page.Nodes.Length; i++)
        {
            SceneNode node = page.Nodes[i];
            if (removeSet.Contains(node.Id))
            {
                if (insertIndex < 0)
                {
                    insertIndex = nextNodes.Count;
                }

                continue;
            }

            nextNodes.Add(node);
        }

        if (insertIndex < 0)
        {
            return doc;
        }

        nextNodes.Insert(insertIndex, resultShape);
        PageModel nextPage = page with { Nodes = nextNodes.ToImmutable() };
        return doc with
        {
            Pages = doc.Pages.SetItem(doc.ActivePageIndex, nextPage),
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    public static ZiwaDocument InsertNodeBehind(
        ZiwaDocument doc,
        NodeId targetNodeId,
        SceneNode backingNode)
    {
        PageModel page = doc.ActivePage;
        int targetIndex = -1;
        for (int i = 0; i < page.Nodes.Length; i++)
        {
            if (page.Nodes[i].Id == targetNodeId)
            {
                targetIndex = i;
                break;
            }
        }

        if (targetIndex < 0)
        {
            return doc;
        }

        ImmutableArray<SceneNode> nextNodes = page.Nodes.Insert(targetIndex, backingNode);
        PageModel nextPage = page with { Nodes = nextNodes };
        return doc with
        {
            Pages = doc.Pages.SetItem(doc.ActivePageIndex, nextPage),
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    public static ZiwaDocument ApplyAutoFaceFraming(
        ZiwaDocument doc,
        NodeId imageNodeId,
        CropSpec framingCrop,
        double straightenDeltaDeg = 0.0,
        PageId? targetPageId = null)
    {
        if (Math.Abs(straightenDeltaDeg) < 0.001 || !double.IsFinite(straightenDeltaDeg))
        {
            return ApplyAutoFaceFraming(doc, imageNodeId, framingCrop, targetPageId);
        }

        ZiwaDocument framed = ApplyAutoFaceFraming(doc, imageNodeId, framingCrop, targetPageId);
        if (ReferenceEquals(framed, doc))
        {
            return doc;
        }

        int pageIndex = framed.ActivePageIndex;
        if (targetPageId is { } pid)
        {
            for (int i = 0; i < framed.Pages.Length; i++)
            {
                if (framed.Pages[i].Id == pid)
                {
                    pageIndex = i;
                    break;
                }
            }
        }

        PageModel page = framed.Pages[pageIndex];
        int nodeIndex = -1;
        for (int i = 0; i < page.Nodes.Length; i++)
        {
            if (page.Nodes[i].Id == imageNodeId)
            {
                nodeIndex = i;
                break;
            }
        }

        if (nodeIndex < 0 || page.Nodes[nodeIndex] is not ImageNode img || img.IsLocked)
        {
            return framed;
        }

        double nextRotation = img.RotationDeg + Math.Clamp(straightenDeltaDeg, -12.0, 12.0);
        ImageNode updated = img with { RotationDeg = nextRotation };
        PageModel updatedPage = page with { Nodes = page.Nodes.SetItem(nodeIndex, updated) };
        return framed with
        {
            Pages = framed.Pages.SetItem(pageIndex, updatedPage),
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        };
    }

    public static ZiwaDocument ApplyTextStyleRun(
        ZiwaDocument doc,
        NodeId textNodeId,
        TextStyleRun incomingRun)
    {
        if (doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == textNodeId) is not TextNode { IsLocked: false } text)
        {
            return doc;
        }

        int textLen = text.Text.Length;
        if (textLen == 0 || incomingRun.Length <= 0)
        {
            return doc;
        }

        int start = Math.Clamp(incomingRun.StartIndex, 0, textLen - 1);
        var runs = TextRunEditing.Patch(text, start, incomingRun.Length, incomingRun);
        return ReplaceTextDraft(doc, text, text.Text, runs);
    }

    public static ZiwaDocument ClearTextStyleRuns(ZiwaDocument doc, NodeId textNodeId)
    {
        if (doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == textNodeId) is not TextNode { IsLocked: false } text)
        {
            return doc;
        }

        return text.StyleRuns.IsDefaultOrEmpty
            ? doc
            : ReplaceNode(doc, text.Id, text with { StyleRuns = default });
    }
}
