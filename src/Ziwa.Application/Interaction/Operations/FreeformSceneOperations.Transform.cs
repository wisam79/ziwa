using System.Collections.Immutable;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Interaction;

public static partial class FreeformSceneOperations
{
    public static ZiwaDocument AddNode(ZiwaDocument doc, SceneNode node)
    {
        PageModel page = doc.ActivePage;
        return ReplaceActivePageNodes(doc, page.Nodes.Add(node));
    }

    public static ZiwaDocument TranslateNodes(
        ZiwaDocument doc,
        IReadOnlySet<NodeId> ids,
        double dxMm,
        double dyMm)
    {
        if (ids.Count == 0 || (Math.Abs(dxMm) < 0.00001 && Math.Abs(dyMm) < 0.00001))
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        ImmutableArray<SceneNode> updated = page.Nodes
            .Select(n => ids.Contains(n.Id) && !n.IsLocked ? TranslateNodeRecursive(n, dxMm, dyMm) : n)
            .ToImmutableArray();

        return ReplaceActivePageNodes(doc, updated);
    }

    public static ZiwaDocument ResizeSelection(
        ZiwaDocument doc,
        ImmutableArray<NodeId> selectedIds,
        TransformHandleKind handle,
        double pointerXMm,
        double pointerYMm,
        bool lockAspectRatio,
        double minSizeMm = 2.0,
        bool fromCenter = false,
        bool scalePointTextFontSize = false)
    {
        if (selectedIds.IsDefaultOrEmpty || handle is TransformHandleKind.None or TransformHandleKind.Rotate)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        if (selectedIds.Length == 1)
        {
            SceneNode? target = page.Nodes.FirstOrDefault(n => n.Id == selectedIds[0]);
            if (target is null || target.IsLocked)
            {
                return doc;
            }

            RectMm newBounds = ComputeSingleResizedBounds(
                target.BoundsMm,
                target.RotationDeg,
                handle,
                pointerXMm,
                pointerYMm,
                lockAspectRatio,
                minSizeMm,
                fromCenter);

            if (scalePointTextFontSize &&
                target is TextNode { WrapToFrame: false } pointText &&
                (pointText.Curve is null || pointText.Curve.Kind == TextCurveKind.None) &&
                pointText.BoundsMm.Height > 0.1)
            {
                double scaleFactor = newBounds.Height / pointText.BoundsMm.Height;
                double nextFontSizePt = Math.Clamp(Math.Round(pointText.FontSizePt * scaleFactor, 2), 6.0, 240.0);
                return ReplaceNode(doc, pointText.Id, pointText with
                {
                    BoundsMm = newBounds,
                    FontSizePt = nextFontSizePt,
                });
            }

            return ReplaceNode(doc, target.Id, ResizeSingleNodeRecursive(target, newBounds));
        }

        SelectionBoundsInfo selInfo = HitTestEngine.ComputeSelectionBounds(page, selectedIds);
        if (!selInfo.HasSelection)
        {
            return doc;
        }

        RectMm oldBox = selInfo.BoundsMm;
        RectMm newBox = ComputeAxisAlignedResizedBounds(oldBox, handle, pointerXMm, pointerYMm, lockAspectRatio, minSizeMm, fromCenter);
        double scaleX = newBox.Width / oldBox.Width;
        double scaleY = newBox.Height / oldBox.Height;

        HashSet<NodeId> idSet = selectedIds.ToHashSet();
        ImmutableArray<SceneNode> updated = page.Nodes.Select(n =>
        {
            if (!idSet.Contains(n.Id) || n.IsLocked)
            {
                return n;
            }

            var mapped = new RectMm(
                newBox.X + ((n.BoundsMm.X - oldBox.X) * scaleX),
                newBox.Y + ((n.BoundsMm.Y - oldBox.Y) * scaleY),
                Math.Max(minSizeMm, n.BoundsMm.Width * scaleX),
                Math.Max(minSizeMm, n.BoundsMm.Height * scaleY));
            return ResizeSingleNodeRecursive(n, mapped);
        }).ToImmutableArray();

        return ReplaceActivePageNodes(doc, updated);
    }

    public static ZiwaDocument RotateSelection(
        ZiwaDocument doc,
        ImmutableArray<NodeId> selectedIds,
        double pointerXMm,
        double pointerYMm,
        bool snap15Degrees)
    {
        if (selectedIds.IsDefaultOrEmpty)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        SelectionBoundsInfo selInfo = HitTestEngine.ComputeSelectionBounds(page, selectedIds);
        if (!selInfo.HasSelection)
        {
            return doc;
        }

        double cx = selInfo.BoundsMm.CenterX;
        double cy = selInfo.BoundsMm.CenterY;
        double angleDeg = (Math.Atan2(pointerYMm - cy, pointerXMm - cx) * 180.0 / Math.PI) + 90.0;
        if (snap15Degrees)
        {
            angleDeg = Math.Round(angleDeg / 15.0, MidpointRounding.AwayFromZero) * 15.0;
        }

        if (selectedIds.Length == 1)
        {
            SceneNode? node = page.Nodes.FirstOrDefault(n => n.Id == selectedIds[0]);
            return node is null || node.IsLocked ? doc : ReplaceNode(doc, node.Id, node with { RotationDeg = angleDeg });
        }

        HashSet<NodeId> idSet = selectedIds.ToHashSet();
        ImmutableArray<SceneNode> updated = page.Nodes.Select(n =>
        {
            if (!idSet.Contains(n.Id) || n.IsLocked)
            {
                return n;
            }

            (double nx, double ny) = HitTestEngine.RotatePoint(n.BoundsMm.CenterX, n.BoundsMm.CenterY, cx, cy, angleDeg);
            var rotatedBounds = n.BoundsMm with
            {
                X = nx - (n.BoundsMm.Width * 0.5),
                Y = ny - (n.BoundsMm.Height * 0.5),
            };
            return n with { BoundsMm = rotatedBounds, RotationDeg = n.RotationDeg + angleDeg };
        }).ToImmutableArray();

        return ReplaceActivePageNodes(doc, updated);
    }

    public static ZiwaDocument SetNodeTransform(
        ZiwaDocument doc,
        NodeId nodeId,
        RectMm? boundsMm = null,
        double? rotationDeg = null,
        double? opacity = null,
        double minSizeMm = 2.0)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == nodeId);
        if (node is null || node.IsLocked)
        {
            return doc;
        }

        SceneNode updated = node;
        if (boundsMm is { } nextRect &&
            double.IsFinite(nextRect.X) &&
            double.IsFinite(nextRect.Y) &&
            double.IsFinite(nextRect.Width) &&
            double.IsFinite(nextRect.Height))
        {
            var clamped = new RectMm(
                nextRect.X,
                nextRect.Y,
                Math.Max(minSizeMm, nextRect.Width),
                Math.Max(minSizeMm, nextRect.Height));
            updated = ResizeSingleNodeRecursive(updated, clamped);
        }

        if (rotationDeg is { } rot && double.IsFinite(rot))
        {
            updated = updated with { RotationDeg = ((rot % 360.0) + 360.0) % 360.0 };
        }

        if (opacity is { } op && double.IsFinite(op))
        {
            updated = updated with { Opacity = Math.Clamp(op, 0.05, 1.0) };
        }

        return Equals(node, updated) ? doc : ReplaceNode(doc, node.Id, updated);
    }

    public static ZiwaDocument AlignSelectionToPage(
        ZiwaDocument doc,
        ImmutableArray<NodeId> selectedIds,
        PageAlignmentKind alignment)
    {
        if (selectedIds.IsDefaultOrEmpty)
        {
            return doc;
        }

        PageModel page = doc.ActivePage;
        SelectionBoundsInfo selInfo = HitTestEngine.ComputeSelectionBounds(page, selectedIds);
        if (!selInfo.HasSelection)
        {
            return doc;
        }

        RectMm box = HitTestEngine.ComputeRotatedAabb(selInfo.BoundsMm, selInfo.RotationDeg);
        double dx = alignment switch
        {
            PageAlignmentKind.Left => -box.X,
            PageAlignmentKind.CenterH => (page.WidthMm * 0.5) - box.CenterX,
            PageAlignmentKind.Right => page.WidthMm - box.Right,
            _ => 0.0,
        };
        double dy = alignment switch
        {
            PageAlignmentKind.Top => -box.Y,
            PageAlignmentKind.CenterV => (page.HeightMm * 0.5) - box.CenterY,
            PageAlignmentKind.Bottom => page.HeightMm - box.Bottom,
            _ => 0.0,
        };

        return TranslateNodes(doc, selectedIds.ToHashSet(), dx, dy);
    }

    public static ZiwaDocument ToggleNodeVisibility(ZiwaDocument doc, NodeId nodeId)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == nodeId);
        return node is null ? doc : ReplaceNode(doc, node.Id, node with { IsVisible = !node.IsVisible });
    }

    public static ZiwaDocument ToggleNodeLock(ZiwaDocument doc, NodeId nodeId)
    {
        SceneNode? node = doc.ActivePage.Nodes.FirstOrDefault(n => n.Id == nodeId);
        return node is null ? doc : ReplaceNode(doc, node.Id, node with { IsLocked = !node.IsLocked });
    }

    private static RectMm ComputeSingleResizedBounds(
        RectMm oldBounds,
        double rotationDeg,
        TransformHandleKind handle,
        double pointerXMm,
        double pointerYMm,
        bool lockAspectRatio,
        double minSizeMm,
        bool fromCenter)
    {
        double oldCx = oldBounds.CenterX;
        double oldCy = oldBounds.CenterY;
        (double localPx, double localPy) = HitTestEngine.RotatePoint(pointerXMm, pointerYMm, oldCx, oldCy, -rotationDeg);

        RectMm localNew = ComputeAxisAlignedResizedBounds(oldBounds, handle, localPx, localPy, lockAspectRatio, minSizeMm, fromCenter);
        if (fromCenter || Math.Abs(rotationDeg) < 0.0001)
        {
            return localNew;
        }

        (double anchorLocalX, double anchorLocalY) = GetOppositeAnchor(oldBounds, handle);
        (double newAnchorLocalX, double newAnchorLocalY) = GetOppositeAnchor(localNew, handle);
        (double oldAnchorWorldX, double oldAnchorWorldY) = HitTestEngine.RotatePoint(anchorLocalX, anchorLocalY, oldCx, oldCy, rotationDeg);
        (double rotatedNewAnchorX, double rotatedNewAnchorY) = HitTestEngine.RotatePoint(newAnchorLocalX, newAnchorLocalY, localNew.CenterX, localNew.CenterY, rotationDeg);

        return localNew with { X = localNew.X + (oldAnchorWorldX - rotatedNewAnchorX), Y = localNew.Y + (oldAnchorWorldY - rotatedNewAnchorY) };
    }

    private static (double X, double Y) GetOppositeAnchor(RectMm r, TransformHandleKind handle) => handle switch
    {
        TransformHandleKind.TopLeft => (r.Right, r.Bottom),
        TransformHandleKind.Top => (r.CenterX, r.Bottom),
        TransformHandleKind.TopRight => (r.X, r.Bottom),
        TransformHandleKind.Right => (r.X, r.CenterY),
        TransformHandleKind.BottomRight => (r.X, r.Y),
        TransformHandleKind.Bottom => (r.CenterX, r.Y),
        TransformHandleKind.BottomLeft => (r.Right, r.Y),
        TransformHandleKind.Left => (r.Right, r.CenterY),
        _ => (r.CenterX, r.CenterY),
    };

    private static RectMm ComputeAxisAlignedResizedBounds(
        RectMm oldBounds,
        TransformHandleKind handle,
        double px,
        double py,
        bool lockAspectRatio,
        double minSizeMm,
        bool fromCenter)
    {
        double left = oldBounds.X;
        double top = oldBounds.Y;
        double right = oldBounds.Right;
        double bottom = oldBounds.Bottom;

        bool movesLeft = handle is TransformHandleKind.TopLeft or TransformHandleKind.Left or TransformHandleKind.BottomLeft;
        bool movesRight = handle is TransformHandleKind.TopRight or TransformHandleKind.Right or TransformHandleKind.BottomRight;
        bool movesTop = handle is TransformHandleKind.TopLeft or TransformHandleKind.Top or TransformHandleKind.TopRight;
        bool movesBottom = handle is TransformHandleKind.BottomLeft or TransformHandleKind.Bottom or TransformHandleKind.BottomRight;

        if (fromCenter)
        {
            double cx = oldBounds.CenterX;
            double cy = oldBounds.CenterY;
            if (movesLeft || movesRight)
            {
                double halfW = Math.Max(minSizeMm * 0.5, movesRight ? (px - cx) : (cx - px));
                left = cx - halfW;
                right = cx + halfW;
            }

            if (movesTop || movesBottom)
            {
                double halfH = Math.Max(minSizeMm * 0.5, movesBottom ? (py - cy) : (cy - py));
                top = cy - halfH;
                bottom = cy + halfH;
            }
        }
        else
        {
            if (movesLeft) { left = Math.Min(px, right - minSizeMm); }
            if (movesRight) { right = Math.Max(px, left + minSizeMm); }
            if (movesTop) { top = Math.Min(py, bottom - minSizeMm); }
            if (movesBottom) { bottom = Math.Max(py, top + minSizeMm); }
        }

        double w = right - left;
        double h = bottom - top;
        if (lockAspectRatio && (movesLeft || movesRight) && (movesTop || movesBottom))
        {
            double aspect = oldBounds.Width / oldBounds.Height;
            if (Math.Abs(w - oldBounds.Width) >= Math.Abs(h - oldBounds.Height))
            {
                h = Math.Max(minSizeMm, w / aspect);
                if (fromCenter) { top = oldBounds.CenterY - (h * 0.5); }
                else if (movesTop) { top = bottom - h; }
            }
            else
            {
                w = Math.Max(minSizeMm, h * aspect);
                if (fromCenter) { left = oldBounds.CenterX - (w * 0.5); }
                else if (movesLeft) { left = right - w; }
            }
        }

        return new RectMm(left, top, w, h);
    }
}
